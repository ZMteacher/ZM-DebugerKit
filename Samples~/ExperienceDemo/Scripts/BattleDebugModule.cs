using ZM.DebugerKit;

namespace ZM.DebugerKit.Samples
{
    /// <summary>
    /// F08 自定义调试模块示例（位于 Samples，核心框架不依赖任何业务类型）。
    /// 仅提供只读展示数据，UI 由 F07 调试面板统一绘制。
    /// </summary>
    public sealed class BattleDebugModule : IDebugModule
    {
        public string Id => "sample.battle";
        public string Title => L("战斗调试面板", "Battle Debug");

        public int CurrentWave { get; set; } = 1;
        public int AliveEnemies { get; set; } = 12;
        public float TeamDps { get; set; } = 3240.5f;
        public int NetworkRttMs { get; set; } = 38;
        public int ReconnectAttempts { get; set; }

        private static bool UseAsciiLabels
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return Debuger.cfg == null || Debuger.cfg.viewerFont == null;
#else
                return false;
#endif
            }
        }

        private static string L(string zh, string en) => UseAsciiLabels ? en : zh;

        public void CollectViewData(DebugModuleViewBuilder builder)
        {
            builder.Summary(L($"Wave {CurrentWave} | 存活 {AliveEnemies}", $"Wave {CurrentWave} | Alive {AliveEnemies}"));

            builder.Section(L("战局概览", "Combat Overview"))
                .Row(L("当前波次", "Wave"), CurrentWave, DebugValueTone.Info)
                .Row(L("存活敌人数", "Alive Enemies"), AliveEnemies, AliveEnemies > 20 ? DebugValueTone.Warning : DebugValueTone.Normal)
                .Row(L("队伍 DPS", "Team DPS"), $"{TeamDps:F1}", DebugValueTone.Success);

            builder.Section(L("联机状态", "Network State"))
                .Row(L("当前延迟", "RTT"), $"{NetworkRttMs} ms", NetworkRttMs > 120 ? DebugValueTone.Error : DebugValueTone.Success)
                .Row(L("重连次数", "Reconnects"), ReconnectAttempts, ReconnectAttempts > 0 ? DebugValueTone.Warning : DebugValueTone.Muted);
        }
    }
}
