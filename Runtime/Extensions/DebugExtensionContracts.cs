using System;
using System.Collections.Generic;

namespace ZM.DebugerKit
{
    /// <summary>
    /// S0 扩展视觉语义级别，由 F07 统一绘制，自定义模块无需依赖任何 UI 实现。
    /// </summary>
    public enum DebugValueTone
    {
        Normal = 0,
        Muted = 1,
        Info = 2,
        Success = 3,
        Warning = 4,
        Error = 5
    }

    /// <summary>
    /// 自定义调试模块提供的单条只读展示项。
    /// </summary>
    public sealed class DebugModuleRow
    {
        public string Section { get; }
        public string Label { get; }
        public string Value { get; }
        public DebugValueTone Tone { get; }

        public DebugModuleRow(string section, string label, string value, DebugValueTone tone = DebugValueTone.Normal)
        {
            Section = section ?? string.Empty;
            Label = label ?? string.Empty;
            Value = value ?? string.Empty;
            Tone = tone;
        }
    }

    /// <summary>
    /// 自定义调试模块的只读数据快照，仅包含展示文本与语义。
    /// </summary>
    public sealed class DebugModuleViewData
    {
        public string ModuleId { get; }
        public string Title { get; }
        public string Summary { get; }
        public IReadOnlyList<DebugModuleRow> Rows { get; }
        public bool HasError { get; }
        public string ErrorMessage { get; }

        public DebugModuleViewData(
            string moduleId,
            string title,
            string summary,
            IReadOnlyList<DebugModuleRow> rows,
            bool hasError = false,
            string errorMessage = null)
        {
            ModuleId = moduleId ?? string.Empty;
            Title = title ?? string.Empty;
            Summary = summary ?? string.Empty;
            Rows = rows ?? Array.Empty<DebugModuleRow>();
            HasError = hasError;
            ErrorMessage = errorMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// 模块按需填充只读视图数据的轻量构建器，自带条数与文本长度限制。
    /// </summary>
    public sealed class DebugModuleViewBuilder
    {
        public const int MaxRows = 128;
        public const int MaxTextLength = 512;

        private readonly List<DebugModuleRow> mRows = new List<DebugModuleRow>();
        private string mCurrentSection = string.Empty;
        private string mSummary = string.Empty;

        public bool IsTruncated { get; private set; }

        public DebugModuleViewBuilder Summary(string summary)
        {
            mSummary = ClampText(summary);
            return this;
        }

        public DebugModuleViewBuilder Section(string sectionTitle)
        {
            mCurrentSection = ClampText(sectionTitle);
            return this;
        }

        public DebugModuleViewBuilder Row(string label, object value, DebugValueTone tone = DebugValueTone.Normal)
        {
            if (mRows.Count >= MaxRows)
            {
                IsTruncated = true;
                return this;
            }

            string text = value == null ? "null" : value.ToString();
            mRows.Add(new DebugModuleRow(mCurrentSection, ClampText(label), ClampText(text), tone));
            return this;
        }

        private const string TruncatedZh = "条目超过上限（128），其余内容已省略";
        private const string TruncatedEn = "Row limit (128) exceeded; remaining rows omitted";

        internal DebugModuleViewData Build(string moduleId, string title)
        {
            if (IsTruncated)
            {
                mRows.Add(new DebugModuleRow(
                    mCurrentSection,
                    RuntimeHudUIKit.L("提示", "Notice"),
                    RuntimeHudUIKit.L(TruncatedZh, TruncatedEn),
                    DebugValueTone.Warning));
            }

            return new DebugModuleViewData(moduleId, title, mSummary, mRows);
        }

        internal static string ClampText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (text.Length <= MaxTextLength)
            {
                return text;
            }

            int safeLen = MaxTextLength;
            if (safeLen > 0 && char.IsHighSurrogate(text[safeLen - 1]))
            {
                safeLen--;
            }
            return text.Substring(0, safeLen) + "...";
        }
    }

    /// <summary>
    /// F08 自定义调试模块契约（S0 定稿）。
    /// 仅暴露稳定 ID、标题和按需获取只读展示数据的能力；UI 由 F07 统一绘制。
    /// </summary>
    public interface IDebugModule
    {
        string Id { get; }
        string Title { get; }
        void CollectViewData(DebugModuleViewBuilder builder);
    }

    /// <summary>
    /// 实时监视项的只读视图快照，供 F07 Watch 页统一绘制。
    /// </summary>
    public sealed class DebugWatchSnapshot
    {
        public string Id { get; }
        public string Name { get; }
        public string Group { get; }
        public string ValueText { get; }
        public bool HasSampled { get; }
        public bool HasError { get; }
        public string ErrorText { get; }
        public float IntervalSeconds { get; }
        public DateTime LastSampleUtc { get; }

        internal DebugWatchSnapshot(
            string id,
            string name,
            string group,
            string valueText,
            bool hasSampled,
            bool hasError,
            string errorText,
            float intervalSeconds,
            DateTime lastSampleUtc)
        {
            Id = id;
            Name = name;
            Group = group;
            ValueText = valueText;
            HasSampled = hasSampled;
            HasError = hasError;
            ErrorText = errorText;
            IntervalSeconds = intervalSeconds;
            LastSampleUtc = lastSampleUtc;
        }
    }

    /// <summary>
    /// F07 读取 F08 扩展数据的只读解耦契约，避免 F07 与 F08 互相直接依赖。
    /// </summary>
    internal interface IDebugExtensionDataSource
    {
        int ModuleCount { get; }
        int WatchCount { get; }
        void SweepDisposedOwners();
        void SampleVisibleWatches(double monotonicSeconds, DateTime utcNow);
        List<DebugWatchSnapshot> GetWatchSnapshots();
        List<DebugModuleViewData> CollectVisibleModuleViews();
    }

    /// <summary>
    /// 关宏或禁用时的零分配空释放句柄。
    /// </summary>
    internal sealed class NoOpDisposable : IDisposable
    {
        internal static readonly NoOpDisposable Instance = new NoOpDisposable();
        private NoOpDisposable() { }
        public void Dispose() { }
    }
}
