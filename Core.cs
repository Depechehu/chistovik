using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace TihayaChistka
{
    public enum CleanCategoryKind
    {
        Directory,
        RecycleBin
    }

    /// <summary>Раздел очистки: что удалять и какие файлы не трогать.</summary>
    public sealed class CleanCategory
    {
        public string Id;
        public string Title;
        public string Description;
        public bool DefaultChecked;
        public CleanCategoryKind Kind;
        public List<string> Patterns = new List<string>();
        /// <summary>Файлы моложе этого возраста не удаляются (защита от свежих временных файлов).</summary>
        public TimeSpan MinAge = TimeSpan.Zero;
    }

    public sealed class CleanScanResult
    {
        public long Bytes;
        public int Files;
        public string Error;
    }

    public sealed class CleanResult
    {
        public long FreedBytes;
        public int DeletedFiles;
        public int Skipped;
        public string Error;
    }

    /// <summary>
    /// Ядро «Тихой чистки»: категории мусора, подсчёт размера, безопасное удаление
    /// (без перехода по симлинкам и junction-точкам) и работа с корзиной Windows.
    /// </summary>
    public static class Core
    {
        public const string Version = "1.0.0";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHQUERYRBINFO
        {
            public uint cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBinW(string pszRootPath, ref SHQUERYRBINFO info);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string pszRootPath, uint flags);

        public static List<CleanCategory> BuildDefaultCategories()
        {
            List<CleanCategory> list = new List<CleanCategory>();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

            CleanCategory temp = new CleanCategory();
            temp.Id = "user-temp";
            temp.Title = "Временные файлы пользователя";
            temp.Description = "Папка %TEMP%: файлы старше 1 часа, свежие не трогаем";
            temp.DefaultChecked = true;
            temp.Kind = CleanCategoryKind.Directory;
            temp.Patterns.Add(Path.GetTempPath());
            temp.MinAge = TimeSpan.FromHours(1);
            list.Add(temp);

            if (!string.IsNullOrEmpty(windir))
            {
                string sysTemp = Path.Combine(windir, "Temp");
                if (!SamePath(sysTemp, Path.GetTempPath()))
                {
                    CleanCategory c = new CleanCategory();
                    c.Id = "system-temp";
                    c.Title = "Временные файлы Windows";
                    c.Description = @"Папка Windows\Temp: файлы старше 1 часа (что доступно для записи)";
                    c.DefaultChecked = true;
                    c.Kind = CleanCategoryKind.Directory;
                    c.Patterns.Add(sysTemp);
                    c.MinAge = TimeSpan.FromHours(1);
                    list.Add(c);
                }
            }

            CleanCategory browsers = new CleanCategory();
            browsers.Id = "browser-cache";
            browsers.Title = "Кэш браузеров";
            browsers.Description = "Chrome, Edge, Яндекс Браузер, Opera, Firefox — только кэш, без истории, паролей и cookies";
            browsers.DefaultChecked = true;
            browsers.Kind = CleanCategoryKind.Directory;
            AddBrowserPatterns(browsers, local, "Google\\Chrome\\User Data");
            AddBrowserPatterns(browsers, local, "Microsoft\\Edge\\User Data");
            AddBrowserPatterns(browsers, local, "Yandex\\YandexBrowser\\User Data");
            AddBrowserPatterns(browsers, local, "Chromium\\User Data");
            AddSimpleCache(browsers, local, "Opera Software\\Opera Stable");
            AddSimpleCache(browsers, local, "Opera Software\\Opera GX Stable");
            if (!string.IsNullOrEmpty(local)) browsers.Patterns.Add(Path.Combine(Path.Combine(Path.Combine(local, "Mozilla\\Firefox\\Profiles"), "*"), "cache2"));
            if (!string.IsNullOrEmpty(roaming)) browsers.Patterns.Add(Path.Combine(Path.Combine(Path.Combine(roaming, "Mozilla\\Firefox\\Profiles"), "*"), "cache2"));
            list.Add(browsers);

            CleanCategory inet = new CleanCategory();
            inet.Id = "windows-cache";
            inet.Title = "Кэш Windows (INetCache)";
            inet.Description = "Кэш Проводника и программ, использующих WinINet";
            inet.DefaultChecked = true;
            inet.Kind = CleanCategoryKind.Directory;
            if (!string.IsNullOrEmpty(local)) inet.Patterns.Add(Path.Combine(local, "Microsoft\\Windows\\INetCache"));
            list.Add(inet);

            CleanCategory reports = new CleanCategory();
            reports.Id = "error-reports";
            reports.Title = "Отчёты об ошибках и дампы";
            reports.Description = "Архивы WER и CrashDumps: диагностика упавших программ";
            reports.DefaultChecked = true;
            reports.Kind = CleanCategoryKind.Directory;
            reports.MinAge = TimeSpan.FromHours(1);
            if (!string.IsNullOrEmpty(common))
            {
                reports.Patterns.Add(Path.Combine(common, "Microsoft\\Windows\\WER\\ReportQueue"));
                reports.Patterns.Add(Path.Combine(common, "Microsoft\\Windows\\WER\\ReportArchive"));
                reports.Patterns.Add(Path.Combine(common, "Microsoft\\Windows\\WER\\Temp"));
            }
            if (!string.IsNullOrEmpty(local))
            {
                reports.Patterns.Add(Path.Combine(local, "Microsoft\\Windows\\WER\\ReportQueue"));
                reports.Patterns.Add(Path.Combine(local, "Microsoft\\Windows\\WER\\ReportArchive"));
                reports.Patterns.Add(Path.Combine(local, "CrashDumps"));
            }
            list.Add(reports);

            CleanCategory bin = new CleanCategory();
            bin.Id = "recycle-bin";
            bin.Title = "Корзина";
            bin.Description = "Файлы из корзины удаляются безвозвратно — по умолчанию выключено";
            bin.DefaultChecked = false;
            bin.Kind = CleanCategoryKind.RecycleBin;
            list.Add(bin);

            return list;
        }

        private static void AddBrowserPatterns(CleanCategory c, string root, string profileRoot)
        {
            if (string.IsNullOrEmpty(root)) return;
            string baseDir = Path.Combine(root, profileRoot);
            string[] sub = new string[] { "Cache", "Code Cache", "GPUCache", "Service Worker\\CacheStorage" };
            for (int i = 0; i < sub.Length; i++)
            {
                c.Patterns.Add(Path.Combine(Path.Combine(baseDir, "*"), sub[i]));
            }
            c.Patterns.Add(Path.Combine(baseDir, "ShaderCache"));
            c.Patterns.Add(Path.Combine(baseDir, "GrShaderCache"));
        }

        private static void AddSimpleCache(CleanCategory c, string root, string profileDir)
        {
            if (string.IsNullOrEmpty(root)) return;
            string baseDir = Path.Combine(root, profileDir);
            c.Patterns.Add(Path.Combine(baseDir, "Cache"));
            c.Patterns.Add(Path.Combine(baseDir, "Code Cache"));
            c.Patterns.Add(Path.Combine(baseDir, "GPUCache"));
        }

        private static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool WildcardMatch(string name, string pattern)
        {
            string rx = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return Regex.IsMatch(name, rx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>Разворачивает шаблон пути с * и ? в существующие папки.</summary>
        public static List<string> ResolvePattern(string pattern)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(pattern)) return result;
            string p = pattern.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (p.Length == 0) return result;

            string root = Path.GetPathRoot(p);
            if (string.IsNullOrEmpty(root)) return result;
            string rest = p.Substring(root.Length);
            string[] parts = rest.Split(new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

            List<string> current = new List<string>();
            current.Add(root);
            for (int pi = 0; pi < parts.Length; pi++)
            {
                string seg = parts[pi];
                List<string> next = new List<string>();
                bool wildcard = seg.IndexOf('*') >= 0 || seg.IndexOf('?') >= 0;
                for (int ci = 0; ci < current.Count; ci++)
                {
                    string dir = current[ci];
                    try
                    {
                        if (!Directory.Exists(dir)) continue;
                        if (wildcard)
                        {
                            string[] subs = Directory.GetDirectories(dir);
                            for (int si = 0; si < subs.Length; si++)
                            {
                                if (WildcardMatch(Path.GetFileName(subs[si]), seg)) next.Add(subs[si]);
                            }
                        }
                        else
                        {
                            string cand = Path.Combine(dir, seg);
                            if (Directory.Exists(cand)) next.Add(cand);
                        }
                    }
                    catch (Exception) { }
                }
                current = next;
                if (current.Count == 0) break;
            }

            for (int i = 0; i < current.Count; i++)
            {
                bool duplicate = false;
                for (int k = 0; k < result.Count; k++)
                {
                    if (SamePath(result[k], current[i])) { duplicate = true; break; }
                }
                if (!duplicate) result.Add(current[i]);
            }
            return result;
        }

        private static void ScanDirectory(string startDir, TimeSpan minAge, DateTime nowUtc, CleanScanResult r, List<string> errors)
        {
            Stack<string> stack = new Stack<string>();
            stack.Push(startDir);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] files = null;
                try { files = Directory.GetFiles(dir); }
                catch (Exception ex)
                {
                    if (errors != null) errors.Add(ex.Message);
                    continue;
                }
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(files[i]);
                        if (minAge > TimeSpan.Zero && (nowUtc - fi.LastWriteTimeUtc) < minAge) continue;
                        r.Bytes += fi.Length;
                        r.Files++;
                    }
                    catch (Exception) { }
                }
                string[] subs = null;
                try { subs = Directory.GetDirectories(dir); }
                catch (Exception) { continue; }
                for (int i = 0; i < subs.Length; i++)
                {
                    try
                    {
                        FileAttributes attr = File.GetAttributes(subs[i]);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue; // не заходим в симлинки и junction
                        stack.Push(subs[i]);
                    }
                    catch (Exception) { }
                }
            }
        }

        public static CleanScanResult ScanCategory(CleanCategory cat)
        {
            CleanScanResult r = new CleanScanResult();
            if (cat == null) return r;
            if (cat.Kind == CleanCategoryKind.RecycleBin)
            {
                long bytes; long items; string err;
                QueryRecycleBin(out bytes, out items, out err);
                r.Bytes = bytes;
                r.Files = (int)Math.Min(int.MaxValue, items);
                r.Error = err;
                return r;
            }
            DateTime now = DateTime.UtcNow;
            List<string> errors = new List<string>();
            for (int i = 0; i < cat.Patterns.Count; i++)
            {
                List<string> dirs = ResolvePattern(cat.Patterns[i]);
                for (int k = 0; k < dirs.Count; k++) ScanDirectory(dirs[k], cat.MinAge, now, r, errors);
            }
            if (errors.Count > 0) r.Error = errors[0];
            return r;
        }

        private static void CleanDirectory(string startDir, TimeSpan minAge, DateTime nowUtc, CleanResult res)
        {
            Stack<string> stack = new Stack<string>();
            stack.Push(startDir);
            List<string> dirsSeen = new List<string>();
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] files = null;
                try { files = Directory.GetFiles(dir); }
                catch (Exception ex)
                {
                    if (res.Error == null) res.Error = ex.Message;
                    res.Skipped++;
                    continue;
                }
                for (int i = 0; i < files.Length; i++)
                {
                    string file = files[i];
                    try
                    {
                        FileInfo fi = new FileInfo(file);
                        if (minAge > TimeSpan.Zero && (nowUtc - fi.LastWriteTimeUtc) < minAge) continue;
                        long len = fi.Length;
                        FileAttributes attr = fi.Attributes;
                        if ((attr & FileAttributes.ReadOnly) != 0)
                        {
                            fi.Attributes = attr & ~FileAttributes.ReadOnly;
                        }
                        File.Delete(file);
                        res.FreedBytes += len;
                        res.DeletedFiles++;
                    }
                    catch (Exception)
                    {
                        res.Skipped++;
                    }
                }
                string[] subs = null;
                try { subs = Directory.GetDirectories(dir); }
                catch (Exception) { continue; }
                for (int i = 0; i < subs.Length; i++)
                {
                    try
                    {
                        FileAttributes attr = File.GetAttributes(subs[i]);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        dirsSeen.Add(subs[i]);
                        stack.Push(subs[i]);
                    }
                    catch (Exception) { }
                }
            }
            // Удаляем опустевшие подпапки (сам корень раздела не трогаем).
            dirsSeen.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            for (int i = 0; i < dirsSeen.Count; i++)
            {
                try
                {
                    if (Directory.GetFileSystemEntries(dirsSeen[i]).Length == 0) Directory.Delete(dirsSeen[i]);
                }
                catch (Exception) { }
            }
        }

        public static CleanResult CleanCategory(CleanCategory cat)
        {
            CleanResult res = new CleanResult();
            if (cat == null) return res;
            if (cat.Kind == CleanCategoryKind.RecycleBin)
            {
                long bytes; long items; string err;
                QueryRecycleBin(out bytes, out items, out err);
                if (err != null)
                {
                    res.Error = err;
                    return res;
                }
                if (items > 0)
                {
                    int rc = SHEmptyRecycleBinW(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
                    if (rc != 0)
                    {
                        res.Error = "Не удалось очистить корзину (код 0x" + rc.ToString("X8") + ")";
                        return res;
                    }
                }
                res.FreedBytes = bytes;
                res.DeletedFiles = (int)Math.Min(int.MaxValue, items);
                return res;
            }
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < cat.Patterns.Count; i++)
            {
                List<string> dirs = ResolvePattern(cat.Patterns[i]);
                for (int k = 0; k < dirs.Count; k++) CleanDirectory(dirs[k], cat.MinAge, now, res);
            }
            return res;
        }

        private static void QueryRecycleBin(out long bytes, out long items, out string error)
        {
            bytes = 0;
            items = 0;
            error = null;
            try
            {
                SHQUERYRBINFO info = new SHQUERYRBINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(SHQUERYRBINFO));
                int hr = SHQueryRecycleBinW(null, ref info);
                if (hr != 0)
                {
                    error = "Не удалось получить размер корзины (код 0x" + hr.ToString("X8") + ")";
                    return;
                }
                bytes = info.i64Size;
                items = info.i64NumItems;
            }
            catch (Exception ex)
            {
                error = "Корзина недоступна: " + ex.Message;
            }
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes.ToString() + " Б";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.#") + " КБ";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.##") + " МБ";
            return (mb / 1024.0).ToString("0.##") + " ГБ";
        }
    }
}
