using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

public sealed class Transfer
{
    public string Id { get; set; }
    public string UrlSecret { get; set; }
    public string FilePath { get; set; }
    public string InstallPath { get; set; }
    public string State { get; set; }
    public string Error { get; set; }
    public string ETag { get; set; }
    public string Modified { get; set; }
    public string StagePath { get; set; }
    public long Bytes { get; set; }
    public long Total { get; set; }
    public long Speed { get; set; }
    public long Extracted { get; set; }
    public long ExtractTotal { get; set; }
    public long Updated { get; set; }
    public long Created { get; set; }
    public bool DownloadComplete { get; set; }
    public bool Extract { get; set; }
}

public static class Store
{
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KiwiStudio");
    public static readonly string Tasks = Path.Combine(Root, "tasks");
    public static void Init() { Directory.CreateDirectory(Tasks); }
    public static string TaskPath(string id) {
        Guid parsed;
        if (!Guid.TryParseExact(id, "N", out parsed)) throw new ArgumentException("Invalid task ID.");
        return Path.Combine(Tasks, id + ".json");
    }
    public static string Secret(string url) {
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(url), null, DataProtectionScope.CurrentUser));
    }
    public static string Url(string secret) {
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), null, DataProtectionScope.CurrentUser));
    }
    public static Transfer Read(string id) {
        try {
            using (var f = new FileStream(TaskPath(id), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(f, Encoding.UTF8))
                return new JavaScriptSerializer().Deserialize<Transfer>(r.ReadToEnd());
        } catch { return null; }
    }
    public static void Write(Transfer t) {
        t.Updated = DateTime.UtcNow.Ticks;
        if (t.Created == 0) t.Created = t.Updated;
        string path = TaskPath(t.Id), temp = path + "." + Process.GetCurrentProcess().Id + ".tmp";
        File.WriteAllText(temp, new JavaScriptSerializer().Serialize(t), new UTF8Encoding(false));
        for (int i = 0; ; i++) {
            try {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return;
            } catch (IOException) { if (i >= 8) throw; Thread.Sleep(80); }
        }
    }
    public static bool Running(string id) {
        try {
            using (var f = new FileStream(TaskPath(id) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) {}
            return false;
        } catch (IOException) { return true; }
    }
    public static string Part(Transfer t) { return t.FilePath + ".kiwi-" + t.Id + ".part"; }
    public static string RequestedState(string id) {
        try {
            return File.ReadAllText(TaskPath(id) + ".stop").Trim() == "stop" ? "stopped" : "paused";
        } catch { return "paused"; }
    }
    public static void Start(string id) {
        string stop = TaskPath(id) + ".stop";
        if (File.Exists(stop)) File.Delete(stop);
        var p = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--worker " + id);
        p.UseShellExecute = false; p.CreateNoWindow = true;
        Process.Start(p).Dispose();
    }
}

public static class Worker
{
    public static void Run(string id) {
        FileStream gate = null;
        Transfer t = null;
        try {
            for (int attempt = 0; gate == null; attempt++) {
                try { gate = new FileStream(Store.TaskPath(id) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { if (attempt >= 15) return; Thread.Sleep(100); }
            }
            t = Store.Read(id);
            if (t == null || t.State == "done") return;
            t.Error = ""; t.Speed = 0;
            if (!t.DownloadComplete) Download(t);
            if (!t.DownloadComplete) return;
            if (t.Extract) Extract(t);
            t.State = "done"; t.Speed = 0; Store.Write(t);
        } catch (Exception e) {
            if (t != null) {
                bool paused = !t.DownloadComplete && File.Exists(Store.TaskPath(t.Id) + ".stop");
                t.State = paused ? Store.RequestedState(t.Id) : "error"; t.Speed = 0;
                t.Error = paused ? "" : e.Message + (String.IsNullOrEmpty(t.StagePath) ? "" : "\nВременная папка: " + t.StagePath);
                try { Store.Write(t); } catch {}
            }
        } finally { if (gate != null) gate.Dispose(); }
    }
    private static void CheckSpace(string path, long needed) {
        if (needed <= 0) return;
        long available;
        try { available = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }
        catch (ArgumentException) { return; }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        if (available < needed) throw new IOException("Недостаточно свободного места на диске.");
    }
    private static void Download(Transfer t) {
        string part = Store.Part(t);
        if (t.Bytes > 0 && !File.Exists(part))
            throw new IOException("Частичный файл не найден. Новая загрузка не начата.");
        long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (t.Bytes > 0 && offset == 0)
            throw new IOException("Частичный файл пуст. Новая загрузка не начата.");
        t.State = "starting"; t.Bytes = offset; Store.Write(t);
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var handler = new HttpClientHandler())
        using (var client = new HttpClient(handler))
        using (var cancel = new CancellationTokenSource())
        using (var monitor = new Timer(delegate(object unused) {
            try { if (File.Exists(Store.TaskPath(t.Id) + ".stop")) cancel.Cancel(); } catch (ObjectDisposedException) {}
        }, null, 250, 250))
        using (var request = new HttpRequestMessage(HttpMethod.Get, Store.Url(t.UrlSecret))) {
            client.Timeout = TimeSpan.FromSeconds(60);
            if (offset > 0) {
                request.Headers.Range = new RangeHeaderValue(offset, null);
                if (!String.IsNullOrEmpty(t.ETag) && !t.ETag.StartsWith("W/"))
                    request.Headers.IfRange = RangeConditionHeaderValue.Parse(t.ETag);
                else if (!String.IsNullOrEmpty(t.Modified))
                    request.Headers.IfRange = RangeConditionHeaderValue.Parse(t.Modified);
            }
            using (var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel.Token).GetAwaiter().GetResult()) {
                if ((int)response.StatusCode == 416 && offset > 0 && response.Content.Headers.ContentRange != null &&
                    response.Content.Headers.ContentRange.Length == offset && t.Total == offset) {
                    FinishFile(t, part); return;
                }
                response.EnsureSuccessStatusCode();
                if ((int)response.StatusCode == 206) {
                    var range = response.Content.Headers.ContentRange;
                    if (range == null || range.From != offset) throw new IOException("Сервер вернул неверный диапазон.");
                    if (offset > 0 && t.Total > 0 && range.Length.HasValue && range.Length.Value != t.Total)
                        throw new IOException("Размер файла на сервере изменился. Частичный файл сохранён.");
                    if (offset > 0 && !String.IsNullOrEmpty(t.ETag) && response.Headers.ETag != null &&
                        t.ETag != response.Headers.ETag.ToString()) throw new IOException("Файл на сервере изменился.");
                    t.Total = range.Length ?? -1;
                } else {
                    if (offset > 0)
                        throw new IOException("Сервер не поддержал продолжение или файл изменился. Частичный файл сохранён. Укажите новую ссылку на тот же файл.");
                    offset = 0;
                    t.Total = response.Content.Headers.ContentLength ?? -1;
                }
                t.ETag = response.Headers.ETag == null ? "" : response.Headers.ETag.ToString();
                t.Modified = response.Content.Headers.LastModified.HasValue ?
                    response.Content.Headers.LastModified.Value.ToString("R") : "";
                long existing = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (t.Total > existing) CheckSpace(part, t.Total - existing);
                using (var input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (cancel.Token.Register(delegate { try { input.Dispose(); } catch {} }))
                using (var output = new FileStream(part, offset > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read)) {
                    if (input.CanTimeout) input.ReadTimeout = 30000;
                    t.State = "downloading"; t.Bytes = offset; Store.Write(t);
                    var watch = Stopwatch.StartNew();
                    long lastTime = 0, lastBytes = offset;
                    byte[] buffer = new byte[131072];
                    while (true) {
                        if (File.Exists(Store.TaskPath(t.Id) + ".stop")) {
                            t.State = Store.RequestedState(t.Id); t.Speed = 0; Store.Write(t); return;
                        }
                        int count = input.Read(buffer, 0, buffer.Length);
                        if (count == 0) break;
                        output.Write(buffer, 0, count); t.Bytes += count;
                        long now = watch.ElapsedMilliseconds;
                        if (now - lastTime >= 1000) {
                            t.Speed = (long)((t.Bytes - lastBytes) * 1000.0 / (now - lastTime));
                            Store.Write(t); lastTime = now; lastBytes = t.Bytes;
                        }
                    }
                }
                if (t.Total >= 0 && t.Bytes != t.Total) throw new IOException("Соединение закрыто до получения всего файла.");
                FinishFile(t, part);
            }
        }
    }
    private static void FinishFile(Transfer t, string part) {
        if (File.Exists(t.FilePath)) throw new IOException("Файл назначения уже существует.");
        File.Move(part, t.FilePath);
        t.Bytes = new FileInfo(t.FilePath).Length; t.DownloadComplete = true; t.Speed = 0;
        Store.Write(t);
    }
    private static void Extract(Transfer t) {
        if (!t.DownloadComplete) return;
        string target = Path.GetFullPath(t.InstallPath);
        if (File.Exists(target) || (Directory.Exists(target) &&
            ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0 || Directory.GetFileSystemEntries(target).Length != 0)))
            throw new IOException("Папка установки должна быть пустой и не должна быть ссылкой.");
        string stage = target + ".kiwi-" + Guid.NewGuid().ToString("N") + ".tmp";
        using (var archive = ZipFile.OpenRead(t.FilePath)) {
            long total = 0;
            foreach (var entry in archive.Entries) {
                checked { total += entry.Length; }
                int kind = (entry.ExternalAttributes >> 16) & 0xF000;
                if (kind == 0xA000 || (entry.ExternalAttributes & 0x400) != 0)
                    throw new IOException("Архив содержит ссылку или точку повторной обработки.");
                SafeEntry(stage, entry.FullName);
            }
            CheckSpace(stage, total);
            t.State = "extracting"; t.ExtractTotal = total; t.Extracted = 0; t.StagePath = stage;
            Directory.CreateDirectory(stage); Store.Write(t);
            var watch = Stopwatch.StartNew(); long last = 0, lastBytes = 0;
            byte[] buffer = new byte[131072];
            foreach (var entry in archive.Entries) {
                string dest = SafeEntry(stage, entry.FullName);
                if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using (var input = entry.Open())
                using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0) {
                        output.Write(buffer, 0, count); t.Extracted += count;
                        long now = watch.ElapsedMilliseconds;
                        if (now - last >= 1000) {
                            t.Speed = (long)((t.Extracted - lastBytes) * 1000.0 / (now - last));
                            Store.Write(t); last = now; lastBytes = t.Extracted;
                        }
                    }
                }
            }
        }
        if (Directory.Exists(target)) {
            if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Папка установки является ссылкой.");
            Directory.Delete(target, false);
        }
        Directory.Move(stage, target);
        t.StagePath = ""; Store.Write(t);
    }
    private static string SafeEntry(string root, string name) {
        string normalized = name.Replace('\\', '/');
        if (String.IsNullOrWhiteSpace(normalized) || normalized.StartsWith("/") || normalized.Contains(":"))
            throw new IOException("Недопустимый путь в ZIP.");
        foreach (string segment in normalized.Split('/')) {
            if (segment.Length == 0) continue;
            if (segment == "." || segment == ".." || segment.EndsWith(".") || segment.EndsWith(" ") ||
                Regex.IsMatch(segment, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase))
                throw new IOException("Недопустимое имя в ZIP: " + segment);
        }
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("Путь ZIP выходит за папку установки.");
        return full;
    }
}
