namespace ZM.DebugerKit
{
    /// <summary>
    /// 日志严重级别。默认阈值为 Trace，兼容全部既有日志。
    /// </summary>
    public enum LogLevel
    {
        Trace = 0,
        Debug = 1,
        Info = 2,
        Warning = 3,
        Error = 4,
        Fatal = 5,
        Off = 6
    }

    /// <summary>
    /// 统一日志事件的来源标识，用于区分框架日志、Unity 原生日志与内部诊断。
    /// </summary>
    public enum LogEventSource
    {
        Debuger = 0,
        UnityNative = 1,
        InternalDiagnostic = 2
    }

    /// <summary>
    /// 运行时调试面板模式（保留枚举数值兼容既有序列化配置资产）。
    /// </summary>
    public enum DebugPanelMode
    {
        ModernViewer = 1,
        Disabled = 2
    }

    /// <summary>
    /// 配置中心内置预设类型。
    /// </summary>
    public enum DebugPresetKind
    {
        Development = 0,
        Testing = 1,
        Release = 2
    }

    /// <summary>
    /// 调试工具中心运行时配置资产的环境路由策略。
    /// </summary>
    public enum DebugEnvironmentRoutingMode
    {
        /// <summary>
        /// 固定使用当前选定并微调的一套配置（所有环境保持一致）。
        /// </summary>
        FixedPreset = 0,

        /// <summary>
        /// 按运行/构建环境自动选择预设：
        /// Unity 编辑器 -> Development，开发/提测包 (Development Build) -> Testing，正式包 -> Release。
        /// </summary>
        AutoByBuildEnvironment = 1
    }

    /// <summary>
    /// 当前运行时所处的构建环境分类。
    /// </summary>
    public enum RuntimeBuildEnvironment
    {
        Editor = 0,
        DevelopmentPlayer = 1,
        ReleasePlayer = 2
    }
}
