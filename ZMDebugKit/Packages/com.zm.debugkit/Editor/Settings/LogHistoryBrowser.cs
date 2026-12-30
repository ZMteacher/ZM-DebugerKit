using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F01 / F07 历史受管日志只读浏览模型（支持搜索、定位、大小、时间与分片识别，严禁无差别批量删除）。
    /// </summary>
    internal sealed class LogHistoryFileEntry
    {
        public string FileName { get; }
        public string FullPath { get; }
        public long SizeBytes { get; }
        public DateTime LastWriteLocal { get; }
        public bool IsManaged { get; }
        public bool IsClosed { get; }
        public bool IsShard { get; }
        public string ShardGroup { get; }

        public LogHistoryFileEntry(
            string fileName,
            string fullPath,
            long sizeBytes,
            DateTime lastWriteLocal,
            bool isManaged,
            bool isClosed,
            bool isShard,
            string shardGroup)
        {
            FileName = fileName;
            FullPath = fullPath;
            SizeBytes = sizeBytes;
            LastWriteLocal = lastWriteLocal;
            IsManaged = isManaged;
            IsClosed = isClosed;
            IsShard = isShard;
            ShardGroup = shardGroup;
        }
    }

    internal static class LogHistoryBrowser
    {
        internal static List<LogHistoryFileEntry> ScanDirectory(string directoryPath, string searchKeyword = null)
        {
            List<LogHistoryFileEntry> results = new List<LogHistoryFileEntry>();
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                return results;
            }

            Dictionary<string, ManagedFileRecord> managedMap = new Dictionary<string, ManagedFileRecord>(StringComparer.OrdinalIgnoreCase);
            try
            {
                LogFileManifest manifest = new LogFileManifest(directoryPath, _ => { });
                List<ManagedFileRecord> records = manifest.Load(out bool valid);
                if (valid && records != null)
                {
                    for (int i = 0; i < records.Count; i++)
                    {
                        managedMap[records[i].FileName] = records[i];
                    }
                }
            }
            catch
            {
                // 清单不可读时降级为只读目录列表，不崩溃
            }

            string keyword = string.IsNullOrWhiteSpace(searchKeyword) ? null : searchKeyword.Trim();
            string[] files;
            try
            {
                files = Directory.GetFiles(directoryPath, "*.log", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return results;
            }

            for (int i = 0; i < files.Length; i++)
            {
                string fullPath = files[i];
                string fileName = Path.GetFileName(fullPath);
                if (keyword != null && fileName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                try
                {
                    FileInfo info = new FileInfo(fullPath);
                    bool isManaged = managedMap.TryGetValue(fileName, out ManagedFileRecord record);
                    bool isClosed = isManaged && record.IsClosed;
                    bool isShard = TryExtractShardGroup(fileName, out string group);

                    results.Add(new LogHistoryFileEntry(
                        fileName,
                        fullPath,
                        info.Length,
                        info.LastWriteTime,
                        isManaged,
                        isClosed,
                        isShard,
                        group));
                }
                catch
                {
                    // 单个文件权限异常跳过
                }
            }

            results.Sort((a, b) => b.LastWriteLocal.CompareTo(a.LastWriteLocal));
            return results;
        }

        internal static string ReadTailPreview(string fullPath, int maxBytes = 16 * 1024)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            {
                return "文件不存在或已移走。";
            }

            try
            {
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    if (len == 0)
                    {
                        return "（空日志文件）";
                    }

                    int toRead = (int)Math.Min(len, Math.Max(1024, maxBytes));
                    if (len > toRead)
                    {
                        fs.Seek(len - toRead, SeekOrigin.Begin);
                    }

                    byte[] buffer = new byte[toRead];
                    int read = fs.Read(buffer, 0, toRead);
                    int offset = 0;
                    if (len > toRead)
                    {
                        // 从文件中间 seek 读取时可能落在多字节 UTF-8 字符的续字节（10xxxxxx），跳过最多 3 个续字节避免开头乱码
                        int maxSkip = Math.Min(3, read);
                        while (offset < maxSkip && (buffer[offset] & 0xC0) == 0x80)
                        {
                            offset++;
                        }
                    }

                    string text = Encoding.UTF8.GetString(buffer, offset, Math.Max(0, read - offset));
                    return len > toRead ? $"...（仅预览末尾 {FormatBytes(toRead)} / 总计 {FormatBytes(len)}）\n" + text : text;
                }
            }
            catch (Exception ex)
            {
                return $"无法读取预览（{ex.GetType().Name}: {ex.Message}）";
            }
        }

        internal static bool TryExtractShardGroup(string fileName, out string baseGroup)
        {
            baseGroup = fileName;
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            int partIdx = fileName.LastIndexOf(".part", StringComparison.OrdinalIgnoreCase);
            if (partIdx > 0 && fileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            {
                baseGroup = fileName.Substring(0, partIdx) + ".log";
                return true;
            }

            return false;
        }

        internal static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KiB";
            return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MiB";
        }
    }
}
