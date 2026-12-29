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
using UnityEngine;

namespace ZM.DebugerKit
{
    public class FrameRateDisplay : MonoBehaviour
    {
        private const float MinValidDeltaTime = 0.0001f;
        private const float MaxReasonableDeltaTime = 5.0f;
        private const float SmoothingFactor = 0.1f;
        private const float DefaultRefreshInterval = 0.2f;

        private float mSmoothedDeltaTime;
        private bool mHasValidSample;
        private float mRefreshAccumulator;
        private int mLastDisplayedFps = -1;
        private string mCachedText = " FPS:-- ";
        private GUIStyle mStyle;
        private Rect mLabelRect = new Rect(0, 0, 500, 300);

        internal float RefreshInterval { get; set; } = DefaultRefreshInterval;
        internal float CurrentFps => mHasValidSample && mSmoothedDeltaTime >= MinValidDeltaTime ? 1.0f / mSmoothedDeltaTime : 0f;
        internal string CachedText => mCachedText;

        private void Awake()
        {
            // 纯手动 Rect 绘制，关闭 GUILayout 省去每帧 Layout 阶段与 GC 分配
            useGUILayout = false;
            EnsureStyle();
        }

        private void Update()
        {
            RecordFrame(Time.unscaledDeltaTime);
        }

        internal void RecordFrame(float unscaledDeltaTime)
        {
            if (float.IsNaN(unscaledDeltaTime) || float.IsInfinity(unscaledDeltaTime) || unscaledDeltaTime <= 0f)
            {
                return;
            }

            float clampedDt = Mathf.Clamp(unscaledDeltaTime, MinValidDeltaTime, MaxReasonableDeltaTime);
            if (!mHasValidSample)
            {
                mSmoothedDeltaTime = clampedDt;
                mHasValidSample = true;
                UpdateCachedText(force: true);
                return;
            }

            mSmoothedDeltaTime += (clampedDt - mSmoothedDeltaTime) * SmoothingFactor;
            mRefreshAccumulator += unscaledDeltaTime;

            if (mRefreshAccumulator >= RefreshInterval)
            {
                mRefreshAccumulator = 0f;
                UpdateCachedText(force: false);
            }
        }

        private void UpdateCachedText(bool force)
        {
            if (!mHasValidSample || mSmoothedDeltaTime < MinValidDeltaTime)
            {
                return;
            }

            float fps = 1.0f / mSmoothedDeltaTime;
            if (float.IsNaN(fps) || float.IsInfinity(fps))
            {
                return;
            }

            int roundedFps = Mathf.Max(0, Mathf.RoundToInt(fps));
            if (force || roundedFps != mLastDisplayedFps)
            {
                mLastDisplayedFps = roundedFps;
                mCachedText = $" FPS:{roundedFps} ";
            }
        }

        private void EnsureStyle()
        {
            if (mStyle != null)
            {
                return;
            }

            mStyle = new GUIStyle
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 35
            };
            mStyle.normal.background = null;
            mStyle.normal.textColor = Color.red;
        }

        private void OnGUI()
        {
            // 现代磨砂面板、F05 性能浮层或无头静默压测运行期间自动让位，确保无重叠且压测 0 HUD 干扰
            if (PerformanceOverlay.IsOverlayVisible || ZMDebugViewer.IsActiveInstancePresent || PerformanceMonitorService.IsHeadlessBenchmarkRunning)
            {
                return;
            }

            EnsureStyle();
            GUI.Label(mLabelRect, mCachedText, mStyle);
        }
    }
}
