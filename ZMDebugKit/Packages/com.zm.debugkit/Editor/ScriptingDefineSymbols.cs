/*------------------------------------------------------------------
*
* Title: 毕业级日志系统
*
* Description: 支持本地文件写入、自定义颜色日志、FPS实时显示、手机日志运行时查看、日志代码编译剔除、ProtoBuff转Json、日志重定向
*
* Author: https://github.com/ZMteacher/ZMDebugKit-Unity 铸梦
*
* Date: 2023.8.13
*
* Modify:
-------------------------------------------------------------------*/
using System;
using System.Collections.Generic;
using UnityEditor;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 脚本宏定义工具。
    /// </summary>
    public static class ScriptingDefineSymbols
    {
        private static readonly BuildTargetGroup[] BuildTargetGroups = new BuildTargetGroup[]
        {
            BuildTargetGroup.Standalone,
            BuildTargetGroup.iOS,
            BuildTargetGroup.Android,
            BuildTargetGroup.WebGL,
        };

        /// <summary>
        /// 获取默认管理的平台组列表（Standalone、iOS、Android、WebGL）。
        /// </summary>
        internal static BuildTargetGroup[] ManagedBuildTargetGroups => BuildTargetGroups;

        /// <summary>
        /// 检查指定平台是否存在指定的脚本宏定义。
        /// </summary>
        /// <param name="buildTargetGroup">要检查脚本宏定义的平台。</param>
        /// <param name="scriptingDefineSymbol">要检查的脚本宏定义。</param>
        /// <returns>指定平台是否存在指定的脚本宏定义。</returns>
        public static bool HasScriptingDefineSymbol(BuildTargetGroup buildTargetGroup, string scriptingDefineSymbol)
        {
            if (string.IsNullOrWhiteSpace(scriptingDefineSymbol))
            {
                return false;
            }

            string target = scriptingDefineSymbol.Trim();
            string[] scriptingDefineSymbols = GetScriptingDefineSymbols(buildTargetGroup);
            foreach (string symbol in scriptingDefineSymbols)
            {
                if (string.Equals(symbol, target, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 为指定平台增加指定的脚本宏定义（幂等，不改动无关宏）。
        /// </summary>
        /// <param name="buildTargetGroup">要增加脚本宏定义的平台。</param>
        /// <param name="scriptingDefineSymbol">要增加的脚本宏定义。</param>
        public static void AddScriptingDefineSymbol(BuildTargetGroup buildTargetGroup, string scriptingDefineSymbol)
        {
            if (string.IsNullOrWhiteSpace(scriptingDefineSymbol))
            {
                return;
            }

            string target = scriptingDefineSymbol.Trim();
            if (HasScriptingDefineSymbol(buildTargetGroup, target))
            {
                return;
            }

            List<string> scriptingDefineSymbols = new List<string>(GetScriptingDefineSymbols(buildTargetGroup))
            {
                target
            };

            SetScriptingDefineSymbols(buildTargetGroup, scriptingDefineSymbols.ToArray());
        }

        /// <summary>
        /// 为指定平台移除指定的脚本宏定义（幂等，不改动无关宏）。
        /// </summary>
        /// <param name="buildTargetGroup">要移除脚本宏定义的平台。</param>
        /// <param name="scriptingDefineSymbol">要移除的脚本宏定义。</param>
        public static void RemoveScriptingDefineSymbol(BuildTargetGroup buildTargetGroup, string scriptingDefineSymbol)
        {
            if (string.IsNullOrWhiteSpace(scriptingDefineSymbol))
            {
                return;
            }

            string target = scriptingDefineSymbol.Trim();
            if (!HasScriptingDefineSymbol(buildTargetGroup, target))
            {
                return;
            }

            List<string> scriptingDefineSymbols = new List<string>(GetScriptingDefineSymbols(buildTargetGroup));
            scriptingDefineSymbols.RemoveAll(s => string.Equals(s, target, StringComparison.Ordinal));

            SetScriptingDefineSymbols(buildTargetGroup, scriptingDefineSymbols.ToArray());
        }

        /// <summary>
        /// 为所有默认管理平台增加指定的脚本宏定义。
        /// </summary>
        /// <param name="scriptingDefineSymbol">要增加的脚本宏定义。</param>
        public static void AddScriptingDefineSymbol(string scriptingDefineSymbol)
        {
            if (string.IsNullOrWhiteSpace(scriptingDefineSymbol))
            {
                return;
            }

            foreach (BuildTargetGroup buildTargetGroup in BuildTargetGroups)
            {
                AddScriptingDefineSymbol(buildTargetGroup, scriptingDefineSymbol);
            }
        }

        /// <summary>
        /// 为所有默认管理平台移除指定的脚本宏定义。
        /// </summary>
        /// <param name="scriptingDefineSymbol">要移除的脚本宏定义。</param>
        public static void RemoveScriptingDefineSymbol(string scriptingDefineSymbol)
        {
            if (string.IsNullOrWhiteSpace(scriptingDefineSymbol))
            {
                return;
            }

            foreach (BuildTargetGroup buildTargetGroup in BuildTargetGroups)
            {
                RemoveScriptingDefineSymbol(buildTargetGroup, scriptingDefineSymbol);
            }
        }

        /// <summary>
        /// 获取指定平台的脚本宏定义。
        /// </summary>
        /// <param name="buildTargetGroup">要获取脚本宏定义的平台。</param>
        /// <returns>平台的脚本宏定义。</returns>
        public static string[] GetScriptingDefineSymbols(BuildTargetGroup buildTargetGroup)
        {
            if (buildTargetGroup == BuildTargetGroup.Unknown)
            {
                return Array.Empty<string>();
            }
#if UNITY_2021_2_OR_NEWER
            string raw = PlayerSettings.GetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(buildTargetGroup));
#else
            string raw = PlayerSettings.GetScriptingDefineSymbolsForGroup(buildTargetGroup);
#endif
            return ParseDefineSymbols(raw);
        }

        /// <summary>
        /// 设置指定平台的脚本宏定义。
        /// </summary>
        /// <param name="buildTargetGroup">要设置脚本宏定义的平台。</param>
        /// <param name="scriptingDefineSymbols">要设置的脚本宏定义。</param>
        public static void SetScriptingDefineSymbols(BuildTargetGroup buildTargetGroup, string[] scriptingDefineSymbols)
        {
            if (buildTargetGroup == BuildTargetGroup.Unknown)
            {
                return;
            }
            string joined = FormatDefineSymbols(scriptingDefineSymbols);
#if UNITY_2021_2_OR_NEWER
            PlayerSettings.SetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(buildTargetGroup), joined);
#else
            PlayerSettings.SetScriptingDefineSymbolsForGroup(buildTargetGroup, joined);
#endif
        }

        internal static string[] ParseDefineSymbols(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return Array.Empty<string>();
            }

            string[] parts = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> result = new List<string>(parts.Length);
            foreach (string part in parts)
            {
                string trimmed = part.Trim();
                if (!string.IsNullOrEmpty(trimmed) && !result.Contains(trimmed))
                {
                    result.Add(trimmed);
                }
            }

            return result.ToArray();
        }

        internal static string FormatDefineSymbols(IEnumerable<string> symbols)
        {
            if (symbols == null)
            {
                return string.Empty;
            }

            List<string> cleaned = new List<string>();
            foreach (string symbol in symbols)
            {
                if (string.IsNullOrWhiteSpace(symbol))
                {
                    continue;
                }

                string trimmed = symbol.Trim();
                if (!cleaned.Contains(trimmed))
                {
                    cleaned.Add(trimmed);
                }
            }

            return string.Join(";", cleaned);
        }
    }
}
