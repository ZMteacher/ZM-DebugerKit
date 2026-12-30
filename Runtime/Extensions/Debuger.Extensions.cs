using System;
using ZM.DebugerKit;

/// <summary>
/// F08 自定义调试模块与运行时数据监视公开入口。
/// 返回值 API 不使用 [Conditional("OPEN_LOG")]；关宏时返回安全空句柄且不保留任何委托或回调引用。
/// </summary>
public partial class Debuger
{
    /// <summary>
    /// 注册一个按需采样的运行时数据监视项（默认 4 Hz，仅在 Watch 页可见时采样）。
    /// 支持两参数简化调用 Watch("当前金币", () => player.Gold)，以及显式指定 owner / group / intervalSeconds。
    /// </summary>
    public static IDisposable Watch(
        string name,
        Func<object> getter,
        object owner = null,
        string group = null,
        float intervalSeconds = 0.25f)
    {
#if OPEN_LOG
        ZMDebugViewer.BindExtensionDataSource(DebugExtensionManager.Shared);
        return DebugExtensionManager.Shared.RegisterWatch(name, getter, owner, group, intervalSeconds);
#else
        return NoOpDisposable.Instance;
#endif
    }

    /// <summary>
    /// 泛型零装箱监视重载：对 int / float / bool / enum 等值类型免除每周期装箱，且在数值未变时复用缓存文本零 GC。
    /// </summary>
    public static IDisposable Watch<T>(
        string name,
        Func<T> getter,
        object owner = null,
        string group = null,
        float intervalSeconds = 0.25f)
    {
#if OPEN_LOG
        ZMDebugViewer.BindExtensionDataSource(DebugExtensionManager.Shared);
        return DebugExtensionManager.Shared.RegisterWatchTyped(name, getter, owner, group, intervalSeconds);
#else
        return NoOpDisposable.Instance;
#endif
    }

    public static bool Unwatch(string idOrName)
    {
#if OPEN_LOG
        return DebugExtensionManager.Shared.Unwatch(idOrName);
#else
        return false;
#endif
    }

    /// <summary>
    /// 注册一个只读自定义调试模块，UI 由 F07 调试面板统一绘制。
    /// 重复 ID 不会覆盖其他活跃模块；旧句柄 Dispose 不会注销新实例。
    /// </summary>
    public static IDisposable RegisterModule(IDebugModule module, object owner = null)
    {
#if OPEN_LOG
        ZMDebugViewer.BindExtensionDataSource(DebugExtensionManager.Shared);
        return DebugExtensionManager.Shared.RegisterModule(module, owner);
#else
        return NoOpDisposable.Instance;
#endif
    }

    public static bool UnregisterModule(string moduleId)
    {
#if OPEN_LOG
        return DebugExtensionManager.Shared.UnregisterModule(moduleId);
#else
        return false;
#endif
    }
}
