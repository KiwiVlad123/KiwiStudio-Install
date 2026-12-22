using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;

public sealed class DownloadRow : INotifyPropertyChanged
{
    public static Action<string, string> ExecuteAction;
    public ICommand PauseCommand { get; private set; }
    public ICommand StopCommand { get; private set; }
    public ICommand ResumeCommand { get; private set; }
    public ICommand DetailsCommand { get; private set; }
    public DownloadRow() {
        PauseCommand = new RowCommand(this, "pause");
        StopCommand = new RowCommand(this, "stop");
        ResumeCommand = new RowCommand(this, "resume");
        DetailsCommand = new RowCommand(this, "details");
    }
    private sealed class RowCommand : ICommand {
        private readonly DownloadRow row;
        private readonly string action;
        public RowCommand(DownloadRow row, string action) { this.row = row; this.action = action; }
        public bool CanExecute(object parameter) { return true; }
        public void Execute(object parameter) {
            var handler = ExecuteAction;
            if (handler != null && !String.IsNullOrEmpty(row.Key)) handler(action, row.Key);
        }
        public event EventHandler CanExecuteChanged { add {} remove {} }
    }
    public string Key { get; set; }
    public string Name { get; set; }
    public string Subtitle { get; set; }
    public string Glyph { get; set; }
    public string Metrics { get; set; }
    public string Eta { get; set; }
    public double Percent { get; set; }
    public bool ShowProgress { get; set; }
    public bool CanPause { get; set; }
    public bool CanStop { get; set; }
    public bool CanResume { get; set; }
    public string Path { get; set; }
    public string Status { get; set; }
    public string Detail { get; set; }
    public bool External { get; set; }
    public bool Complete { get; set; }
    public event PropertyChangedEventHandler PropertyChanged;
    public void Refresh() {
        var handler = PropertyChanged;
        if (handler != null) handler(this, new PropertyChangedEventArgs(null));
    }
}

public static class WindowAppearance
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(System.IntPtr hwnd, int attribute, ref int value, int size);
    public static void DarkTitle(System.IntPtr hwnd) {
        try {
            int enabled = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref enabled, 4) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref enabled, 4);
            // Windows 11 can round the frameless window using the system compositor.
            int round = 2;
            DwmSetWindowAttribute(hwnd, 33, ref round, 4);
        } catch { }
    }
}
