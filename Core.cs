using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Chistovik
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

    /// <summary>Группа одинаковых файлов (совпадают размер и SHA-256).</summary>
    public sealed class DuplicateGroup
    {
        public long Size;
        public string Hash;
        public List<string> Files = new List<string>();
        public long WastedBytes { get { return Size * (Files.Count - 1); } }
    }

    /// <summary>Большой файл для вкладки «Большие файлы».</summary>
    public sealed class LargeFile
    {
        public string Path;
        public long Size;
        public DateTime ModifiedUtc;
    }

    /// <summary>Одна запись истории очисток.</summary>
    public sealed class CleanHistoryEntry
    {
        public DateTime WhenUtc;
        public long FreedBytes;
        public int DeletedFiles;
    }

    /// <summary>
    /// Ядро «Чистовика»: категории мусора, подсчёт размера, безопасное удаление
    /// (без перехода по симлинкам и junction-точкам), корзина Windows, поиск дубликатов
    /// и больших файлов, безопасное уничтожение файлов и история очисток.
    /// </summary>
    public static class Core
    {
        public const string Version = "2.0.0";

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

            CleanCategory gpu = new CleanCategory();
            gpu.Id = "gpu-cache";
            gpu.Title = "Кэш шейдеров и графики";
            gpu.Description = "D3DSCache, кэш NVIDIA и AMD: пересоздаётся автоматически, игры не ломаются";
            gpu.DefaultChecked = true;
            gpu.Kind = CleanCategoryKind.Directory;
            if (!string.IsNullOrEmpty(local))
            {
                gpu.Patterns.Add(Path.Combine(local, "D3DSCache"));
                gpu.Patterns.Add(Path.Combine(local, "NVIDIA\\DXCache"));
                gpu.Patterns.Add(Path.Combine(local, "NVIDIA\\GLCache"));
                gpu.Patterns.Add(Path.Combine(local, "AMD\\DxCache"));
                gpu.Patterns.Add(Path.Combine(local, "AMD\\GLCache"));
            }
            list.Add(gpu);

            CleanCategory apps = new CleanCategory();
            apps.Id = "apps-cache";
            apps.Title = "Кэш мессенджеров и медиа";
            apps.Description = "Discord, Slack, Microsoft Teams: только Cache, Code Cache и GPUCache — без переписки и настроек";
            apps.DefaultChecked = true;
            apps.Kind = CleanCategoryKind.Directory;
            if (!string.IsNullOrEmpty(roaming))
            {
                AddSimpleCache(apps, roaming, "Discord");
                AddSimpleCache(apps, roaming, "Slack");
                AddSimpleCache(apps, roaming, "Microsoft\\Teams");
            }
            if (!string.IsNullOrEmpty(local))
            {
                AddSimpleCache(apps, local, "Microsoft\\Teams");
            }
            list.Add(apps);

            CleanCategory dev = new CleanCategory();
            dev.Id = "dev-cache";
            dev.Title = "Кэш пакетных менеджеров";
            dev.Description = "pip, npm, Yarn и NuGet: скачанные пакеты, которые можно загрузить заново";
            dev.DefaultChecked = true;
            dev.Kind = CleanCategoryKind.Directory;
            if (!string.IsNullOrEmpty(local))
            {
                dev.Patterns.Add(Path.Combine(local, "pip\\Cache"));
                dev.Patterns.Add(Path.Combine(local, "npm-cache"));
                dev.Patterns.Add(Path.Combine(local, "Yarn\\Cache"));
                dev.Patterns.Add(Path.Combine(local, "NuGet\\v3-cache"));
            }
            if (!string.IsNullOrEmpty(roaming)) dev.Patterns.Add(Path.Combine(roaming, "npm-cache"));
            list.Add(dev);

            CleanCategory winUpdate = new CleanCategory();
            winUpdate.Id = "windows-update-cache";
            winUpdate.Title = "Кэш Центра обновления Windows";
            winUpdate.Description = "Windows\\SoftwareDistribution\\Download: скачанные обновления; обычно нужны права администратора";
            winUpdate.DefaultChecked = false;
            winUpdate.Kind = CleanCategoryKind.Directory;
            if (!string.IsNullOrEmpty(windir)) winUpdate.Patterns.Add(Path.Combine(windir, "SoftwareDistribution\\Download"));
            list.Add(winUpdate);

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

        /// <summary>
        /// Ищет дубликаты файлов в папке: сначала группирует по размеру, затем сравнивает SHA-256.
        /// Симлинки и junction-точки не обходятся; файлы меньше minBytes пропускаются.
        /// </summary>
        public static List<DuplicateGroup> FindDuplicates(string root, long minBytes, int maxFiles)
        {
            List<DuplicateGroup> result = new List<DuplicateGroup>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return result;
            if (maxFiles <= 0) maxFiles = 10000;

            Dictionary<long, List<string>> bySize = new Dictionary<long, List<string>>();
            Stack<string> stack = new Stack<string>();
            stack.Push(root);
            int filesSeen = 0;
            while (stack.Count > 0 && filesSeen < maxFiles)
            {
                string dir = stack.Pop();
                string[] files = null;
                try { files = Directory.GetFiles(dir); }
                catch (Exception) { continue; }
                for (int i = 0; i < files.Length && filesSeen < maxFiles; i++)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(files[i]);
                        if (fi.Length < minBytes) continue;
                        filesSeen++;
                        List<string> bucket;
                        if (!bySize.TryGetValue(fi.Length, out bucket))
                        {
                            bucket = new List<string>();
                            bySize[fi.Length] = bucket;
                        }
                        bucket.Add(fi.FullName);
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
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(subs[i]);
                    }
                    catch (Exception) { }
                }
            }

            foreach (KeyValuePair<long, List<string>> pair in bySize)
            {
                if (pair.Value.Count < 2) continue;
                Dictionary<string, List<string>> byHash = new Dictionary<string, List<string>>();
                for (int i = 0; i < pair.Value.Count; i++)
                {
                    string hash = Sha256File(pair.Value[i]);
                    if (hash == null) continue;
                    List<string> hb;
                    if (!byHash.TryGetValue(hash, out hb))
                    {
                        hb = new List<string>();
                        byHash[hash] = hb;
                    }
                    hb.Add(pair.Value[i]);
                }
                foreach (KeyValuePair<string, List<string>> hp in byHash)
                {
                    if (hp.Value.Count < 2) continue;
                    DuplicateGroup g = new DuplicateGroup();
                    g.Size = pair.Key;
                    g.Hash = hp.Key;
                    g.Files = hp.Value;
                    g.Files.Sort(StringComparer.OrdinalIgnoreCase);
                    result.Add(g);
                }
            }
            result.Sort(delegate(DuplicateGroup a, DuplicateGroup b) { return b.WastedBytes.CompareTo(a.WastedBytes); });
            return result;
        }

        private static string Sha256File(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(h.Length * 2);
                    for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Возвращает самые большие файлы в папке (рекурсивно, без симлинков), по убыванию размера.</summary>
        public static List<LargeFile> FindLargeFiles(string root, int maxCount)
        {
            List<LargeFile> all = new List<LargeFile>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root) || maxCount <= 0) return all;
            Stack<string> stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] files = null;
                try { files = Directory.GetFiles(dir); }
                catch (Exception) { continue; }
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(files[i]);
                        LargeFile lf = new LargeFile();
                        lf.Path = fi.FullName;
                        lf.Size = fi.Length;
                        lf.ModifiedUtc = fi.LastWriteTimeUtc;
                        all.Add(lf);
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
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(subs[i]);
                    }
                    catch (Exception) { }
                }
            }
            all.Sort(delegate(LargeFile a, LargeFile b)
            {
                int c = b.Size.CompareTo(a.Size);
                if (c != 0) return c;
                return string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
            });
            if (all.Count > maxCount) all = all.GetRange(0, maxCount);
            return all;
        }

        /// <summary>
        /// Перезаписывает файл случайными байтами (passes проходов) и удаляет его.
        /// На SSD гарантировать физическое стирание невозможно — защита от обычного восстановления.
        /// </summary>
        public static bool ShredFile(string path, int passes)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            if (passes < 1) passes = 1;
            try
            {
                FileInfo fi = new FileInfo(path);
                long length = fi.Length;
                FileAttributes attrs = fi.Attributes;
                if ((attrs & FileAttributes.ReadOnly) != 0) fi.Attributes = attrs & ~FileAttributes.ReadOnly;
                byte[] buffer = new byte[64 * 1024];
                using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                {
                    for (int p = 0; p < passes; p++)
                    {
                        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
                        {
                            long left = length;
                            while (left > 0)
                            {
                                int chunk = (int)Math.Min(buffer.Length, left);
                                rng.GetBytes(buffer);
                                fs.Write(buffer, 0, chunk);
                                left -= chunk;
                            }
                            fs.Flush(true);
                        }
                    }
                }
                File.Delete(path);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Путь к файлу истории очисток: %APPDATA%\Depechehu\Chistovik\history.tsv.</summary>
        public static string DefaultHistoryPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(Path.Combine(appData, "Depechehu"), "Chistovik"), "history.tsv");
        }

        public static void AppendHistory(string path, long freedBytes, int deletedFiles)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string line = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\t" + freedBytes.ToString(CultureInfo.InvariantCulture) + "\t" + deletedFiles.ToString(CultureInfo.InvariantCulture) + "\n";
                File.AppendAllText(path, line, Encoding.UTF8);
            }
            catch (Exception) { }
        }

        public static List<CleanHistoryEntry> ReadHistory(string path)
        {
            List<CleanHistoryEntry> list = new List<CleanHistoryEntry>();
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return list;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split('\t');
                    if (parts.Length < 3) continue;
                    DateTime when;
                    long freed;
                    int deleted;
                    if (!DateTime.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when)) continue;
                    if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out freed)) continue;
                    if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out deleted)) continue;
                    CleanHistoryEntry e = new CleanHistoryEntry();
                    e.WhenUtc = when;
                    e.FreedBytes = freed;
                    e.DeletedFiles = deleted;
                    list.Add(e);
                }
            }
            catch (Exception) { }
            return list;
        }

        public static long TotalFreed(string path)
        {
            long total = 0;
            List<CleanHistoryEntry> list = ReadHistory(path);
            for (int i = 0; i < list.Count; i++) total += list[i].FreedBytes;
            return total;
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
