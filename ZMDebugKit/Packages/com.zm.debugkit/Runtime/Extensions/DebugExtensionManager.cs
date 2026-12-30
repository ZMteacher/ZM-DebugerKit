using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F08 自定义调试模块与运行时数据监视管理器。
    /// - 严格有界（最多 256 个监视项、64 个自定义模块、每帧最多采样 32 项）
    /// - 仅在对应页面可见且到达间隔时在主线程调用 getter / CollectViewData（默认 4 Hz）
    /// - 对 UnityEngine.Object owner 主动检测销毁语义并清空委托，彻底切断闭包强引用泄漏
    /// - 重复 ID 不覆盖其他活跃模块；旧句柄释放绝不误注销新实例
    /// </summary>
    internal sealed class DebugExtensionManager : IDebugExtensionDataSource
    {
        internal const int MaxWatches = 256;
        internal const int MaxModules = 64;
        internal const int MaxWatchSamplesPerFrame = 32;
        internal const float DefaultWatchIntervalSeconds = 0.25f; // 4 Hz
        internal const float MinWatchIntervalSeconds = 0.05f;

        private static readonly DebugExtensionManager sShared = new DebugExtensionManager();
        internal static DebugExtensionManager Shared => sShared;

        private sealed class OwnerTracker
        {
            private readonly bool mHasOwner;
            private readonly bool mIsUnityObject;
            private UnityEngine.Object mUnityOwner;
            private WeakReference<object> mWeakOwner;

            public OwnerTracker(object owner)
            {
                if (owner == null)
                {
                    mHasOwner = false;
                    return;
                }

                mHasOwner = true;
                if (owner is UnityEngine.Object uo)
                {
                    mIsUnityObject = true;
                    mUnityOwner = uo;
                }
                else
                {
                    mIsUnityObject = false;
                    mWeakOwner = new WeakReference<object>(owner);
                }
            }

            public bool IsDead()
            {
                if (!mHasOwner) return false;
                if (mIsUnityObject)
                {
                    return mUnityOwner == null;
                }

                return mWeakOwner == null || !mWeakOwner.TryGetTarget(out _);
            }

            public void Clear()
            {
                mUnityOwner = null;
                mWeakOwner = null;
            }
        }

        private sealed class WatchEntry
        {
            public long Token;
            public string Id;
            public string Name;
            public string Group;
            public float IntervalSeconds;
            public Func<string, (bool changed, string text)> Sampler;
            public OwnerTracker Owner;
            public bool HasSampled;
            public bool HasError;
            public string ValueText = string.Empty;
            public string ErrorText = string.Empty;
            public double LastSampleMonotonic = double.MinValue;
            public DateTime LastSampleUtc;
            public long LastErrorWarnTicks;

            public void ClearReferences()
            {
                Sampler = null;
                Owner?.Clear();
            }
        }

        private sealed class ModuleEntry
        {
            public long Token;
            public string Id;
            public string Title;
            public IDebugModule Module;
            public OwnerTracker Owner;
            public long LastErrorWarnTicks;

            public void ClearReferences()
            {
                Module = null;
                Owner?.Clear();
            }
        }

        private sealed class RegistrationHandle : IDisposable
        {
            private Action mOnDispose;

            public RegistrationHandle(Action onDispose)
            {
                mOnDispose = onDispose;
            }

            public void Dispose()
            {
                Action action = Interlocked.Exchange(ref mOnDispose, null);
                action?.Invoke();
            }
        }

        private readonly object mLock = new object();
        private readonly List<WatchEntry> mWatches = new List<WatchEntry>();
        private readonly List<ModuleEntry> mModules = new List<ModuleEntry>();
        private readonly List<WatchEntry> mSampleScratch = new List<WatchEntry>(MaxWatchSamplesPerFrame);
        private readonly List<ModuleEntry> mModuleScratch = new List<ModuleEntry>(16);
        private long mNextToken;
        private int mWatchCursor;
        private int mSceneHookSubscribed;

        public int ModuleCount
        {
            get { lock (mLock) return mModules.Count; }
        }

        public int WatchCount
        {
            get { lock (mLock) return mWatches.Count; }
        }

        internal void EnsureSceneUnloadHook()
        {
            if (Interlocked.Exchange(ref mSceneHookSubscribed, 1) == 0)
            {
                try
                {
                    SceneManager.sceneUnloaded += OnSceneUnloaded;
                }
                catch
                {
                    Interlocked.Exchange(ref mSceneHookSubscribed, 0);
                }
            }
        }

        internal void ResetSession()
        {
            if (Interlocked.Exchange(ref mSceneHookSubscribed, 0) == 1)
            {
                try
                {
                    SceneManager.sceneUnloaded -= OnSceneUnloaded;
                }
                catch
                {
                    // 忽略离线单测卸载异常
                }
            }

            lock (mLock)
            {
                for (int i = 0; i < mWatches.Count; i++) mWatches[i].ClearReferences();
                for (int i = 0; i < mModules.Count; i++) mModules[i].ClearReferences();
                mWatches.Clear();
                mModules.Clear();
                mWatchCursor = 0;
            }
        }

        internal IDisposable RegisterWatch(
            string name,
            Func<object> getter,
            object owner,
            string group,
            float intervalSeconds)
        {
            if (string.IsNullOrWhiteSpace(name) || getter == null)
            {
                return NoOpDisposable.Instance;
            }

            return RegisterWatchCore(
                name,
                prevText =>
                {
                    object val = getter();
                    string text = val == null ? "null" : DebugModuleViewBuilder.ClampText(val.ToString());
                    return (!string.Equals(prevText, text, StringComparison.Ordinal), text);
                },
                owner,
                group,
                intervalSeconds);
        }

        internal IDisposable RegisterWatchTyped<T>(
            string name,
            Func<T> getter,
            object owner,
            string group,
            float intervalSeconds)
        {
            if (string.IsNullOrWhiteSpace(name) || getter == null)
            {
                return NoOpDisposable.Instance;
            }

            Type t = typeof(T);
            bool cacheImmutableValue = t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);
            bool hasPrev = false;
            T prevVal = default;
            EqualityComparer<T> cmp = cacheImmutableValue ? EqualityComparer<T>.Default : null;

            return RegisterWatchCore(
                name,
                prevText =>
                {
                    T val = getter();
                    if (prevText != null && cacheImmutableValue && hasPrev && cmp.Equals(prevVal, val))
                    {
                        return (false, prevText);
                    }

                    hasPrev = true;
                    prevVal = val;
                    string text = val == null ? "null" : DebugModuleViewBuilder.ClampText(val.ToString());
                    return (true, text);
                },
                owner,
                group,
                intervalSeconds);
        }

        private IDisposable RegisterWatchCore(
            string name,
            Func<string, (bool changed, string text)> sampler,
            object owner,
            string group,
            float intervalSeconds)
        {
            OwnerTracker tracker = new OwnerTracker(owner);
            if (tracker.IsDead())
            {
                return NoOpDisposable.Instance;
            }

            EnsureSceneUnloadHook();

            string safeName = DebugModuleViewBuilder.ClampText(name.Trim());
            string safeGroup = string.IsNullOrWhiteSpace(group) ? string.Empty : DebugModuleViewBuilder.ClampText(group.Trim());
            float safeInterval = (float.IsNaN(intervalSeconds) || float.IsInfinity(intervalSeconds) || intervalSeconds <= 0f)
                ? DefaultWatchIntervalSeconds
                : Math.Max(MinWatchIntervalSeconds, intervalSeconds);

            string watchId = string.IsNullOrEmpty(safeGroup) ? safeName : (safeGroup + "/" + safeName);

            string limitWarning = null;
            lock (mLock)
            {
                SweepDisposedOwnersLocked();
                if (mWatches.Count >= MaxWatches)
                {
                    limitWarning = $"[ZMDebugKit] Watch 注册数已达上限（{MaxWatches}），已忽略 \"{watchId}\"。";
                }
                else
                {
                    long token = Interlocked.Increment(ref mNextToken);
                    WatchEntry entry = new WatchEntry
                    {
                        Token = token,
                        Id = watchId,
                        Name = safeName,
                        Group = safeGroup,
                        IntervalSeconds = safeInterval,
                        Sampler = sampler,
                        Owner = tracker
                    };
                    mWatches.Add(entry);
                    return new RegistrationHandle(() => UnregisterWatchByToken(token));
                }
            }

            if (limitWarning != null)
            {
                ReportRateLimitedWarning(limitWarning);
            }
            return NoOpDisposable.Instance;
        }

        internal bool Unwatch(string idOrName)
        {
            if (string.IsNullOrWhiteSpace(idOrName)) return false;
            string target = idOrName.Trim();
            string clampedTarget = DebugModuleViewBuilder.ClampText(target);
            bool removedAny = false;

            lock (mLock)
            {
                for (int i = mWatches.Count - 1; i >= 0; i--)
                {
                    WatchEntry w = mWatches[i];
                    if (string.Equals(w.Id, target, StringComparison.Ordinal)
                        || string.Equals(w.Name, target, StringComparison.Ordinal)
                        || string.Equals(w.Id, clampedTarget, StringComparison.Ordinal)
                        || string.Equals(w.Name, clampedTarget, StringComparison.Ordinal))
                    {
                        w.ClearReferences();
                        mWatches.RemoveAt(i);
                        if (i < mWatchCursor && mWatchCursor > 0) mWatchCursor--;
                        removedAny = true;
                    }
                }
            }

            return removedAny;
        }

        internal IDisposable RegisterModule(IDebugModule module, object owner)
        {
            if (module == null || string.IsNullOrWhiteSpace(module.Id))
            {
                ReportRateLimitedWarning("[ZMDebugKit] 注册自定义调试模块失败：模块或模块 Id 不能为空。");
                return NoOpDisposable.Instance;
            }

            OwnerTracker tracker = new OwnerTracker(owner);
            if (tracker.IsDead())
            {
                return NoOpDisposable.Instance;
            }

            EnsureSceneUnloadHook();

            string moduleId = DebugModuleViewBuilder.ClampText(module.Id.Trim());
            string title = string.IsNullOrWhiteSpace(module.Title) ? moduleId : DebugModuleViewBuilder.ClampText(module.Title.Trim());

            string rejectWarning = null;
            lock (mLock)
            {
                SweepDisposedOwnersLocked();

                for (int i = 0; i < mModules.Count; i++)
                {
                    if (string.Equals(mModules[i].Id, moduleId, StringComparison.Ordinal))
                    {
                        // 明确冲突策略：拒绝覆盖其他活跃模块，保护已有注册
                        rejectWarning = $"[ZMDebugKit] 自定义调试模块 ID 冲突：\"{moduleId}\" 已注册，本次重复注册已拒绝且未覆盖原模块。";
                        break;
                    }
                }

                if (rejectWarning == null)
                {
                    if (mModules.Count >= MaxModules)
                    {
                        rejectWarning = $"[ZMDebugKit] 自定义调试模块数已达上限（{MaxModules}），已忽略 \"{moduleId}\"。";
                    }
                    else
                    {
                        long token = Interlocked.Increment(ref mNextToken);
                        ModuleEntry entry = new ModuleEntry
                        {
                            Token = token,
                            Id = moduleId,
                            Title = title,
                            Module = module,
                            Owner = tracker
                        };
                        mModules.Add(entry);
                        return new RegistrationHandle(() => UnregisterModuleByToken(token));
                    }
                }
            }

            if (rejectWarning != null)
            {
                ReportRateLimitedWarning(rejectWarning);
            }
            return NoOpDisposable.Instance;
        }

        internal bool UnregisterModule(string moduleId)
        {
            if (string.IsNullOrWhiteSpace(moduleId)) return false;
            string target = moduleId.Trim();
            string clampedTarget = DebugModuleViewBuilder.ClampText(target);

            lock (mLock)
            {
                for (int i = mModules.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(mModules[i].Id, target, StringComparison.Ordinal)
                        || string.Equals(mModules[i].Id, clampedTarget, StringComparison.Ordinal))
                    {
                        mModules[i].ClearReferences();
                        mModules.RemoveAt(i);
                        return true;
                    }
                }
            }

            return false;
        }

        public void SweepDisposedOwners()
        {
            lock (mLock)
            {
                SweepDisposedOwnersLocked();
            }
        }

        /// <summary>
        /// 仅在 Watch 页可见时由主线程调用：按单帧采样上限与各自间隔执行 getter。
        /// 单个 getter 抛错仅标记该项失败并允许后续恢复，不影响其他监视项。
        /// </summary>
        public void SampleVisibleWatches(double monotonicSeconds, DateTime utcNow)
        {
            mSampleScratch.Clear();
            try
            {
                lock (mLock)
                {
                    SweepDisposedOwnersLocked();
                    int count = mWatches.Count;
                    if (count == 0) return;

                    int checkedCount = 0;
                    while (checkedCount < count && mSampleScratch.Count < MaxWatchSamplesPerFrame)
                    {
                        if (mWatchCursor >= count) mWatchCursor = 0;
                        WatchEntry entry = mWatches[mWatchCursor++];
                        checkedCount++;

                        if (entry.Sampler == null) continue;
                        if (entry.LastSampleMonotonic == double.MinValue
                            || (monotonicSeconds - entry.LastSampleMonotonic) >= entry.IntervalSeconds)
                        {
                            mSampleScratch.Add(entry);
                        }
                    }
                }

                for (int i = 0; i < mSampleScratch.Count; i++)
                {
                    WatchEntry entry = mSampleScratch[i];
                    Func<string, (bool changed, string text)> sampler = entry.Sampler;
                    if (sampler == null || entry.Owner.IsDead())
                    {
                        continue;
                    }

                    try
                    {
                        (bool changed, string text) = sampler(entry.HasError ? null : entry.ValueText);
                        if (changed || !entry.HasSampled || entry.HasError)
                        {
                            entry.ValueText = text ?? string.Empty;
                        }
                        entry.HasError = false;
                        entry.ErrorText = string.Empty;
                        entry.HasSampled = true;
                    }
                    catch (Exception ex)
                    {
                        entry.HasError = true;
                        entry.ErrorText = ex.GetType().Name;
                        entry.HasSampled = true;
                        ReportEntryWarning(ref entry.LastErrorWarnTicks, $"[ZMDebugKit] Watch \"{entry.Id}\" 采样异常（{ex.GetType().Name}），已隔离失败状态。");
                    }

                    entry.LastSampleMonotonic = monotonicSeconds;
                    entry.LastSampleUtc = utcNow;
                }
            }
            finally
            {
                mSampleScratch.Clear();
            }
        }

        public List<DebugWatchSnapshot> GetWatchSnapshots()
        {
            lock (mLock)
            {
                SweepDisposedOwnersLocked();
                List<DebugWatchSnapshot> result = new List<DebugWatchSnapshot>(mWatches.Count);
                for (int i = 0; i < mWatches.Count; i++)
                {
                    WatchEntry w = mWatches[i];
                    result.Add(new DebugWatchSnapshot(
                        w.Id, w.Name, w.Group, w.ValueText, w.HasSampled, w.HasError, w.ErrorText, w.IntervalSeconds, w.LastSampleUtc));
                }
                return result;
            }
        }

        public List<DebugModuleViewData> CollectVisibleModuleViews()
        {
            mModuleScratch.Clear();
            try
            {
                lock (mLock)
                {
                    SweepDisposedOwnersLocked();
                    mModuleScratch.AddRange(mModules);
                }

                List<DebugModuleViewData> views = new List<DebugModuleViewData>(mModuleScratch.Count);
                for (int i = 0; i < mModuleScratch.Count; i++)
                {
                    ModuleEntry entry = mModuleScratch[i];
                    IDebugModule module = entry.Module;
                    if (module == null || entry.Owner.IsDead())
                    {
                        continue;
                    }

                    try
                    {
                        DebugModuleViewBuilder builder = new DebugModuleViewBuilder();
                        module.CollectViewData(builder);
                        views.Add(builder.Build(entry.Id, entry.Title));
                    }
                    catch (Exception ex)
                    {
                        ReportEntryWarning(ref entry.LastErrorWarnTicks, $"[ZMDebugKit] 自定义模块 \"{entry.Id}\" 视图采集失败（{ex.GetType().Name}），已隔离该模块。");
                        views.Add(new DebugModuleViewData(
                            entry.Id,
                            entry.Title,
                            string.Empty,
                            Array.Empty<DebugModuleRow>(),
                            hasError: true,
                            errorMessage: ex.GetType().Name));
                    }
                }

                return views;
            }
            finally
            {
                mModuleScratch.Clear();
            }
        }

        private void UnregisterWatchByToken(long token)
        {
            lock (mLock)
            {
                for (int i = mWatches.Count - 1; i >= 0; i--)
                {
                    if (mWatches[i].Token == token)
                    {
                        mWatches[i].ClearReferences();
                        mWatches.RemoveAt(i);
                        if (i < mWatchCursor && mWatchCursor > 0) mWatchCursor--;
                        return;
                    }
                }
            }
        }

        private void UnregisterModuleByToken(long token)
        {
            lock (mLock)
            {
                for (int i = mModules.Count - 1; i >= 0; i--)
                {
                    if (mModules[i].Token == token)
                    {
                        mModules[i].ClearReferences();
                        mModules.RemoveAt(i);
                        return;
                    }
                }
            }
        }

        private void SweepDisposedOwnersLocked()
        {
            for (int i = mWatches.Count - 1; i >= 0; i--)
            {
                if (mWatches[i].Owner.IsDead())
                {
                    mWatches[i].ClearReferences();
                    mWatches.RemoveAt(i);
                }
            }

            for (int i = mModules.Count - 1; i >= 0; i--)
            {
                if (mModules[i].Owner.IsDead())
                {
                    mModules[i].ClearReferences();
                    mModules.RemoveAt(i);
                }
            }

            if (mWatchCursor >= mWatches.Count)
            {
                mWatchCursor = 0;
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            SweepDisposedOwners();
        }

        private static void ReportEntryWarning(ref long lastTicks, string message)
        {
            long now = Stopwatch.GetTimestamp();
            long prev = Interlocked.Read(ref lastTicks);
            if (prev != 0 && (now - prev) < Stopwatch.Frequency * 5)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref lastTicks, now, prev) == prev)
            {
                using (LogEventHub.EnterInternalDiagnosticScope())
                {
                    UnityEngine.Debug.LogWarning(message);
                }
            }
        }

        private static long sLastGlobalWarningTicks;

        private static void ReportRateLimitedWarning(string message)
        {
            ReportEntryWarning(ref sLastGlobalWarningTicks, message);
        }
    }
}
