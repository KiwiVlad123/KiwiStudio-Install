using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml;
using Forms = System.Windows.Forms;
using Dialogs = Microsoft.Win32;

public sealed class Observation
{
    public string Path, Source, DisplayName;
    public long Bytes, Total, Speed;
}

public static class Program
{
    [STAThread]
    public static void Main(string[] args) {
        Store.Init();
        if (args.Length == 2 && args[0] == "--worker") {
            Worker.Run(args[1]); return;
        }
        bool first;
        using (var single = new Mutex(true, @"Local\KiwiStudio.UI", out first)) {
            if (!first) { MessageBox.Show("KiwiStudio уже открыт.", "KiwiStudio"); return; }
            try {
                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.Run(new MainWindow());
            } catch (Exception e) {
                MessageBox.Show(e.Message, "KiwiStudio", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
    public static Stream Resource(string name) {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream("KiwiStudio." + name);
    }
    public static Window Load(string name) {
        using (var stream = Resource(name))
        using (var reader = XmlReader.Create(stream)) return (Window)XamlReader.Load(reader);
    }
    public static BitmapImage Logo() {
        return ImageResource("logo.png");
    }
    public static BitmapImage ImageResource(string name) {
        var image = new BitmapImage();
        using (var stream = Resource(name)) {
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream; image.EndInit(); image.Freeze();
        }
        return image;
    }
}

public sealed class MainWindow
{
    private Window window;
    private readonly ObservableCollection<DownloadRow> rows = new ObservableCollection<DownloadRow>();
    private readonly Dictionary<string, Transfer> tasks = new Dictionary<string, Transfer>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> previous = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    private volatile List<Observation> observed = new List<Observation>();
    private DateTime sampleTime = DateTime.MinValue;
    private int scanning, ticks;
    private string page = "own";
    private TextBox url, search;
    private CheckBox unzip;
    private ItemsControl cards;
    private DispatcherTimer timer;
    private bool ready;

    private T Find<T>(string name) where T : class { return window.FindName(name) as T; }
    public MainWindow() {
        window = Program.Load("window.xaml");
        window.Icon = Program.Logo();
        Find<Image>("brandLogo").Source = window.Icon;
        Find<Image>("chromeLogo").Source = window.Icon;
        Find<Image>("heroArt").Source = Program.ImageResource("hero.png");
        var heroPanel = Find<Border>("newPanel");
        heroPanel.SizeChanged += delegate(object sender, SizeChangedEventArgs e) {
            if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
                heroPanel.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 18, 18);
        };
        Find<Button>("chromeMin").Click += delegate { SystemCommands.MinimizeWindow(window); };
        Find<Button>("chromeMax").Click += delegate {
            if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
            else SystemCommands.MaximizeWindow(window);
        };
        Find<Button>("chromeClose").Click += delegate { SystemCommands.CloseWindow(window); };
        window.StateChanged += delegate {
            bool maximized = window.WindowState == WindowState.Maximized;
            Find<TextBlock>("chromeMaxGlyph").Text = maximized ? "\uE923" : "\uE922";
            Find<Button>("chromeMax").ToolTip = maximized ? "Восстановить" : "Развернуть";
            System.Windows.Automation.AutomationProperties.SetName(Find<Button>("chromeMax"), maximized ? "Восстановить" : "Развернуть");
            Find<Border>("outerFrame").BorderThickness = new Thickness(maximized ? 0 : 1);
        };
        window.SourceInitialized += delegate {
            WindowAppearance.DarkTitle(new WindowInteropHelper(window).Handle);
        };
        url = Find<TextBox>("urlBox"); search = Find<TextBox>("searchBox");
        unzip = Find<CheckBox>("extractZip"); cards = Find<ItemsControl>("cards");
        cards.ItemsSource = rows;
        foreach (string name in new [] {"navOwn","navOther","navHistory"}) {
            Find<Button>(name).Click += delegate(object sender, RoutedEventArgs e) {
                SetPage((string)((Button)sender).Tag);
            };
        }
        Find<Button>("pasteButton").Click += delegate {
            try { if (Clipboard.ContainsText()) url.Text = Clipboard.GetText().Trim(); }
            catch { Message("Буфер обмена недоступен."); }
        };
        Find<Button>("addButton").Click += delegate { Add(); };
        url.KeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
            if (e.Key == System.Windows.Input.Key.Return) { e.Handled = true; Add(); }
        };
        window.PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0) return;
            if (e.Key == System.Windows.Input.Key.L) {
                e.Handled = true; SetPage("own"); url.Focus(); url.SelectAll();
            } else if (e.Key == System.Windows.Input.Key.F) {
                e.Handled = true; search.Focus(); search.SelectAll();
            }
        };
        search.TextChanged += delegate { if (ready) Refresh(); };
        Find<Button>("pauseAll").Click += delegate {
            foreach (var t in tasks.Values) if (Store.Running(t.Id) && (t.State == "downloading" || t.State == "starting"))
                Pause(t.Id);
            Refresh();
        };
        DownloadRow.ExecuteAction = HandleRowAction;
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += delegate {
            if (++ticks % 5 == 1) ScanAsync();
            Refresh();
        };
        window.ContentRendered += delegate {
            ready = true; SetPage("own"); timer.Start(); ScanAsync();
        };
        window.Closed += delegate { timer.Stop(); };
    }
    public static implicit operator Window(MainWindow w) { return w.window; }
    private void Message(string text) {
        MessageBox.Show(window, text, "KiwiStudio", MessageBoxButton.OK, MessageBoxImage.Information);
    }
    private void Safe(Action action) {
        try { action(); } catch (Exception e) { Message(e.Message); }
    }
    private void SetPage(string value) {
        page = value;
        Find<TextBlock>("pageTitle").Text = value == "own" ? "Мои загрузки" : value == "other" ? "На компьютере" : "История";
        Find<TextBlock>("pageDescription").Text = value == "own" ? "Управление загрузками и установкой файлов." :
            value == "other" ? "Обнаруженные загрузки других приложений." : "Завершённые задачи KiwiStudio.";
        Find<TextBlock>("sectionTitle").Text = value == "own" ? "Очередь" : value == "other" ? "Наблюдаемые файлы" : "Завершённые";
        Find<Border>("newPanel").Visibility = value == "own" ? Visibility.Visible : Visibility.Collapsed;
        foreach (string name in new [] {"navOwn","navOther","navHistory"}) {
            Button b = Find<Button>(name);
            bool active = (string)b.Tag == value;
            b.Background = Brush(active ? "#49316B" : "Transparent");
            b.BorderBrush = Brush(active ? "#B68AFF" : "Transparent");
            b.Foreground = Brush(active ? "#D2B7FF" : "#B0A8C3");
        }
        search.Clear(); rows.Clear(); Refresh();
    }
    private static Brush Brush(string color) {
        return (Brush)new BrushConverter().ConvertFromString(color);
    }
    private static bool ValidUrl(string text, out Uri uri) {
        return Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out uri) &&
            (uri.Scheme == "http" || uri.Scheme == "https") && !String.IsNullOrEmpty(uri.Host);
    }
    private void Add() {
        Safe(delegate {
            Uri uri;
            if (!ValidUrl(url.Text, out uri)) { Message("Введите прямую ссылку HTTP или HTTPS."); return; }
            string name = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (String.IsNullOrWhiteSpace(name)) name = "download.bin";
            var save = new Dialogs.SaveFileDialog { Title = "Выберите путь сохранения файла", FileName = name,
                Filter = "Все файлы (*.*)|*.*", AddExtension = false, OverwritePrompt = false };
            if (save.ShowDialog(window) != true) return;
            string path = Path.GetFullPath(save.FileName);
            if (File.Exists(path) || Directory.Exists(path)) { Message("Путь уже занят. Выберите новое имя."); return; }
            foreach (string file in Directory.GetFiles(Store.Tasks, "*.json")) {
                var old = Store.Read(Path.GetFileNameWithoutExtension(file));
                if (old != null && String.Equals(old.FilePath, path, StringComparison.OrdinalIgnoreCase)) {
                    Message("Для этого пути уже есть задача."); return;
                }
            }
            string install = "";
            if (unzip.IsChecked == true) {
                if (!String.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase)) {
                    Message("Для распаковки выберите файл с расширением .zip."); return;
                }
                install = ChooseInstallFolder(Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path)));
                if (install == null) return;
                if (File.Exists(install) || (Directory.Exists(install) &&
                    ((File.GetAttributes(install) & FileAttributes.ReparsePoint) != 0 || Directory.GetFileSystemEntries(install).Length != 0))) {
                    Message("Выберите новую или пустую папку установки."); return;
                }
                string prefix = install.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                    Message("Архив нужно сохранить вне папки установки."); return;
                }
                if (MessageBox.Show(window, "Архив будет сохранён здесь:\n" + path + "\n\nПапка установки:\n" + install,
                    "Подтвердить установку", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
            }
            var t = new Transfer { Id = Guid.NewGuid().ToString("N"), UrlSecret = Store.Secret(uri.AbsoluteUri),
                FilePath = path, InstallPath = install, Extract = unzip.IsChecked == true, State = "starting", Total = -1 };
            Store.Write(t); Store.Start(t.Id); url.Clear(); Refresh();
        });
    }
    private string ChooseInstallFolder(string initial) {
        var dialog = new Window { Title = "Папка установки", Width = 570, Height = 210, ResizeMode = ResizeMode.NoResize,
            Owner = window, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush("#1B182A"),
            Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI") };
        var panel = new StackPanel { Margin = new Thickness(20) }; dialog.Content = panel;
        panel.Children.Add(new TextBlock { Text = "Куда установить содержимое ZIP?", FontSize = 18, Margin = new Thickness(0,0,0,8) });
        var field = new TextBox { Text = initial, Padding = new Thickness(8), FontSize = 14 };
        field.Style = (Style)window.FindResource("Field");
        panel.Children.Add(field);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,14,0,0) };
        panel.Children.Add(actions);
        var browse = new Button { Content = "Обзор", Padding = new Thickness(12,6,12,6), Margin = new Thickness(0,0,8,0) };
        var ok = new Button { Content = "Выбрать", Padding = new Thickness(12,6,12,6), Margin = new Thickness(0,0,8,0) };
        var cancel = new Button { Content = "Отмена", Padding = new Thickness(12,6,12,6) };
        browse.Style = cancel.Style = (Style)window.FindResource("ActionButton");
        ok.Style = (Style)window.FindResource("PrimaryButton");
        dialog.SourceInitialized += delegate { WindowAppearance.DarkTitle(new WindowInteropHelper(dialog).Handle); };
        actions.Children.Add(browse); actions.Children.Add(ok); actions.Children.Add(cancel);
        string result = null;
        browse.Click += delegate {
            using (var folder = new Forms.FolderBrowserDialog()) {
                folder.Description = "Выберите родительскую папку установки";
                if (folder.ShowDialog() == Forms.DialogResult.OK) field.Text = folder.SelectedPath;
            }
        };
        ok.Click += delegate {
            try {
                if (!Path.IsPathRooted(field.Text)) throw new IOException("Укажите абсолютный путь.");
                result = Path.GetFullPath(field.Text.Trim()).TrimEnd(Path.DirectorySeparatorChar);
                if (String.Equals(result, Path.GetPathRoot(result).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Выберите отдельную папку игры.");
                if (!Directory.Exists(Path.GetDirectoryName(result))) throw new IOException("Родительская папка не существует.");
                dialog.DialogResult = true;
            } catch (Exception e) { MessageBox.Show(dialog, e.Message, "KiwiStudio"); }
        };
        cancel.Click += delegate { dialog.Close(); };
        return dialog.ShowDialog() == true ? result : null;
    }
    private static void Pause(string id) {
        string marker = Store.TaskPath(id) + ".stop";
        if (File.Exists(marker)) return;
        try {
            using (var stream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream)) writer.Write("pause");
        } catch (IOException) { if (!File.Exists(marker)) throw; }
    }
    private static string Size(long b) {
        if (b < 0) return "—";
        if (b >= 1073741824L) return (b / 1073741824.0).ToString("N2") + " ГиБ";
        if (b >= 1048576L) return (b / 1048576.0).ToString("N1") + " МиБ";
        if (b >= 1024L) return (b / 1024.0).ToString("N1") + " КиБ";
        return b + " Б";
    }
    private static string Eta(long remaining, long speed) {
        if (remaining <= 0 || speed <= 0) return "";
        double sec = Math.Ceiling((double)remaining / speed);
        if (sec >= 86400) return "Осталось " + Math.Floor(sec/86400) + " д " + Math.Floor(sec%86400/3600) + " ч";
        if (sec >= 3600) return "Осталось " + Math.Floor(sec/3600) + " ч " + Math.Floor(sec%3600/60) + " мин";
        if (sec >= 60) return "Осталось " + Math.Floor(sec/60) + " мин " + sec%60 + " с";
        return "Осталось " + sec + " с";
    }
    private static string State(Transfer t, bool running) {
        if (running && File.Exists(Store.TaskPath(t.Id) + ".stop"))
            return Store.RequestedState(t.Id) == "stopped" ? "Остановка…" : "Пауза…";
        if (!running && t.State == "paused" && Store.RequestedState(t.Id) == "stopped")
            return "Остановлено";
        bool starting = t.State == "starting" && DateTime.UtcNow.Ticks - t.Updated < TimeSpan.FromSeconds(15).Ticks;
        if (!running && !starting && (t.State == "downloading" || t.State == "starting" || t.State == "extracting"))
            return "Остановлено";
        switch (t.State) {
            case "starting": return "Подключение";
            case "downloading": return "Загрузка";
            case "extracting": return "Распаковка";
            case "paused": return "Пауза";
            case "stopped": return "Остановлено";
            case "done": return "Завершено";
            case "error": return "Ошибка";
            default: return "Остановлено";
        }
    }
    private DownloadRow OwnRow(Transfer t) {
        bool running = Store.Running(t.Id);
        string state = State(t, running);
        bool extracting = t.State == "extracting";
        long bytes = extracting ? t.Extracted : t.Bytes;
        long total = extracting ? t.ExtractTotal : t.Total;
        long speed = running && (t.State == "downloading" || extracting) && DateTime.UtcNow.Ticks - t.Updated < TimeSpan.FromSeconds(10).Ticks ? t.Speed : 0;
        double pct = total > 0 ? Math.Max(0, Math.Min(100, bytes * 100.0 / total)) : 0;
        string metrics = Size(bytes) + (total > 0 ? " / " + Size(total) + " · " + pct.ToString("N1") + "%" : " · размер неизвестен");
        if (speed > 0) metrics += " · " + Size(speed) + "/с";
        string detail = "Файл: " + t.FilePath + "\nСтатус: " + state + "\nПолучено: " + t.Bytes + " байт";
        detail += t.Total >= 0 ? "\nРазмер: " + t.Total + " байт" : "\nПолный размер неизвестен";
        if (t.Extract) detail += "\nПапка установки: " + t.InstallPath;
        if (extracting) detail += "\nРаспаковано: " + t.Extracted + " / " + t.ExtractTotal + " байт";
        if (speed > 0) detail += "\nСкорость: " + speed + " байт/с";
        string part = Store.Part(t);
        if (File.Exists(part)) detail += "\nЧастичный файл: " + part + "\nНа диске: " + new FileInfo(part).Length + " байт";
        if (!String.IsNullOrEmpty(t.Error)) detail += "\n\nОшибка: " + t.Error;
        bool pending = running && File.Exists(Store.TaskPath(t.Id) + ".stop");
        bool canInterrupt = running && !pending && (t.State == "downloading" || t.State == "starting");
        return new DownloadRow { Key=t.Id, Name=Path.GetFileName(t.FilePath), Path=t.FilePath, Status=state,
            Subtitle=Path.GetDirectoryName(t.FilePath), Glyph="\uE7C3", Metrics=metrics,
            Eta=Eta(total-bytes,speed), Percent=pct, ShowProgress=total > 0,
            CanPause=canInterrupt, CanStop=canInterrupt || (!running && t.State == "paused"),
            CanResume=!running && state != "Подключение" && t.State != "done", Complete=t.State == "done" || t.State == "error",
            External=false, Detail=detail };
    }
    private void Refresh() {
        if (!ready) return;
        try {
            tasks.Clear();
            foreach (string file in Directory.GetFiles(Store.Tasks, "*.json")) {
                var t = Store.Read(Path.GetFileNameWithoutExtension(file));
                if (t != null) tasks[t.Id] = t;
            }
            int active = 0, done = 0;
            long speed = 0;
            foreach (var t in tasks.Values) {
                if (t.State == "done") done++;
                if (Store.Running(t.Id)) {
                    active++;
                    if (t.State == "downloading" && DateTime.UtcNow.Ticks - t.Updated < TimeSpan.FromSeconds(10).Ticks)
                        speed += Math.Max(0, t.Speed);
                }
            }
            Find<TextBlock>("statActive").Text = active.ToString();
            Find<TextBlock>("statSpeed").Text = speed > 0 ? Size(speed) + "/с" : "—";
            Find<TextBlock>("statDone").Text = done.ToString();
            Find<TextBlock>("chromeStatus").Text = active > 0 ? "Задач: " + active : "Готово";
            Find<System.Windows.Shapes.Ellipse>("chromeStatusDot").Fill = Brush(active > 0 ? "#C4A5FF" : "#89839E");
            Find<TextBlock>("backgroundText").Text = active > 0 ? "Активных задач: " + active : "Нет активных задач";
            Find<Button>("pauseAll").IsEnabled = active > 0;
            Find<TextBlock>("navOwnText").Text = active > 0 ? "Мои загрузки · " + active : "Мои загрузки";
            Find<TextBlock>("navOtherText").Text = observed.Count > 0 ? "На компьютере · " + observed.Count : "На компьютере";
            var fresh = new List<DownloadRow>();
            if (page == "other") {
                foreach (var o in observed) {
                    double pct = o.Total > 0 ? Math.Min(100, o.Bytes*100.0/o.Total) : 0;
                    fresh.Add(new DownloadRow { Key=o.Path, Name=o.DisplayName ?? Path.GetFileName(o.Path), Path=o.Path, Status=o.Source,
                        Subtitle=o.Source + " · " + Path.GetDirectoryName(o.Path), Glyph="\uE770", External=true,
                        Percent=pct, ShowProgress=o.Total>0, Metrics=Size(o.Bytes)+(o.Total>0 ? " / "+Size(o.Total)+" · "+pct.ToString("N1")+"%" : " · размер неизвестен")+
                            (o.Speed>0 ? " · "+Size(o.Speed)+"/с" : ""),
                        Eta=Eta(o.Total-o.Bytes,o.Speed), Detail="Файл: "+o.Path+"\nИсточник: "+o.Source+"\nПолучено: "+o.Bytes+" байт"+(o.Total>0 ? "\nРазмер: "+o.Total+" байт" : "") });
                }
            } else {
                foreach (var t in tasks.Values.OrderByDescending(t => t.Created).ThenBy(t => t.Id))
                    if ((page == "history") == (t.State == "done")) fresh.Add(OwnRow(t));
            }
            string filter = search.Text.Trim();
            if (filter.Length > 0) fresh.RemoveAll(r => r.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in fresh) {
                keys.Add(n.Key);
                DownloadRow existing = null;
                foreach (var r in rows) if (String.Equals(r.Key,n.Key,StringComparison.OrdinalIgnoreCase)) { existing = r; break; }
                if (existing == null) rows.Add(n);
                else {
                    bool changed = false;
                    foreach (PropertyInfo p in typeof(DownloadRow).GetProperties()) {
                        if (p.GetSetMethod() == null) continue;
                        object value = p.GetValue(n,null);
                        if (!Object.Equals(p.GetValue(existing,null), value)) {
                            p.SetValue(existing,value,null); changed = true;
                        }
                    }
                    if (changed) existing.Refresh();
                }
            }
            for (int i=rows.Count-1;i>=0;i--) if (!keys.Contains(rows[i].Key)) rows.RemoveAt(i);
            for (int i=0;i<fresh.Count;i++) {
                int from = -1;
                for (int j=i;j<rows.Count;j++)
                    if (String.Equals(rows[j].Key,fresh[i].Key,StringComparison.OrdinalIgnoreCase)) { from=j; break; }
                if (from > i) rows.Move(from,i);
            }
            Find<TextBlock>("countText").Text = fresh.Count.ToString();
            Find<StackPanel>("emptyPanel").Visibility = fresh.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("emptyTitle").Text = filter.Length>0 ? "Ничего не найдено" : page=="other" ? "Загрузки не обнаружены" : page=="history" ? "История пуста" : "Загрузок пока нет";
            Find<TextBlock>("emptyDescription").Text = filter.Length>0 ? "Попробуйте другое имя файла." : page=="other" ? "Доступные сторонние загрузки появятся здесь." : page=="history" ? "Завершённые задачи появятся здесь." : "Вставьте ссылку, чтобы начать скачивание.";
            Find<TextBlock>("footer").Text = page=="other" ? "Наблюдение за curl, aria2 и временными файлами в Downloads. Некоторые загрузки недоступны." :
                "Фоновые загрузки продолжаются после закрытия окна. Размеры показаны в двоичных единицах.";
        } catch (Exception e) {
            Debug.WriteLine(e);
            Find<TextBlock>("footer").Text = "Не удалось обновить список: " + e.Message;
        }
    }
    private void HandleRowAction(string action, string key) {
        Safe(delegate {
            if (action == "details") Details(key);
            else if (action == "pause" && Store.Running(key) && !File.Exists(Store.TaskPath(key) + ".stop")) Pause(key);
            else if (action == "stop") {
                var t = Store.Read(key);
                if (t == null) return;
                if (Store.Running(key)) {
                    File.WriteAllText(Store.TaskPath(key) + ".stop", "stop");
                } else if (t.State == "paused") {
                    File.WriteAllText(Store.TaskPath(key) + ".stop", "stop");
                    t.State = "stopped"; t.Speed = 0; Store.Write(t);
                }
            } else if (action == "resume" && !Store.Running(key)) {
                var t = Store.Read(key);
                if (t == null || t.State == "done") return;
                if (!t.DownloadComplete && t.Bytes > 0 && !File.Exists(Store.Part(t))) {
                    Message("Частичный файл не найден. Новая загрузка не начата."); return;
                }
                Store.Start(key);
            }
            Refresh();
        });
    }
    private void Details(string key) {
        DownloadRow row = null;
        foreach (var r in rows) if (String.Equals(r.Key,key,StringComparison.OrdinalIgnoreCase)) { row=r; break; }
        if (row == null) return;
        var dialog = Program.Load("details.xaml");
        dialog.Title = "KiwiStudio · Сведения"; dialog.Owner = window;
        ((TextBox)dialog.FindName("detailText")).Text = row.Detail;
        var open = (Button)dialog.FindName("openFolder");
        var copy = (Button)dialog.FindName("copyPath");
        var edit = (Button)dialog.FindName("editLink");
        var remove = (Button)dialog.FindName("removeTask");
        var close = (Button)dialog.FindName("closeDetails");
        foreach (var b in new [] {open,copy,edit,remove,close}) b.Style = (Style)window.FindResource("ActionButton");
        Transfer task = row.External ? null : Store.Read(key);
        bool idle = task != null && !Store.Running(key);
        edit.Visibility = idle && !task.DownloadComplete ? Visibility.Visible : Visibility.Collapsed;
        remove.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        open.Click += delegate { Safe(delegate {
            string dir = Path.GetDirectoryName(row.Path);
            if (!Directory.Exists(dir)) { Message("Папка недоступна."); return; }
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute=true });
        }); };
        copy.Click += delegate { Safe(delegate { Clipboard.SetText(row.Path); }); };
        close.Click += delegate { dialog.Close(); };
        remove.Click += delegate { Safe(delegate {
            if (Store.Running(key)) return;
            if (MessageBox.Show(dialog,"Убрать запись? Файлы останутся на диске.","KiwiStudio",
                MessageBoxButton.YesNo,MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            File.Delete(Store.TaskPath(key)); dialog.Close();
        }); };
        edit.Click += delegate { Safe(delegate {
            if (Store.Running(key)) return;
            var prompt = Program.Load("link.xaml"); prompt.Owner=dialog; prompt.Title="KiwiStudio · Новая ссылка";
            var field = (TextBox)prompt.FindName("linkField");
            field.Style = (Style)window.FindResource("Field");
            ((Button)prompt.FindName("cancelLink")).Style = (Style)window.FindResource("ActionButton");
            ((Button)prompt.FindName("saveLink")).Style = (Style)window.FindResource("PrimaryButton");
            ((Button)prompt.FindName("cancelLink")).Click += delegate { prompt.Close(); };
            ((Button)prompt.FindName("saveLink")).Click += delegate {
                Uri uri;
                if (!ValidUrl(field.Text,out uri)) { MessageBox.Show(prompt,"Введите ссылку HTTP или HTTPS.","KiwiStudio"); return; }
                if (Store.Running(key)) return;
                var t=Store.Read(key); if (t == null) return;
                t.UrlSecret=Store.Secret(uri.AbsoluteUri); t.State="paused"; t.Error=""; Store.Write(t);
                prompt.DialogResult=true;
            };
            if (prompt.ShowDialog() == true) dialog.Close();
        }); };
        dialog.ShowDialog();
    }
    private void ScanAsync() {
        if (Interlocked.Exchange(ref scanning,1) != 0) return;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                var found = ExternalScanner.Scan();
                DateTime now = DateTime.UtcNow;
                double elapsed = (now - sampleTime).TotalSeconds;
                var next = new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in found) {
                    long old;
                    if (previous.TryGetValue(item.Path,out old) && elapsed > 0 && elapsed < 60)
                        item.Speed = (long)Math.Max(0,(item.Bytes-old)/elapsed);
                    next[item.Path]=item.Bytes;
                }
                previous.Clear();
                foreach (var pair in next) previous[pair.Key]=pair.Value;
                sampleTime=now; observed=found;
            } catch (Exception e) { Debug.WriteLine(e); }
            finally { Interlocked.Exchange(ref scanning,0); }
        });
    }
}

