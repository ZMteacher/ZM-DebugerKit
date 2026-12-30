using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 集中式代码矢量图标稳定 ID（供 F01 / F05 / F07 / F08 共用）。
    /// </summary>
    public enum DebugIconId
    {
        Trace = 0,
        Debug = 1,
        Info = 2,
        Warning = 3,
        Error = 4,
        Fatal = 5,
        Search = 6,
        Filter = 7,
        Trash = 8,
        Copy = 9,
        Export = 10,
        Pause = 11,
        Play = 12,
        ArrowDown = 13,
        Close = 14,
        Settings = 15,
        Perf = 16,
        Snapshot = 17,
        File = 18,
        System = 19,
        Watch = 20,
        Extension = 21,
        Check = 22,
        Alert = 23,
        Refresh = 24,
        Folder = 25,
        Shield = 26,
        Sliders = 27,
        Users = 28,
        Layers = 29,
        Flask = 30
    }

    /// <summary>
    /// 集中式代码矢量图标库：基于统一 24x24 逻辑画布与 2x2 超采样抗锯齿有向距离场（SDF）生成白色透明通道图标，
    /// 零外部图片资产依赖，支持任意尺寸等比缩放、正常/选中/禁用染色且缓存复用零每帧 GC。
    /// </summary>
    internal static class DebugVectorIconLibrary
    {
        internal const int DefaultIconSize = 32;
        private const float CanvasSize = 24f;
        private const float DefaultHalfStroke = 1.05f;

        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly DebugIconId Id;
            public readonly int Size;

            public CacheKey(DebugIconId id, int size)
            {
                Id = id;
                Size = size;
            }

            public bool Equals(CacheKey other) => Id == other.Id && Size == other.Size;
            public override bool Equals(object obj) => obj is CacheKey other && Equals(other);
            public override int GetHashCode() => ((int)Id * 397) ^ Size;
        }

        private static readonly Dictionary<CacheKey, Texture2D> IconCache = new Dictionary<CacheKey, Texture2D>();

        internal static Texture2D GetIcon(DebugIconId id, int size = DefaultIconSize)
        {
            int clampedSize = size < 16 ? 16 : (size > 64 ? 64 : size);
            CacheKey key = new CacheKey(id, clampedSize);
            if (IconCache.TryGetValue(key, out Texture2D existing) && existing != null)
            {
                return existing;
            }

            byte[] alphaMask = RasterizeAlphaMask(id, clampedSize);
            Color32[] pixels = new Color32[clampedSize * clampedSize];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(255, 255, 255, alphaMask[i]);
            }

            Texture2D tex = new Texture2D(clampedSize, clampedSize, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            IconCache[key] = tex;
            return tex;
        }

        internal static void DrawIcon(Rect rect, DebugIconId id, Color tint, bool disabled = false)
        {
            int targetSize = (rect.width > 32f || rect.height > 32f) ? 64 : DefaultIconSize;
            Texture2D icon = GetIcon(id, targetSize);
            if (icon == null) return;

            Color prev = GUI.color;
            GUI.color = disabled ? new Color(tint.r, tint.g, tint.b, tint.a * 0.42f) : tint;
            GUI.DrawTexture(rect, icon, ScaleMode.ScaleToFit, true);
            GUI.color = prev;
        }

        internal static void DisposeCache(bool immediate = false)
        {
            foreach (Texture2D tex in IconCache.Values)
            {
                if (tex != null)
                {
                    if (!immediate && Application.isPlaying) UnityEngine.Object.Destroy(tex);
                    else UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            IconCache.Clear();
        }

        /// <summary>
        /// 纯 C# 超采样 SDF 光栅化（可供离线单测直接校验全部图标有效性与抗锯齿质量）。
        /// </summary>
        internal static byte[] RasterizeAlphaMask(DebugIconId id, int size)
        {
            int safeSize = Math.Max(8, size);
            byte[] mask = new byte[safeSize * safeSize];
            float invSize = CanvasSize / safeSize;
            float aaEdge = Math.Max(0.45f, invSize * 0.85f);

            // Unity Texture2D 像素从左下角 (y=0) 向上排列，这里映射到标准 SVG 坐标系（左上角 0,0 -> 右下角 24,24）
            for (int py = 0; py < safeSize; py++)
            {
                int rowOffset = py * safeSize;
                for (int px = 0; px < safeSize; px++)
                {
                    float cov = 0f;
                    // 2x2 旋转超采样
                    for (int sy = 0; sy < 2; sy++)
                    {
                        for (int sx = 0; sx < 2; sx++)
                        {
                            float cx = (px + (sx == 0 ? 0.25f : 0.75f)) * invSize;
                            float cy = (safeSize - 1 - py + (sy == 0 ? 0.25f : 0.75f)) * invSize;
                            float sd = EvaluateIconSdf(id, cx, cy);
                            float sampleCov = SmoothCoverage(sd, aaEdge);
                            cov += sampleCov;
                        }
                    }

                    int a = (int)Math.Round((cov * 0.25f) * 255.0);
                    mask[rowOffset + px] = (byte)(a < 0 ? 0 : (a > 255 ? 255 : a));
                }
            }

            return mask;
        }

        private static float SmoothCoverage(float signedDistance, float edge)
        {
            if (signedDistance <= -edge) return 1f;
            if (signedDistance >= edge) return 0f;
            float t = (signedDistance + edge) / (2f * edge);
            return 1f - (t * t * (3f - 2f * t));
        }

        private static float EvaluateIconSdf(DebugIconId id, float x, float y)
        {
            const float r = DefaultHalfStroke;
            switch (id)
            {
                case DebugIconId.Trace:
                    return Min3(SdCircle(x, y, 6f, 12f, 2f), SdCircle(x, y, 12f, 12f, 2f), SdCircle(x, y, 18f, 12f, 2f));

                case DebugIconId.Debug:
                    return Min3(
                        SdStrokeCircle(x, y, 12f, 13.5f, 4.6f, r),
                        Min3(SdSegment(x, y, 12f, 4.5f, 12f, 8.8f, r), SdSegment(x, y, 5.5f, 10.5f, 7.8f, 12f, r), SdSegment(x, y, 18.5f, 10.5f, 16.2f, 12f, r)),
                        Min(SdSegment(x, y, 5.5f, 17f, 8f, 15.5f, r), SdSegment(x, y, 18.5f, 17f, 16f, 15.5f, r)));

                case DebugIconId.Flask:
                    return Min3(
                        Min(SdSegment(x, y, 8.5f, 4.2f, 15.5f, 4.2f, r), Min(SdSegment(x, y, 10f, 4.2f, 10f, 9.5f, r), SdSegment(x, y, 14f, 4.2f, 14f, 9.5f, r))),
                        Min3(SdSegment(x, y, 10f, 9.5f, 5.2f, 19.2f, r), SdSegment(x, y, 14f, 9.5f, 18.8f, 19.2f, r), SdSegment(x, y, 5.2f, 19.2f, 18.8f, 19.2f, r)),
                        SdSegment(x, y, 7.6f, 15.2f, 16.4f, 15.2f, r * 0.9f));

                case DebugIconId.Info:
                    return Min3(
                        SdStrokeCircle(x, y, 12f, 12f, 9f, r),
                        SdCircle(x, y, 12f, 8f, 1.3f),
                        SdSegment(x, y, 12f, 11.2f, 12f, 16.8f, r));

                case DebugIconId.Warning:
                case DebugIconId.Alert:
                    return Min3(
                        Min3(
                            SdSegment(x, y, 12f, 3.5f, 20.5f, 19.5f, r),
                            SdSegment(x, y, 20.5f, 19.5f, 3.5f, 19.5f, r),
                            SdSegment(x, y, 3.5f, 19.5f, 12f, 3.5f, r)),
                        SdSegment(x, y, 12f, 9.2f, 12f, 14.2f, r),
                        SdCircle(x, y, 12f, 16.9f, 1.2f));

                case DebugIconId.Error:
                    return Min3(
                        SdStrokeCircle(x, y, 12f, 12f, 9f, r),
                        SdSegment(x, y, 8.5f, 8.5f, 15.5f, 15.5f, r),
                        SdSegment(x, y, 15.5f, 8.5f, 8.5f, 15.5f, r));

                case DebugIconId.Fatal:
                    return Min3(
                        SdStrokeBox(x, y, 12f, 12f, 7.5f, 7.5f, 2f, r),
                        SdSegment(x, y, 12f, 7.5f, 12f, 13.5f, r * 1.1f),
                        SdCircle(x, y, 12f, 16.7f, 1.35f));

                case DebugIconId.Search:
                    return Min(
                        SdStrokeCircle(x, y, 10.5f, 10.5f, 6.2f, r),
                        SdSegment(x, y, 15.2f, 15.2f, 20.2f, 20.2f, r * 1.15f));

                case DebugIconId.Filter:
                    return Min3(
                        SdSegment(x, y, 3.5f, 5.5f, 20.5f, 5.5f, r),
                        Min(SdSegment(x, y, 3.5f, 5.5f, 10f, 13f, r), SdSegment(x, y, 20.5f, 5.5f, 14f, 13f, r)),
                        Min(SdSegment(x, y, 10f, 13f, 10f, 19.5f, r), SdSegment(x, y, 14f, 13f, 14f, 17.5f, r)));

                case DebugIconId.Trash:
                    return Min3(
                        Min(SdSegment(x, y, 4.5f, 6.5f, 19.5f, 6.5f, r), SdSegment(x, y, 9f, 4.2f, 15f, 4.2f, r)),
                        SdStrokeBox(x, y, 12f, 13.5f, 5.5f, 6.5f, 1f, r),
                        Min(SdSegment(x, y, 10f, 10f, 10f, 17f, r * 0.85f), SdSegment(x, y, 14f, 10f, 14f, 17f, r * 0.85f)));

                case DebugIconId.Copy:
                    return Min(
                        SdStrokeBox(x, y, 14.2f, 14.2f, 5.2f, 5.8f, 1.2f, r),
                        Min(SdSegment(x, y, 5f, 15f, 5f, 4.8f, r), SdSegment(x, y, 5f, 4.8f, 15f, 4.8f, r)));

                case DebugIconId.Export:
                    return Min3(
                        SdSegment(x, y, 12f, 4f, 12f, 15f, r),
                        Min(SdSegment(x, y, 8f, 8f, 12f, 4f, r), SdSegment(x, y, 16f, 8f, 12f, 4f, r)),
                        Min3(SdSegment(x, y, 4.5f, 15f, 4.5f, 19.5f, r), SdSegment(x, y, 4.5f, 19.5f, 19.5f, 19.5f, r), SdSegment(x, y, 19.5f, 19.5f, 19.5f, 15f, r)));

                case DebugIconId.Pause:
                    return Min(
                        SdSegment(x, y, 8.5f, 5.5f, 8.5f, 18.5f, r * 1.4f),
                        SdSegment(x, y, 15.5f, 5.5f, 15.5f, 18.5f, r * 1.4f));

                case DebugIconId.Play:
                    return Min3(
                        SdSegment(x, y, 7f, 5f, 19f, 12f, r),
                        SdSegment(x, y, 19f, 12f, 7f, 19f, r),
                        SdSegment(x, y, 7f, 19f, 7f, 5f, r));

                case DebugIconId.ArrowDown:
                    return Min3(
                        SdSegment(x, y, 12f, 4.5f, 12f, 18.5f, r),
                        SdSegment(x, y, 6.5f, 13.5f, 12f, 19f, r),
                        SdSegment(x, y, 17.5f, 13.5f, 12f, 19f, r));

                case DebugIconId.Close:
                    return Min(
                        SdSegment(x, y, 6f, 6f, 18f, 18f, r * 1.1f),
                        SdSegment(x, y, 18f, 6f, 6f, 18f, r * 1.1f));

                case DebugIconId.Settings:
                case DebugIconId.Sliders:
                    return Min3(
                        Min(SdSegment(x, y, 4f, 7f, 20f, 7f, r), SdCircle(x, y, 9f, 7f, 2.1f)),
                        Min(SdSegment(x, y, 4f, 12f, 20f, 12f, r), SdCircle(x, y, 15f, 12f, 2.1f)),
                        Min(SdSegment(x, y, 4f, 17f, 20f, 17f, r), SdCircle(x, y, 10f, 17f, 2.1f)));

                case DebugIconId.Perf:
                    return Min3(
                        SdSegment(x, y, 3.5f, 14f, 7.5f, 14f, r),
                        Min(SdSegment(x, y, 7.5f, 14f, 10.5f, 6.5f, r), SdSegment(x, y, 10.5f, 6.5f, 14f, 17.5f, r)),
                        Min(SdSegment(x, y, 14f, 17.5f, 16.5f, 11.5f, r), SdSegment(x, y, 16.5f, 11.5f, 20.5f, 11.5f, r)));

                case DebugIconId.Snapshot:
                    return Min3(
                        SdStrokeBox(x, y, 12f, 13f, 8.5f, 6f, 1.8f, r),
                        SdStrokeCircle(x, y, 12f, 13f, 3.1f, r),
                        SdSegment(x, y, 9f, 6.5f, 15f, 6.5f, r));

                case DebugIconId.File:
                    return Min3(
                        SdStrokeBox(x, y, 12f, 12f, 6.5f, 8.2f, 1.2f, r),
                        SdSegment(x, y, 8.5f, 9.5f, 15.5f, 9.5f, r * 0.85f),
                        SdSegment(x, y, 8.5f, 14f, 14f, 14f, r * 0.85f));

                case DebugIconId.Folder:
                    return Min(
                        SdStrokeBox(x, y, 12f, 13.5f, 8.2f, 5.5f, 1.2f, r),
                        SdSegment(x, y, 4.5f, 8f, 10f, 6.5f, r));

                case DebugIconId.System:
                    return Min3(
                        SdStrokeBox(x, y, 12f, 10f, 8.2f, 5.5f, 1.2f, r),
                        SdSegment(x, y, 12f, 15.5f, 12f, 19.5f, r),
                        SdSegment(x, y, 8f, 19.5f, 16f, 19.5f, r));

                case DebugIconId.Watch:
                    return Min(
                        Min(SdSegment(x, y, 3.5f, 12f, 12f, 6.5f, r), SdSegment(x, y, 12f, 6.5f, 20.5f, 12f, r)),
                        Min3(SdSegment(x, y, 20.5f, 12f, 12f, 17.5f, r), SdSegment(x, y, 12f, 17.5f, 3.5f, 12f, r), SdCircle(x, y, 12f, 12f, 2.5f)));

                case DebugIconId.Extension:
                case DebugIconId.Layers:
                    return Min3(
                        SdStrokeBox(x, y, 8.2f, 8.2f, 3.4f, 3.4f, 0.8f, r),
                        SdStrokeBox(x, y, 15.8f, 8.2f, 3.4f, 3.4f, 0.8f, r),
                        Min(SdStrokeBox(x, y, 8.2f, 15.8f, 3.4f, 3.4f, 0.8f, r), SdStrokeBox(x, y, 15.8f, 15.8f, 3.4f, 3.4f, 0.8f, r)));

                case DebugIconId.Check:
                    return Min(
                        SdSegment(x, y, 5f, 12.5f, 10f, 17.5f, r * 1.15f),
                        SdSegment(x, y, 10f, 17.5f, 19f, 7f, r * 1.15f));

                case DebugIconId.Refresh:
                    return Min3(
                        SdStrokeCircle(x, y, 12f, 12f, 7.2f, r),
                        SdSegment(x, y, 15.5f, 4.8f, 19.2f, 5.2f, r),
                        SdSegment(x, y, 19.2f, 5.2f, 18.5f, 9f, r));

                case DebugIconId.Shield:
                    return Min3(
                        Min(SdSegment(x, y, 12f, 3.8f, 19f, 6.5f, r), SdSegment(x, y, 12f, 3.8f, 5f, 6.5f, r)),
                        Min(SdSegment(x, y, 19f, 6.5f, 19f, 13f, r), SdSegment(x, y, 5f, 6.5f, 5f, 13f, r)),
                        Min(SdSegment(x, y, 19f, 13f, 12f, 20f, r), SdSegment(x, y, 5f, 13f, 12f, 20f, r)));

                case DebugIconId.Users:
                    return Min(
                        SdStrokeCircle(x, y, 12f, 8.2f, 3.6f, r),
                        Min(SdSegment(x, y, 5.5f, 19.2f, 9f, 14.8f, r), Min(SdSegment(x, y, 9f, 14.8f, 15f, 14.8f, r), SdSegment(x, y, 15f, 14.8f, 18.5f, 19.2f, r))));

                default:
                    return SdStrokeCircle(x, y, 12f, 12f, 7f, r);
            }
        }

        private static float SdCircle(float x, float y, float cx, float cy, float radius)
        {
            float dx = x - cx;
            float dy = y - cy;
            return (float)Math.Sqrt(dx * dx + dy * dy) - radius;
        }

        private static float SdStrokeCircle(float x, float y, float cx, float cy, float radius, float halfStroke)
        {
            return Math.Abs(SdCircle(x, y, cx, cy, radius)) - halfStroke;
        }

        private static float SdSegment(float px, float py, float ax, float ay, float bx, float by, float halfStroke)
        {
            float pax = px - ax;
            float pay = py - ay;
            float bax = bx - ax;
            float bay = by - ay;
            float denom = bax * bax + bay * bay;
            float h = denom > 1e-6f ? Math.Max(0f, Math.Min(1f, (pax * bax + pay * bay) / denom)) : 0f;
            float dx = pax - bax * h;
            float dy = pay - bay * h;
            return (float)Math.Sqrt(dx * dx + dy * dy) - halfStroke;
        }

        private static float SdStrokeBox(float px, float py, float cx, float cy, float hx, float hy, float round, float halfStroke)
        {
            float qx = Math.Abs(px - cx) - (hx - round);
            float qy = Math.Abs(py - cy) - (hy - round);
            float outX = Math.Max(qx, 0f);
            float outY = Math.Max(qy, 0f);
            float outside = (float)Math.Sqrt(outX * outX + outY * outY);
            float inside = Math.Min(Math.Max(qx, qy), 0f);
            float d = outside + inside - round;
            return Math.Abs(d) - halfStroke;
        }

        private static float Min(float a, float b) => a < b ? a : b;
        private static float Min3(float a, float b, float c) => Min(Min(a, b), c);
    }
}
