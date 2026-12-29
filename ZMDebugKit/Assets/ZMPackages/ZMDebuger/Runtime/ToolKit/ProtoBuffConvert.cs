/*------------------------------------------------------------------
*
* Title: 毕业级日志系统
*
* Description: 支持本地文件写入、自定义颜色日志、FPS实时显示、手机日志运行时查看、日志代码编译剔除、ProtoBuff转Json、日志重定向
*
* Author: https://www.yxtown.com/user/38633b977fadc0db8e56483c8ee365a2cafbe96b 铸梦
*
* Date: 2023.8.13
*
* Modify:
-------------------------------------------------------------------*/
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// ProtoBuf（或任意对象）转为缩进 JSON 字符串并在控制台打印。
    /// 内置零外部依赖 JSON 序列化器（无需 Newtonsoft.Json.dll），原生支持属性、字段、集合、字典、byte[]、Unity 常用数学结构体与循环引用保护。
    /// </summary>
    public class ProtoBuffConvert
    {
        private const int MaxDepth = 16;
        private const int MaxCollectionItems = 512;
        private const int MaxOutputChars = 128 * 1024;
        private const int IndentSpaces = 2;
        private const int MaxCachedTypes = 1024;

        private readonly struct CachedMember
        {
            public readonly string Name;
            public readonly PropertyInfo Property;
            public readonly FieldInfo Field;

            public CachedMember(string name, PropertyInfo property, FieldInfo field)
            {
                Name = name;
                Property = property;
                Field = field;
            }

            public object GetValue(object instance)
            {
                return Property != null ? Property.GetValue(instance, null) : Field.GetValue(instance);
            }
        }

        private static readonly ConcurrentDictionary<Type, CachedMember[]> TypeMemberCache =
            new ConcurrentDictionary<Type, CachedMember[]>();

        /// <summary>
        /// 将对象序列化为缩进 JSON 字符串并通过 Debuger.Log 输出。
        /// 保留委托绑定兼容性；关闭 OPEN_LOG 宏或运行时 openLog=false 时均不执行序列化与输出。
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="proto">要输出的对象</param>
        public static void ToJson<T>(T proto)
        {
#if OPEN_LOG
            LogConfig currentConfig = Debuger.cfg;
            if (currentConfig == null || !currentConfig.openLog)
            {
                return;
            }

            if (!LogFilterRegistry.ShouldEmit(LogLevel.Info, string.Empty))
            {
                return;
            }

            try
            {
                Debuger.Log(SerializeIndented(proto));
            }
            catch (Exception ex)
            {
                Debuger.Log($"<ProtoBuffConvert error: {ex.GetType().Name}>");
            }
#endif
        }

        /// <summary>
        /// 零外部依赖缩进 JSON 序列化（仅供日志打印与测试验证）。
        /// </summary>
        internal static string SerializeIndented(object value)
        {
            StringBuilder sb = new StringBuilder(256);
            HashSet<object> activeRefs = null;
            bool truncated = false;
            WriteValue(sb, value, 0, ref activeRefs, ref truncated);
            if (truncated)
            {
                sb.Append("\n/* ... [TRUNCATED] */");
            }
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value, int depth, ref HashSet<object> activeRefs, ref bool truncated)
        {
            if (CheckTruncated(sb, ref truncated))
            {
                sb.Append("\"<truncated>\"");
                return;
            }

            if (value == null)
            {
                sb.Append("null");
                return;
            }

            // UnityEngine.Object 伪空判断（已销毁对象），同时防止后台网络线程访问 unityObj.name 抛主线程异常
            if (value is UnityEngine.Object unityObj)
            {
                if (unityObj == null)
                {
                    sb.Append("null");
                }
                else
                {
                    string objLabel;
                    try
                    {
                        objLabel = $"{unityObj.name} ({unityObj.GetType().Name})";
                    }
                    catch
                    {
                        objLabel = unityObj.GetType().Name;
                    }
                    WriteEscapedString(sb, objLabel, ref truncated);
                }
                return;
            }

            if (value is string str)
            {
                WriteEscapedString(sb, str, ref truncated);
                return;
            }

            if (value is char ch)
            {
                WriteEscapedString(sb, ch.ToString(), ref truncated);
                return;
            }

            if (value is bool b)
            {
                sb.Append(b ? "true" : "false");
                return;
            }

            if (value is Enum)
            {
                WriteEscapedString(sb, value.ToString(), ref truncated);
                return;
            }

            if (TryWritePrimitiveNumber(sb, value))
            {
                return;
            }

            if (value is DateTime dt)
            {
                WriteEscapedString(sb, dt.ToString("O", CultureInfo.InvariantCulture), ref truncated);
                return;
            }

            if (value is DateTimeOffset dto)
            {
                WriteEscapedString(sb, dto.ToString("O", CultureInfo.InvariantCulture), ref truncated);
                return;
            }

            if (value is TimeSpan ts)
            {
                WriteEscapedString(sb, ts.ToString("c", CultureInfo.InvariantCulture), ref truncated);
                return;
            }

            if (value is Guid guid)
            {
                WriteEscapedString(sb, guid.ToString("D"), ref truncated);
                return;
            }

            if (value is Uri uri)
            {
                WriteEscapedString(sb, uri.ToString(), ref truncated);
                return;
            }

            if (value is byte[] bytes)
            {
                int remainChars = Math.Max(0, MaxOutputChars - sb.Length);
                int maxRawBytes = Math.Max(0, (remainChars / 4) * 3);
                if (bytes.Length <= maxRawBytes)
                {
                    WriteEscapedString(sb, Convert.ToBase64String(bytes), ref truncated);
                }
                else
                {
                    truncated = true;
                    string prefix = maxRawBytes > 0 ? Convert.ToBase64String(bytes, 0, Math.Min(bytes.Length, maxRawBytes)) : string.Empty;
                    WriteEscapedString(sb, $"{prefix}... <truncated {bytes.Length} bytes>");
                }
                return;
            }

            if (TryWriteUnityMathStruct(sb, value, depth))
            {
                return;
            }

            if (value is Type typeObj)
            {
                WriteEscapedString(sb, typeObj.FullName ?? typeObj.Name);
                return;
            }

            if (value is Delegate || value is MemberInfo || value is IntPtr || value is UIntPtr)
            {
                WriteEscapedString(sb, value.ToString());
                return;
            }

            if (depth >= MaxDepth)
            {
                WriteEscapedString(sb, "<max depth reached>");
                return;
            }

            Type valueType = value.GetType();
            bool trackRef = !valueType.IsValueType;
            if (trackRef)
            {
                if (activeRefs == null)
                {
                    activeRefs = new HashSet<object>(ReferenceEqualityComparer.Instance);
                }

                if (!activeRefs.Add(value))
                {
                    WriteEscapedString(sb, "<circular reference>");
                    return;
                }
            }

            try
            {
                if (value is IDictionary dict)
                {
                    WriteDictionary(sb, dict, depth, ref activeRefs, ref truncated);
                }
                else if (value is IEnumerable enumerable)
                {
                    WriteEnumerable(sb, enumerable, depth, ref activeRefs, ref truncated);
                }
                else
                {
                    WriteObject(sb, value, valueType, depth, ref activeRefs, ref truncated);
                }
            }
            finally
            {
                if (trackRef)
                {
                    activeRefs?.Remove(value);
                }
            }
        }

        private static bool TryWritePrimitiveNumber(StringBuilder sb, object value)
        {
            switch (value)
            {
                case sbyte v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case byte v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case short v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case ushort v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case int v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case uint v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case long v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case ulong v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case decimal v: sb.Append(v.ToString(CultureInfo.InvariantCulture)); return true;
                case float v:
                    if (float.IsNaN(v) || float.IsInfinity(v))
                    {
                        WriteEscapedString(sb, v.ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
                    }
                    return true;
                case double v:
                    if (double.IsNaN(v) || double.IsInfinity(v))
                    {
                        WriteEscapedString(sb, v.ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
                    }
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryWriteUnityMathStruct(StringBuilder sb, object value, int depth)
        {
            // 显式展开 Unity 常用数学结构体（零 params 数组分配、零 float 装箱），避免遍历 normalized / inverse 等自引用属性导致深层递归
            if (value is Vector2 v2)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "x", v2.x, true);
                WriteFloatFieldLine(sb, depth + 1, "y", v2.y, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Vector3 v3)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "x", v3.x, true);
                WriteFloatFieldLine(sb, depth + 1, "y", v3.y, true);
                WriteFloatFieldLine(sb, depth + 1, "z", v3.z, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Vector4 v4)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "x", v4.x, true);
                WriteFloatFieldLine(sb, depth + 1, "y", v4.y, true);
                WriteFloatFieldLine(sb, depth + 1, "z", v4.z, true);
                WriteFloatFieldLine(sb, depth + 1, "w", v4.w, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Quaternion q)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "x", q.x, true);
                WriteFloatFieldLine(sb, depth + 1, "y", q.y, true);
                WriteFloatFieldLine(sb, depth + 1, "z", q.z, true);
                WriteFloatFieldLine(sb, depth + 1, "w", q.w, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Color c)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "r", c.r, true);
                WriteFloatFieldLine(sb, depth + 1, "g", c.g, true);
                WriteFloatFieldLine(sb, depth + 1, "b", c.b, true);
                WriteFloatFieldLine(sb, depth + 1, "a", c.a, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Color32 c32)
            {
                sb.Append("{\n");
                WriteIntFieldLine(sb, depth + 1, "r", c32.r, true);
                WriteIntFieldLine(sb, depth + 1, "g", c32.g, true);
                WriteIntFieldLine(sb, depth + 1, "b", c32.b, true);
                WriteIntFieldLine(sb, depth + 1, "a", c32.a, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Rect r)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "x", r.x, true);
                WriteFloatFieldLine(sb, depth + 1, "y", r.y, true);
                WriteFloatFieldLine(sb, depth + 1, "width", r.width, true);
                WriteFloatFieldLine(sb, depth + 1, "height", r.height, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Matrix4x4 m)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "m00", m.m00, true);
                WriteFloatFieldLine(sb, depth + 1, "m01", m.m01, true);
                WriteFloatFieldLine(sb, depth + 1, "m02", m.m02, true);
                WriteFloatFieldLine(sb, depth + 1, "m03", m.m03, true);
                WriteFloatFieldLine(sb, depth + 1, "m10", m.m10, true);
                WriteFloatFieldLine(sb, depth + 1, "m11", m.m11, true);
                WriteFloatFieldLine(sb, depth + 1, "m12", m.m12, true);
                WriteFloatFieldLine(sb, depth + 1, "m13", m.m13, true);
                WriteFloatFieldLine(sb, depth + 1, "m20", m.m20, true);
                WriteFloatFieldLine(sb, depth + 1, "m21", m.m21, true);
                WriteFloatFieldLine(sb, depth + 1, "m22", m.m22, true);
                WriteFloatFieldLine(sb, depth + 1, "m23", m.m23, true);
                WriteFloatFieldLine(sb, depth + 1, "m30", m.m30, true);
                WriteFloatFieldLine(sb, depth + 1, "m31", m.m31, true);
                WriteFloatFieldLine(sb, depth + 1, "m32", m.m32, true);
                WriteFloatFieldLine(sb, depth + 1, "m33", m.m33, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Plane pl)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "nx", pl.normal.x, true);
                WriteFloatFieldLine(sb, depth + 1, "ny", pl.normal.y, true);
                WriteFloatFieldLine(sb, depth + 1, "nz", pl.normal.z, true);
                WriteFloatFieldLine(sb, depth + 1, "distance", pl.distance, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Bounds bd)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "cx", bd.center.x, true);
                WriteFloatFieldLine(sb, depth + 1, "cy", bd.center.y, true);
                WriteFloatFieldLine(sb, depth + 1, "cz", bd.center.z, true);
                WriteFloatFieldLine(sb, depth + 1, "sx", bd.size.x, true);
                WriteFloatFieldLine(sb, depth + 1, "sy", bd.size.y, true);
                WriteFloatFieldLine(sb, depth + 1, "sz", bd.size.z, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Ray ray)
            {
                sb.Append("{\n");
                WriteFloatFieldLine(sb, depth + 1, "ox", ray.origin.x, true);
                WriteFloatFieldLine(sb, depth + 1, "oy", ray.origin.y, true);
                WriteFloatFieldLine(sb, depth + 1, "oz", ray.origin.z, true);
                WriteFloatFieldLine(sb, depth + 1, "dx", ray.direction.x, true);
                WriteFloatFieldLine(sb, depth + 1, "dy", ray.direction.y, true);
                WriteFloatFieldLine(sb, depth + 1, "dz", ray.direction.z, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Vector2Int v2i)
            {
                sb.Append("{\n");
                WriteIntFieldLine(sb, depth + 1, "x", v2i.x, true);
                WriteIntFieldLine(sb, depth + 1, "y", v2i.y, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is Vector3Int v3i)
            {
                sb.Append("{\n");
                WriteIntFieldLine(sb, depth + 1, "x", v3i.x, true);
                WriteIntFieldLine(sb, depth + 1, "y", v3i.y, true);
                WriteIntFieldLine(sb, depth + 1, "z", v3i.z, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            if (value is RectInt ri)
            {
                sb.Append("{\n");
                WriteIntFieldLine(sb, depth + 1, "x", ri.x, true);
                WriteIntFieldLine(sb, depth + 1, "y", ri.y, true);
                WriteIntFieldLine(sb, depth + 1, "width", ri.width, true);
                WriteIntFieldLine(sb, depth + 1, "height", ri.height, false);
                AppendIndent(sb, depth); sb.Append('}');
                return true;
            }
            return false;
        }

        private static void WriteIntFieldLine(StringBuilder sb, int indentDepth, string name, int val, bool comma)
        {
            AppendIndent(sb, indentDepth);
            sb.Append('"').Append(name).Append("\": ");
            sb.Append(val.ToString(CultureInfo.InvariantCulture));
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void WriteFloatFieldLine(StringBuilder sb, int indentDepth, string name, float val, bool comma)
        {
            AppendIndent(sb, indentDepth);
            sb.Append('"').Append(name).Append("\": ");
            if (float.IsNaN(val) || float.IsInfinity(val))
            {
                WriteEscapedString(sb, val.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append(val.ToString("R", CultureInfo.InvariantCulture));
            }
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void WriteDictionary(StringBuilder sb, IDictionary dict, int depth, ref HashSet<object> activeRefs, ref bool truncated)
        {
            int count;
            try
            {
                count = dict.Count;
            }
            catch (Exception ex)
            {
                WriteEscapedString(sb, $"<error: {ex.GetType().Name}>");
                return;
            }

            if (count == 0)
            {
                sb.Append("{}");
                return;
            }

            sb.Append("{\n");
            int written = 0;
            try
            {
                foreach (DictionaryEntry entry in dict)
                {
                    if (CheckTruncated(sb, ref truncated))
                    {
                        break;
                    }

                    if (written > 0)
                    {
                        sb.Append(",\n");
                    }

                    if (written >= MaxCollectionItems)
                    {
                        AppendIndent(sb, depth + 1);
                        sb.Append("\"<truncated>\": ");
                        WriteEscapedString(sb, $"total {count} entries");
                        break;
                    }

                    string keyText;
                    try
                    {
                        keyText = entry.Key == null ? "null" : Convert.ToString(entry.Key, CultureInfo.InvariantCulture);
                    }
                    catch (Exception ex)
                    {
                        keyText = $"<key error: {ex.GetType().Name}>";
                    }

                    AppendIndent(sb, depth + 1);
                    WriteEscapedString(sb, keyText, ref truncated);
                    sb.Append(": ");
                    WriteValue(sb, entry.Value, depth + 1, ref activeRefs, ref truncated);
                    written++;
                }
            }
            catch (Exception ex)
            {
                if (written > 0) sb.Append(",\n");
                AppendIndent(sb, depth + 1);
                sb.Append("\"<error>\": ");
                WriteEscapedString(sb, ex.GetType().Name);
            }

            sb.Append('\n');
            AppendIndent(sb, depth);
            sb.Append('}');
        }

        private static void WriteEnumerable(StringBuilder sb, IEnumerable enumerable, int depth, ref HashSet<object> activeRefs, ref bool truncated)
        {
            IEnumerator enumerator;
            try
            {
                enumerator = enumerable.GetEnumerator();
            }
            catch (Exception ex)
            {
                WriteEscapedString(sb, $"<error: {ex.GetType().Name}>");
                return;
            }

            if (enumerator == null)
            {
                sb.Append("[]");
                return;
            }

            try
            {
                bool hasFirst;
                try
                {
                    hasFirst = enumerator.MoveNext();
                }
                catch (Exception ex)
                {
                    WriteEscapedString(sb, $"<error: {ex.GetType().Name}>");
                    return;
                }

                if (!hasFirst)
                {
                    sb.Append("[]");
                    return;
                }

                sb.Append("[\n");
                int count = 0;
                while (true)
                {
                    if (CheckTruncated(sb, ref truncated))
                    {
                        break;
                    }

                    if (count > 0)
                    {
                        sb.Append(",\n");
                    }

                    if (count >= MaxCollectionItems)
                    {
                        AppendIndent(sb, depth + 1);
                        WriteEscapedString(sb, $"<truncated: {MaxCollectionItems}+ items>");
                        break;
                    }

                    object item;
                    try
                    {
                        item = enumerator.Current;
                    }
                    catch (Exception ex)
                    {
                        AppendIndent(sb, depth + 1);
                        WriteEscapedString(sb, $"<error: {ex.GetType().Name}>");
                        break;
                    }

                    AppendIndent(sb, depth + 1);
                    WriteValue(sb, item, depth + 1, ref activeRefs, ref truncated);
                    count++;

                    try
                    {
                        if (!enumerator.MoveNext())
                        {
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        sb.Append(",\n");
                        AppendIndent(sb, depth + 1);
                        WriteEscapedString(sb, $"<error: {ex.GetType().Name}>");
                        break;
                    }
                }

                sb.Append('\n');
                AppendIndent(sb, depth);
                sb.Append(']');
            }
            finally
            {
                try { (enumerator as IDisposable)?.Dispose(); } catch { }
            }
        }

        private static CachedMember[] GetOrBuildCachedMembers(Type type)
        {
            if (TypeMemberCache.TryGetValue(type, out CachedMember[] cached))
            {
                return cached;
            }

            PropertyInfo[] props = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
            FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
            List<CachedMember> list = new List<CachedMember>(props.Length + fields.Length);
            HashSet<string> seenNames = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (p.GetGetMethod(nonPublic: false) == null || p.GetIndexParameters().Length > 0)
                {
                    continue;
                }
                if (ShouldIgnoreMember(p) || IsReflectionMetadataType(p.PropertyType))
                {
                    continue;
                }
                if (seenNames.Add(p.Name))
                {
                    list.Add(new CachedMember(p.Name, p, null));
                }
            }

            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo f = fields[i];
                if (f.IsStatic || ShouldIgnoreMember(f) || IsReflectionMetadataType(f.FieldType))
                {
                    continue;
                }
                if (seenNames.Add(f.Name))
                {
                    list.Add(new CachedMember(f.Name, null, f));
                }
            }

            CachedMember[] built = list.Count == 0 ? Array.Empty<CachedMember>() : list.ToArray();
            if (TypeMemberCache.Count >= MaxCachedTypes)
            {
                TypeMemberCache.Clear();
            }
            TypeMemberCache[type] = built;
            return built;
        }

        private static void WriteObject(StringBuilder sb, object value, Type type, int depth, ref HashSet<object> activeRefs, ref bool truncated)
        {
            CachedMember[] members = GetOrBuildCachedMembers(type);
            if (members.Length == 0)
            {
                sb.Append("{}");
                return;
            }

            sb.Append("{\n");
            for (int i = 0; i < members.Length; i++)
            {
                if (CheckTruncated(sb, ref truncated))
                {
                    break;
                }

                if (i > 0)
                {
                    sb.Append(",\n");
                }

                AppendIndent(sb, depth + 1);
                WriteEscapedString(sb, members[i].Name);
                sb.Append(": ");

                object memberVal;
                try
                {
                    memberVal = members[i].GetValue(value);
                }
                catch (TargetInvocationException tie) when (tie.InnerException != null)
                {
                    WriteEscapedString(sb, $"<error: {tie.InnerException.GetType().Name}>");
                    continue;
                }
                catch (Exception ex)
                {
                    WriteEscapedString(sb, $"<error: {ex.GetType().Name}>");
                    continue;
                }

                WriteValue(sb, memberVal, depth + 1, ref activeRefs, ref truncated);
            }

            sb.Append('\n');
            AppendIndent(sb, depth);
            sb.Append('}');
        }

        private static bool ShouldIgnoreMember(MemberInfo member)
        {
            if (member.IsDefined(typeof(NonSerializedAttribute), inherit: true))
            {
                return true;
            }

            // 按特性名兼容宿主可能标注的 [JsonIgnore] / [IgnoreDataMember]，不引入任何外部程序集引用
            object[] attrs = member.GetCustomAttributes(inherit: true);
            for (int i = 0; i < attrs.Length; i++)
            {
                string attrName = attrs[i].GetType().Name;
                if (string.Equals(attrName, "JsonIgnoreAttribute", StringComparison.Ordinal)
                    || string.Equals(attrName, "IgnoreDataMemberAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsReflectionMetadataType(Type t)
        {
            if (t == null) return false;
            string fullName = t.FullName;
            if (string.IsNullOrEmpty(fullName)) return false;
            // 跳过 Google.Protobuf.IMessage.Descriptor 等元数据树，保持协议输出干净简洁
            return fullName.StartsWith("Google.Protobuf.Reflection.", StringComparison.Ordinal);
        }

        private static bool CheckTruncated(StringBuilder sb, ref bool truncated)
        {
            if (truncated || sb.Length >= MaxOutputChars)
            {
                truncated = true;
                return true;
            }
            return false;
        }

        private static void AppendIndent(StringBuilder sb, int depth)
        {
            sb.Append(' ', depth * IndentSpaces);
        }

        private static void WriteEscapedString(StringBuilder sb, string s)
        {
            bool dummy = false;
            WriteEscapedString(sb, s, ref dummy, enforceBudget: false);
        }

        private static void WriteEscapedString(StringBuilder sb, string s, ref bool truncated, bool enforceBudget = true)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(s))
            {
                int limit = enforceBudget ? MaxOutputChars : int.MaxValue;
                for (int i = 0; i < s.Length; i++)
                {
                    if (enforceBudget && sb.Length >= limit)
                    {
                        truncated = true;
                        sb.Append("...<truncated>");
                        break;
                    }

                    char ch = s[i];
                    if (enforceBudget && char.IsHighSurrogate(ch) && i + 1 < s.Length && sb.Length + 1 >= limit)
                    {
                        truncated = true;
                        sb.Append("...<truncated>");
                        break;
                    }

                    switch (ch)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (ch < 0x20)
                            {
                                sb.Append("\\u").Append(((int)ch).ToString("x4"));
                            }
                            else
                            {
                                sb.Append(ch);
                            }
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
