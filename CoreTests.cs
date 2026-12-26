using System;
using System.Collections.Generic;
using System.IO;
using Chistovik;

internal static class CoreTests
{
    private static int passed = 0;
    private static int failed = 0;
    private static string tempRoot;

    private static void Check(bool condition, string name)
    {
        if (condition) { passed++; Console.WriteLine("PASS  " + name); }
        else { failed++; Console.WriteLine("FAIL  " + name); }
    }

    private static void WriteFile(string path, int bytes, DateTime? lastWriteUtc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, new byte[bytes]);
        if (lastWriteUtc.HasValue) File.SetLastWriteTimeUtc(path, lastWriteUtc.Value);
    }

    private static byte[] MakeBytes(int count, byte value)
    {
        byte[] data = new byte[count];
        for (int i = 0; i < data.Length; i++) data[i] = value;
        return data;
    }

    private static void WriteBytes(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, data);
    }

    private static CleanCategory FindCategory(List<CleanCategory> cats, string id)
    {
        for (int i = 0; i < cats.Count; i++) if (cats[i].Id == id) return cats[i];
        return null;
    }

    private static bool HasCategory(List<CleanCategory> cats, string id)
    {
        return FindCategory(cats, id) != null;
    }

    private static string NewDir(string name)
    {
        string p = Path.Combine(tempRoot, name);
        Directory.CreateDirectory(p);
        return p;
    }

    private static int Main()
    {
        tempRoot = Path.Combine(Path.GetTempPath(), "ChistovikTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            RunAll();
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    foreach (string f in Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories))
                    {
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch (Exception) { }
                    }
                    Directory.Delete(tempRoot, true);
                }
            }
            catch (Exception) { }
        }
        Console.WriteLine();
        Console.WriteLine("ИТОГО: " + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    private static void RunAll()
    {
        // ---- Категории по умолчанию ----
        List<CleanCategory> cats = Core.BuildDefaultCategories();
        Check(cats.Count >= 5, "категорий по умолчанию не меньше 5 (" + cats.Count + ")");
        HashSet<string> ids = new HashSet<string>();
        bool allTitled = true;
        foreach (CleanCategory c in cats)
        {
            if (string.IsNullOrEmpty(c.Id) || string.IsNullOrEmpty(c.Title) || string.IsNullOrEmpty(c.Description)) allTitled = false;
            if (!ids.Add(c.Id)) allTitled = false;
        }
        Check(allTitled, "у всех категорий есть Id, название и описание, Id уникальны");
        CleanCategory bin = null;
        foreach (CleanCategory c in cats) if (c.Id == "recycle-bin") bin = c;
        Check(bin != null && bin.Kind == CleanCategoryKind.RecycleBin && !bin.DefaultChecked, "корзина: отдельный тип, по умолчанию выключена");
        CleanCategory tempCat = null;
        foreach (CleanCategory c in cats) if (c.Id == "user-temp") tempCat = c;
        Check(tempCat != null && tempCat.DefaultChecked && tempCat.MinAge == TimeSpan.FromHours(1), "временные файлы: включены, защита свежих файлов 1 час");
        CleanCategory browser = null;
        foreach (CleanCategory c in cats) if (c.Id == "browser-cache") browser = c;
        bool hasWildcard = false;
        if (browser != null) foreach (string p in browser.Patterns) if (p.IndexOf('*') >= 0) hasWildcard = true;
        Check(browser != null && hasWildcard, "кэш браузеров: есть шаблоны профилей со звёздочкой");

        // ---- ResolvePattern ----
        string rootA = NewDir("resolve");
        string userData = Path.Combine(rootA, "User Data");
        Directory.CreateDirectory(Path.Combine(userData, "Default", "Cache"));
        Directory.CreateDirectory(Path.Combine(userData, "Profile 1", "Cache"));
        Directory.CreateDirectory(Path.Combine(userData, "Default", "Code Cache"));
        Directory.CreateDirectory(Path.Combine(rootA, "Other", "Cache"));
        List<string> resolved = Core.ResolvePattern(Path.Combine(userData, "*", "Cache"));
        Check(resolved.Count == 2, "ResolvePattern: * находит два профиля Cache (получилось " + resolved.Count + ")");
        bool bothCache = true;
        foreach (string p in resolved)
        {
            if (!p.EndsWith("Cache", StringComparison.OrdinalIgnoreCase)) bothCache = false;
        }
        Check(bothCache, "ResolvePattern: возвращаются только папки Cache");
        List<string> codeCaches = Core.ResolvePattern(Path.Combine(userData, "*", "Code Cache"));
        Check(codeCaches.Count == 1 && codeCaches[0].IndexOf("Default") >= 0, "ResolvePattern: Code Cache находится в Default");
        Check(Core.ResolvePattern(Path.Combine(userData, "*", "NoSuchFolder")).Count == 0, "ResolvePattern: отсутствующая папка даёт пустой список");
        Check(Core.ResolvePattern(Path.Combine(rootA, "Other", "Cache")).Count == 1, "ResolvePattern: путь без шаблона возвращает существующую папку");
        List<string> q = Core.ResolvePattern(Path.Combine(userData, "???????", "Cache"));
        Check(q.Count == 1 && q[0].IndexOf("Default") >= 0, "ResolvePattern: ? в шаблоне тоже работает");

        // ---- Сканирование и очистка папки ----
        string scanDir = NewDir("scan");
        DateTime old = DateTime.UtcNow.AddHours(-3);
        DateTime recent = DateTime.UtcNow.AddMinutes(-5);
        WriteFile(Path.Combine(scanDir, "old1.tmp"), 1000, old);
        WriteFile(Path.Combine(scanDir, "sub", "old2.tmp"), 2000, old);
        WriteFile(Path.Combine(scanDir, "sub", "deep", "old3.log"), 3000, old);
        WriteFile(Path.Combine(scanDir, "recent.tmp"), 4000, recent);

        CleanCategory line = new CleanCategory();
        line.Id = "test-dir";
        line.Title = "Тест";
        line.Description = "Тест";
        line.Kind = CleanCategoryKind.Directory;
        line.Patterns.Add(scanDir);
        line.MinAge = TimeSpan.FromHours(1);

        CleanScanResult scan = Core.ScanCategory(line);
        Check(scan.Files == 3, "ScanCategory: учитываются только старые файлы (3, получилось " + scan.Files + ")");
        Check(scan.Bytes == 6000, "ScanCategory: сумма байт старых файлов 6000 (получилось " + scan.Bytes + ")");
        Check(scan.Error == null, "ScanCategory: без ошибок");

        CleanResult clean = Core.CleanCategory(line);
        Check(clean.DeletedFiles == 3, "CleanCategory: удалено 3 старых файла (получилось " + clean.DeletedFiles + ")");
        Check(clean.FreedBytes == 6000, "CleanCategory: освобождено 6000 байт (получилось " + clean.FreedBytes + ")");
        Check(!File.Exists(Path.Combine(scanDir, "old1.tmp")), "CleanCategory: old1.tmp удалён");
        Check(!File.Exists(Path.Combine(scanDir, "sub", "old2.tmp")), "CleanCategory: old2.tmp удалён");
        Check(!File.Exists(Path.Combine(scanDir, "sub", "deep", "old3.log")), "CleanCategory: old3.log удалён");
        Check(File.Exists(Path.Combine(scanDir, "recent.tmp")), "CleanCategory: свежий файл остался");
        Check(!Directory.Exists(Path.Combine(scanDir, "sub", "deep")), "CleanCategory: пустая подпапка deep удалена");
        Check(Directory.Exists(scanDir), "CleanCategory: корневая папка раздела не удаляется");
        Check(File.Exists(Path.Combine(scanDir, "recent.tmp")), "CleanCategory: корневая папка с свежим файлом на месте");

        // ---- Без MinAge удаляется всё, включая свежий файл ----
        string allDir = NewDir("all");
        WriteFile(Path.Combine(allDir, "fresh.tmp"), 512, DateTime.UtcNow);
        CleanCategory lineAll = new CleanCategory();
        lineAll.Id = "test-all";
        lineAll.Title = "Тест";
        lineAll.Description = "Тест";
        lineAll.Kind = CleanCategoryKind.Directory;
        lineAll.Patterns.Add(allDir);
        lineAll.MinAge = TimeSpan.Zero;
        CleanResult allClean = Core.CleanCategory(lineAll);
        Check(allClean.DeletedFiles == 1 && allClean.FreedBytes == 512, "CleanCategory: MinAge=0 удаляет свежие файлы");
        Check(!File.Exists(Path.Combine(allDir, "fresh.tmp")), "CleanCategory: файл fresh.tmp удалён");

        // ---- Занятый файл пропускается, остальные удаляются ----
        string lockDir = NewDir("locked");
        string lockedFile = Path.Combine(lockDir, "busy.tmp");
        string freeFile = Path.Combine(lockDir, "free.tmp");
        WriteFile(lockedFile, 700, DateTime.UtcNow.AddDays(-2));
        WriteFile(freeFile, 300, DateTime.UtcNow.AddDays(-2));
        FileStream hold = new FileStream(lockedFile, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            CleanCategory lineLock = new CleanCategory();
            lineLock.Id = "test-lock";
            lineLock.Title = "Тест";
            lineLock.Description = "Тест";
            lineLock.Kind = CleanCategoryKind.Directory;
            lineLock.Patterns.Add(lockDir);
            lineLock.MinAge = TimeSpan.Zero;
            CleanResult lr = Core.CleanCategory(lineLock);
            Check(lr.DeletedFiles == 1, "занятый файл: удалён только свободный (1, получилось " + lr.DeletedFiles + ")");
            Check(lr.Skipped >= 1, "занятый файл: посчитан как пропущенный");
            Check(File.Exists(lockedFile), "занятый файл: остался на месте, пока открыт");
            Check(!File.Exists(freeFile), "занятый файл: свободный файл удалён");
            Check(lr.FreedBytes == 300, "занятый файл: освободившиеся байты учтены (300)");
        }
        finally
        {
            hold.Close();
        }

        // ---- Файл только для чтения всё равно удаляется ----
        string roDir = NewDir("readonly");
        string roFile = Path.Combine(roDir, "ro.tmp");
        WriteFile(roFile, 123, DateTime.UtcNow.AddDays(-1));
        File.SetAttributes(roFile, FileAttributes.ReadOnly);
        CleanCategory lineRo = new CleanCategory();
        lineRo.Id = "test-ro";
        lineRo.Title = "Тест";
        lineRo.Description = "Тест";
        lineRo.Kind = CleanCategoryKind.Directory;
        lineRo.Patterns.Add(roDir);
        CleanResult roRes = Core.CleanCategory(lineRo);
        Check(roRes.DeletedFiles == 1 && !File.Exists(roFile), "файл только для чтения: атрибут снят, файл удалён");

        // ---- Шаблон с * объединяет несколько профилей в одном разделе ----
        string wildRoot = NewDir("wild");
        string profiles = Path.Combine(wildRoot, "User Data");
        WriteFile(Path.Combine(profiles, "Default", "Cache", "a.bin"), 1000, DateTime.UtcNow.AddDays(-1));
        WriteFile(Path.Combine(profiles, "Profile 1", "Cache", "b.bin"), 2000, DateTime.UtcNow.AddDays(-1));
        WriteFile(Path.Combine(profiles, "Default", "Cookies"), 5000, DateTime.UtcNow.AddDays(-1));
        CleanCategory lineWild = new CleanCategory();
        lineWild.Id = "test-wild";
        lineWild.Title = "Тест";
        lineWild.Description = "Тест";
        lineWild.Kind = CleanCategoryKind.Directory;
        lineWild.Patterns.Add(Path.Combine(profiles, "*", "Cache"));
        lineWild.MinAge = TimeSpan.Zero;
        CleanScanResult ws = Core.ScanCategory(lineWild);
        Check(ws.Files == 2 && ws.Bytes == 3000, "шаблон *: просканированы оба профиля (2 файла, 3000 байт)");
        CleanResult wc = Core.CleanCategory(lineWild);
        Check(wc.DeletedFiles == 2 && wc.FreedBytes == 3000, "шаблон *: удалены файлы из обоих профилей");
        Check(File.Exists(Path.Combine(profiles, "Default", "Cookies")), "шаблон *: файл Cookies вне Cache не тронут");

        // ---- FormatSize ----
        Check(Core.FormatSize(512) == "512 Б", "FormatSize: байты");
        Check(Core.FormatSize(204800) == "200 КБ", "FormatSize: килобайты");
        Check(Core.FormatSize(1572864) == (1.5).ToString("0.##") + " МБ", "FormatSize: мегабайты");

        // ---- Корзина: только чтение размера, без очистки ----
        CleanCategory recycle = null;
        foreach (CleanCategory c in cats) if (c.Kind == CleanCategoryKind.RecycleBin) recycle = c;
        if (recycle != null)
        {
            CleanScanResult rr = Core.ScanCategory(recycle);
            Check(rr.Error == null && rr.Bytes >= 0 && rr.Files >= 0, "корзина: размер и число файлов читаются без ошибки");
        }

        // ---- Новые категории 2.0 ----
        Check(HasCategory(cats, "gpu-cache"), "категория кэша шейдеров есть");
        Check(HasCategory(cats, "apps-cache"), "категория кэша мессенджеров есть");
        Check(HasCategory(cats, "dev-cache"), "категория кэша пакетных менеджеров есть");
        CleanCategory winUpd = FindCategory(cats, "windows-update-cache");
        Check(winUpd != null && !winUpd.DefaultChecked, "кэш Центра обновления Windows есть и по умолчанию выключен");

        // ---- Дубликаты ----
        string dupRoot = NewDir("dups");
        DateTime oldDup = DateTime.UtcNow.AddDays(-2);
        WriteFile(Path.Combine(dupRoot, "a.bin"), 4096, oldDup);
        WriteFile(Path.Combine(dupRoot, "sub", "b.bin"), 4096, oldDup);
        WriteFile(Path.Combine(dupRoot, "c.bin"), 4096, oldDup);
        WriteBytes(Path.Combine(dupRoot, "unique.bin"), MakeBytes(4096, 1));
        WriteFile(Path.Combine(dupRoot, "small1.txt"), 100, oldDup);
        WriteFile(Path.Combine(dupRoot, "small2.txt"), 100, oldDup);
        List<DuplicateGroup> dupGroups = Core.FindDuplicates(dupRoot, 1024, 1000);
        Check(dupGroups.Count == 1, "дубликаты: найдена одна группа файлов от 1 КБ (получилось " + dupGroups.Count + ")");
        Check(dupGroups.Count == 1 && dupGroups[0].Files.Count == 3, "дубликаты: в группе 3 одинаковых файла");
        Check(dupGroups.Count == 1 && dupGroups[0].Size == 4096, "дубликаты: размер группы 4096");
        Check(dupGroups.Count == 1 && dupGroups[0].WastedBytes == 8192, "дубликаты: лишний объём 8192");
        bool hasUnique = false;
        if (dupGroups.Count > 0)
        {
            for (int i = 0; i < dupGroups[0].Files.Count; i++)
            {
                if (dupGroups[0].Files[i].EndsWith("unique.bin", StringComparison.OrdinalIgnoreCase)) hasUnique = true;
            }
        }
        Check(dupGroups.Count == 1 && !hasUnique, "дубликаты: файл с другим содержимым не попал в группу");
        List<DuplicateGroup> dupGroupsSmall = Core.FindDuplicates(dupRoot, 1, 1000);
        Check(dupGroupsSmall.Count == 2, "дубликаты: с порогом 1 байт находятся и мелкие копии (получилось " + dupGroupsSmall.Count + ")");
        Check(Core.FindDuplicates(Path.Combine(dupRoot, "no-such"), 1, 100).Count == 0, "дубликаты: несуществующая папка — пусто");

        // ---- Большие файлы ----
        string largeRoot = NewDir("large");
        WriteBytes(Path.Combine(largeRoot, "big1.bin"), MakeBytes(5000, 2));
        WriteBytes(Path.Combine(largeRoot, "sub", "big2.bin"), MakeBytes(4000, 3));
        WriteBytes(Path.Combine(largeRoot, "mid.bin"), MakeBytes(3000, 4));
        WriteBytes(Path.Combine(largeRoot, "small.bin"), MakeBytes(1000, 5));
        List<LargeFile> top2 = Core.FindLargeFiles(largeRoot, 2);
        Check(top2.Count == 2, "большие файлы: лимит 2 соблюдается");
        Check(top2.Count == 2 && top2[0].Size == 5000 && top2[1].Size == 4000, "большие файлы: порядок по убыванию верный");
        Check(top2.Count == 2 && Path.GetFileName(top2[0].Path) == "big1.bin", "большие файлы: самый большой файл — big1.bin");
        Check(Core.FindLargeFiles(largeRoot, 10).Count == 4, "большие файлы: всего найдено 4");
        Check(Core.FindLargeFiles(Path.Combine(largeRoot, "no-such"), 10).Count == 0, "большие файлы: несуществующая папка — пусто");

        // ---- Безвозвратное уничтожение ----
        string shredDir = NewDir("shred");
        string shredFile = Path.Combine(shredDir, "secret.txt");
        WriteBytes(shredFile, MakeBytes(5000, 9));
        Check(Core.ShredFile(shredFile, 1), "ShredFile: возвращает true");
        Check(!File.Exists(shredFile), "ShredFile: файл удалён после перезаписи");
        Check(!Core.ShredFile(shredFile, 1), "ShredFile: отсутствующий файл — false");

        // ---- История очисток ----
        string histPath = Path.Combine(tempRoot, "hist", "history.tsv");
        Core.AppendHistory(histPath, 1000, 3);
        Core.AppendHistory(histPath, 500, 2);
        List<CleanHistoryEntry> hist = Core.ReadHistory(histPath);
        Check(hist.Count == 2, "история: две записи прочитаны (получилось " + hist.Count + ")");
        Check(hist.Count == 2 && hist[0].FreedBytes == 1000 && hist[0].DeletedFiles == 3, "история: первая запись верная");
        Check(hist.Count == 2 && hist[1].FreedBytes == 500 && hist[1].DeletedFiles == 2, "история: вторая запись верная");
        Check(Core.TotalFreed(histPath) == 1500, "история: суммарно освобождено 1500");
        Check(Core.ReadHistory(Path.Combine(tempRoot, "no-history.tsv")).Count == 0, "история: отсутствующий файл — пустой список");
        Core.AppendHistory(histPath, 0, 0);
        Check(Core.ReadHistory(histPath).Count == 3, "история: нулевая запись тоже добавляется");
    }
}
