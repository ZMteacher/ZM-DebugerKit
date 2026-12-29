using NUnit.Framework;
using UnityEngine;

namespace ZM.DebugerKit.Tests.Editor
{
    public class FrameRateDisplayTests
    {
        private GameObject mHost;
        private FrameRateDisplay mDisplay;

        [SetUp]
        public void SetUp()
        {
            mHost = new GameObject("FrameRateDisplayTestHost");
            mDisplay = mHost.AddComponent<FrameRateDisplay>();
        }

        [TearDown]
        public void TearDown()
        {
            if (mHost != null)
            {
                Object.DestroyImmediate(mHost);
            }
        }

        [Test]
        public void RecordFrame_ZeroNegativeNaNInfinity_NeverProducesNaNOrInfinity()
        {
            mDisplay.RecordFrame(0f);
            mDisplay.RecordFrame(-0.016f);
            mDisplay.RecordFrame(float.NaN);
            mDisplay.RecordFrame(float.PositiveInfinity);
            mDisplay.RecordFrame(float.NegativeInfinity);

            Assert.AreEqual(0f, mDisplay.CurrentFps);
            Assert.IsFalse(float.IsNaN(mDisplay.CurrentFps));
            Assert.IsFalse(float.IsInfinity(mDisplay.CurrentFps));
            Assert.AreEqual(" FPS:-- ", mDisplay.CachedText);
        }

        [Test]
        public void RecordFrame_FirstValidFrame_ReflectsActualFpsWithout10xSpike()
        {
            mDisplay.RecordFrame(1f / 60f);

            Assert.AreEqual(60f, mDisplay.CurrentFps, 0.5f);
            Assert.AreEqual(" FPS:60 ", mDisplay.CachedText);
        }

        [Test]
        public void RecordFrame_CachesDisplayTextAndThrottlesRefresh()
        {
            mDisplay.RefreshInterval = 0.25f;
            mDisplay.RecordFrame(1f / 60f);
            string firstReference = mDisplay.CachedText;
            Assert.AreEqual(" FPS:60 ", firstReference);

            // 未到刷新间隔，即便帧时间变化也不频繁重建文本
            mDisplay.RecordFrame(1f / 30f);
            Assert.AreSame(firstReference, mDisplay.CachedText);

            // 持续 30fps 超过刷新间隔后，文本刷新且稳定收敛
            for (int i = 0; i < 40; i++)
            {
                mDisplay.RecordFrame(1f / 30f);
            }

            Assert.AreEqual(30f, mDisplay.CurrentFps, 1.0f);
            Assert.AreEqual(" FPS:30 ", mDisplay.CachedText);
        }
    }
}