public static class ExternalScanner
{
    private static void Add(List<Observation> result, HashSet<string> seen, string path, string source, long total) {
        try {
            path=Path.GetFullPath(path);
            if (!File.Exists(path) || !seen.Add(path)) return;
            result.Add(new Observation { Path=path, Source=source, Bytes=new FileInfo(path).Length, Total=total });
        } catch {}
    }
    private static void TempFiles(List<Observation> result, HashSet<string> seen, string dir, int depth) {
        try {
            foreach (string file in Directory.GetFiles(dir)) {
                string ext=Path.GetExtension(file).ToLowerInvariant();
                if ((ext==".crdownload" || ext==".part" || ext==".partial" || ext==".download") &&
                    !Regex.IsMatch(file,@"\.kiwi-[a-f0-9]{32}\.part$")) Add(result,seen,file,"Временный файл",-1);
            }
            if (depth > 0) foreach (string child in Directory.GetDirectories(dir)) {
                try {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint)==0) TempFiles(result,seen,child,depth-1);
                } catch {}
            }
        } catch {}
    }
    public static List<Observation> Scan() {
        var result=new List<Observation>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string knownPath="", knownName=""; long knownTotal=-1;
        // Optional metadata from the previous version, when present.
        try {
            string old=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"MasterInstaller\known-observations.json");
            var obj=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(old));
            knownPath=(string)obj["Path"]; knownName=Path.GetFileName(knownPath); knownTotal=Convert.ToInt64(obj["Total"]);
        } catch {}
        try {
            using (var query=new ManagementObjectSearcher("SELECT Name,CommandLine FROM Win32_Process WHERE Name='curl.exe' OR Name='aria2c.exe'"))
            using (var items=query.Get()) foreach (ManagementObject proc in items) {
                using (proc) {
                    string line=Convert.ToString(proc["CommandLine"]);
                    var match=Regex.Match(line,@"(?:^|\s)(?:-o|--output|--out)\s+(?:""([^""]+)""|(\S+))",RegexOptions.IgnoreCase);
                    if (!match.Success) continue;
                    string path=match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                    if (!Path.IsPathRooted(path)) {
                        if (String.Equals(path,knownName,StringComparison.OrdinalIgnoreCase)) path=knownPath;
                        else continue;
                    }
                    long total=String.Equals(path,knownPath,StringComparison.OrdinalIgnoreCase) ? knownTotal : -1;
                    Add(result,seen,path,Convert.ToString(proc["Name"]),total);
                }
            }
        } catch {}
        // Observe still-running jobs from the previous PowerShell version without taking ownership.
        try {
            string oldTasks=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"MasterInstaller\tasks");
            if (Directory.Exists(oldTasks)) foreach (string taskFile in Directory.GetFiles(oldTasks,"*.json")) {
                try {
                    if (!File.Exists(taskFile + ".lock")) continue;
                    bool active=false;
                    try { using (var f=new FileStream(taskFile+".lock",FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {} }
                    catch (IOException) { active=true; }
                    if (!active) continue;
                    var obj=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(taskFile));
                    string id=Convert.ToString(obj["Id"]), dest=Convert.ToString(obj["Path"]);
                    Guid parsed;
                    if (!Guid.TryParseExact(id,"N",out parsed) || String.IsNullOrEmpty(dest)) continue;
                    string part=dest+".master-"+id+".part";
                    int count=result.Count;
                    Add(result,seen,part,"Мастер установки",Convert.ToInt64(obj["Total"]));
                    if (result.Count > count) result[result.Count-1].DisplayName=Path.GetFileName(dest);
                } catch {}
            }
        } catch {}
        TempFiles(result,seen,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),2);
        return result;
    }
}
