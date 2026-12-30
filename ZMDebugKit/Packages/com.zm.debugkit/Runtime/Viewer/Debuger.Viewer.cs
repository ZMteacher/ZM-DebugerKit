using System.Diagnostics;
using ZM.DebugerKit;

/// <summary>
/// F07 自研调试面板公开控制入口。
/// </summary>
public partial class Debuger
{
    [Conditional("OPEN_LOG")]
    public static void ShowViewer()
    {
        ZMDebugViewer.Show();
    }

    [Conditional("OPEN_LOG")]
    public static void HideViewer()
    {
        ZMDebugViewer.Hide();
    }

    [Conditional("OPEN_LOG")]
    public static void ToggleViewer()
    {
        ZMDebugViewer.Toggle();
    }

    /// <summary>
    /// 当前 F07 自研调试面板是否处于展开状态。
    /// </summary>
    public static bool IsViewerOpen
    {
        get
        {
#if OPEN_LOG
            return ZMDebugViewer.IsViewerOpen;
#else
            return false;
#endif
        }
    }

    /// <summary>
    /// 设置 F07 自研面板与 F05 性能浮层的用户字号倍率（范围 0.8~2.0，叠加自动分辨率/DPI 适配）。
    /// </summary>
    [Conditional("OPEN_LOG")]
    public static void SetViewerFontScale(float scale)
    {
        DebugThemePalette.SetUserUiScale(scale, persist: true);
    }
}
