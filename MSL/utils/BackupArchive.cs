using ICSharpCode.SharpZipLib.Zip;
using MSL.langs;
using MSL.utils.Config;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FilterMode = MSL.utils.Config.ServerConfig.BackupFilterMode;

namespace MSL.utils
{
    internal static class BackupArchive
    {
        private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
        private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

        public static List<string> NormalizePaths(FilterMode mode, IEnumerable<string> paths)
        {
            if (!Enum.IsDefined(typeof(FilterMode), mode))
                throw new ArgumentException(LanguageManager.Instance["SR_BackupInvalidMode"]);

            // 关闭筛选时保留上次的输入，但不让隐藏的规则影响默认备份。
            var result = (paths ?? Array.Empty<string>()).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => mode == FilterMode.Disabled ? line.Trim() : NormalizePath(line))
                .Distinct(PathComparer).ToList();
            if (mode == FilterMode.AllowList && result.Count == 0)
                throw new ArgumentException(LanguageManager.Instance["SR_BackupAllowListEmpty"]);
            return result;
        }

        private static string NormalizePath(string line)
        {
            string path = line.Trim().Replace('\\', '/');
            var parts = path.Split('/').Where(part => part != "" && part != ".").ToArray();
            if (path.StartsWith("/") || parts.Length == 0 || parts.Any(part =>
                part == ".." || part.IndexOfAny(InvalidChars) >= 0 || part.EndsWith(".") || part.EndsWith(" ")))
                throw new ArgumentException(string.Format(LanguageManager.Instance["SR_BackupInvalidRule"], line));
            return string.Join("/", parts);
        }

        // 只遍历选中的目录和通向选中项的父目录，压缩包内始终保留相对于实例目录的路径。
        private static IEnumerable<(FileInfo File, string Entry)> SelectFiles(
            string serverBase, string worldName, string destination, ServerConfig.BackupConfig config)
        {
            var rules = NormalizePaths(config.FilterMode, config.FilterPaths);
            var included = new HashSet<string>(PathComparer);
            var excluded = new HashSet<string>(PathComparer);
            if (config.FilterMode == FilterMode.AllowList)
                included.UnionWith(rules);
            else
            {
                worldName = NormalizePath(string.IsNullOrEmpty(worldName) ? "world" : worldName);
                included.UnionWith(new[] { worldName, worldName + "_nether", worldName + "_the_end" });
                if (!included.Any(path => Directory.Exists(Path.Combine(serverBase, path))))
                    throw new DirectoryNotFoundException(LanguageManager.Instance["SR_NoWorldFolder"]);
                if (config.FilterMode == FilterMode.BlockList)
                    excluded.UnionWith(rules);
            }

            var ancestors = new HashSet<string>(PathComparer);
            foreach (string path in included)
                for (int i = path.IndexOf('/'); i >= 0; i = path.IndexOf('/', i + 1))
                    ancestors.Add(path.Substring(0, i));

            return Walk(new DirectoryInfo(serverBase), "", false);

            IEnumerable<(FileInfo, string)> Walk(DirectoryInfo directory, string prefix, bool entireDirectory)
            {
                foreach (var entry in directory.EnumerateFileSystemInfos())
                {
                    string relative = prefix + entry.Name;
                    bool selected = entireDirectory || included.Contains(relative);
                    if ((!selected && !ancestors.Contains(relative)) || excluded.Contains(relative) ||
                        (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;

                    if (entry is DirectoryInfo folder)
                    {
                        if (PathComparer.Equals(folder.FullName, destination) ||
                            PathComparer.Equals(relative, "msl-backups")) continue;
                        foreach (var file in Walk(folder, relative + "/", selected))
                            yield return file;
                    }
                    else if (entry is FileInfo file && selected &&
                        (entireDirectory || config.FilterMode == FilterMode.AllowList) &&
                        !PathComparer.Equals(entry.Name, "session.lock"))
                    {
                        yield return (file, relative);
                    }
                }
            }
        }

        public static void Create(string serverBase, string worldName, string backupPath, ServerConfig.BackupConfig config)
        {
            string destination = Path.GetDirectoryName(Path.GetFullPath(backupPath));
            var files = SelectFiles(serverBase, worldName, destination, config);
            Directory.CreateDirectory(destination);
            string temporary = Path.Combine(destination, Path.GetRandomFileName());
            var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write);
            try
            {
                bool hasFiles = false;
                using (output)
                using (var zip = new ZipOutputStream(output))
                {
                    zip.SetLevel(5);
                    foreach (var (file, entry) in files)
                    {
                        try
                        {
                            using var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            zip.PutNextEntry(new ZipEntry(entry) { DateTime = file.LastWriteTime });
                            input.CopyTo(zip);
                            zip.CloseEntry();
                            hasFiles = true;
                        }
                        catch (IOException ex)
                        {
                            throw new IOException(string.Format(LanguageManager.Instance["SR_ExclusiveLockError"], entry, ex.Message), ex);
                        }
                    }
                }
                if (!hasFiles)
                    throw new InvalidOperationException(LanguageManager.Instance["SR_BackupNoMatches"]);

                // 成功关闭 ZIP 后才发布新备份，同名文件也不会被覆盖。
                File.Move(temporary, backupPath);
            }
            catch
            {
                File.Delete(temporary);
                throw;
            }
        }
    }
}
