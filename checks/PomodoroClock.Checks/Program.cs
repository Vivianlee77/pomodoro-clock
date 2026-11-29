using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PomodoroClock;

internal static class Program
{
    private static readonly DateTimeOffset Start = new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);

    [STAThread]
    private static void Main(string[] args)
    {
        PauseAndRestore();
        CompleteFullCycle();
        SkipAndReset();
        RestoreExpiredTimer();
        RecoverBackupAndExport();
        Console.WriteLine("PASS: pause and resume, full cycle, skip and reset, deadline recovery, persistence, CSV");
        if (args is ["--ui", var previewDirectory])
            CheckWindow(Path.GetFullPath(previewDirectory));
    }

    private static void PauseAndRestore()
    {
        using var storage = TemporaryStorage();
        var task = new FocusTask { Title = "读论文" };
        var data = new FocusData { Tasks = [task], SelectedTaskId = task.Id };
        var timer = new FocusTimer(data);
        timer.Toggle(Start);
        timer.Toggle(Start.AddMinutes(7));
        storage.Store.Save(data);

        data = storage.Store.Load();
        timer = new FocusTimer(data);
        Equal(TimeSpan.FromMinutes(18), timer.RemainingAt(Start.AddHours(1)), "paused time survives reload");
        Equal(false, timer.IsRunning, "restored paused status");
        data.Tasks[0].Title = "写论文";
        timer.Toggle(Start.AddHours(1));
        Equal(Phase.Focus, timer.CompleteIfDue(Start.AddMinutes(78)), "resumed timer finishes");
        Equal("读论文", data.Sessions.Single().TaskTitle, "history snapshots the original title");
        Equal(25, data.Sessions.Single().Minutes, "elapsed pause is excluded from focus time");
        Equal<Phase?>(null, timer.CompleteIfDue(Start.AddMinutes(79)), "completion is recorded once");
    }

    private static void CompleteFullCycle()
    {
        var data = new FocusData
        {
            Settings = new FocusSettings
            {
                FocusMinutes = 1, ShortBreakMinutes = 1, LongBreakMinutes = 2,
                Rounds = 2, AutoStartBreaks = true, AutoStartFocus = true
            }
        };
        var timer = new FocusTimer(data);
        timer.ReloadDurations();
        timer.Toggle(Start);
        timer.CompleteIfDue(Start.AddMinutes(1));
        Equal(Phase.ShortBreak, timer.Current.Phase, "first focus leads to short break");
        Equal(true, timer.IsRunning, "break starts automatically");
        timer.CompleteIfDue(Start.AddMinutes(2));
        Equal(Phase.Focus, timer.Current.Phase, "after short break");
        Equal(true, timer.IsRunning, "focus starts automatically");
        timer.CompleteIfDue(Start.AddMinutes(3));
        Equal(Phase.LongBreak, timer.Current.Phase, "second focus leads to long break");
        Equal(2, data.Sessions.Count, "breaks do not count toward the daily goal");
        timer.CompleteIfDue(Start.AddMinutes(5));
        Equal(0, timer.Current.CompletedRounds, "long break resets the round count");
    }

    private static void SkipAndReset()
    {
        var data = new FocusData();
        var timer = new FocusTimer(data);
        timer.Toggle(Start);
        data.Settings.FocusMinutes = 12;
        timer.ReloadDurations();
        Equal(TimeSpan.FromMinutes(25), timer.Current.Duration, "settings preserve the active phase duration");
        timer.Reset();
        Equal(TimeSpan.FromMinutes(12), timer.RemainingAt(Start), "reset uses the updated settings");
        timer.Skip();
        Equal(Phase.ShortBreak, timer.Current.Phase, "skipping focus selects a short break");
        Equal(0, timer.Current.CompletedRounds, "skipped focus does not advance the round");
        Equal(0, data.Sessions.Count, "skipped and reset sessions do not enter history");
    }

    private static void RestoreExpiredTimer()
    {
        using var storage = TemporaryStorage();
        var data = new FocusData { Settings = new FocusSettings { AutoStartBreaks = true } };
        var timer = new FocusTimer(data);
        timer.Toggle(Start);
        storage.Store.Save(data);
        data = storage.Store.Load();
        timer = new FocusTimer(data);
        timer.CompleteIfDue(Start.AddHours(3));
        Equal(Start.AddMinutes(25), data.Sessions.Single().EndedAt, "history preserves the original deadline");
        Equal(Phase.ShortBreak, timer.Current.Phase, "recovery selects the next phase");
        Equal(false, timer.IsRunning, "a long delay does not start an unattended phase");
    }

    private static void RecoverBackupAndExport()
    {
        using var storage = TemporaryStorage();
        var data = new FocusData { Sessions = [new(Start, 25, null, "=中文,\"测试\"")] };
        storage.Store.Save(data);
        data.Sessions.Clear();
        storage.Store.Save(data);
        File.WriteAllText(Path.Combine(storage.Store.DirectoryPath, "data.json"), "incomplete");
        var recovered = storage.Store.Load();
        Equal(1, recovered.Sessions.Count, "a corrupted file restores the previous backup");
        Equal(1, Directory.GetFiles(storage.Store.DirectoryPath, "data.json.unreadable-*").Length, "preserved damaged file");
        var csv = Path.Combine(storage.Store.DirectoryPath, "export.csv");
        SessionExport.Write(csv, recovered.Sessions);
        var bytes = File.ReadAllBytes(csv);
        Equal(true, bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }), "spreadsheet-compatible text encoding");
        Equal(true, File.ReadAllText(csv).Contains("\"'=中文,\"\"测试\"\"\"", StringComparison.Ordinal), "CSV escapes quoted titles and neutralizes formulas");
    }

    private static void CheckWindow(string output)
    {
        using var storage = TemporaryStorage();
        Directory.CreateDirectory(output);
        var app = new App();
        app.InitializeComponent();
        var task = new FocusTask { Title = "阅读并整理文献笔记" };
        var data = new FocusData
        {
            Tasks = [task, new() { Title = "整理本周任务" }],
            Settings = new FocusSettings { CloseToTray = false, PlaySound = false, ShowNotifications = false },
            Sessions = [new(DateTimeOffset.Now.AddHours(-1), 25, task.Id, task.Title)]
        };
        var window = new MainWindow(storage.Store, data)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -2000,
            Top = 40
        };
        app.MainWindow = window;
        window.Show();
        Capture(window, output, "focus");
        Click(window, "NavTasks");
        Find<TextBox>(window, "TaskTitleInput").Text = "验证待办";
        Click(window, "TaskSubmit");
        Equal(true, storage.Store.Load().Tasks.Any(item => item.Title == "验证待办"), "task entry saves");
        Capture(window, output, "tasks");
        Click(window, "NavHistory");
        Equal(true, Find<Button>(window, "ExportButton").IsEnabled, "history is available for export");
        Capture(window, output, "history");
        Click(window, "NavSettings");
        Find<TextBox>(window, "FocusMinutes").Text = "1";
        Capture(window, output, "settings");
        Click(window, "SaveSettingsButton");
        Click(window, "NavFocus");
        Equal("01:00", Find<TextBlock>(window, "TimeLabel").Text, "updated timer appears in the main window");
        Click(window, "ToggleButton");
        Equal(true, storage.Store.Load().Timer.DueAt.HasValue, "start button saves the running deadline");
        Click(window, "ToggleButton");
        Equal(false, storage.Store.Load().Timer.DueAt.HasValue, "pause button clears the running deadline");
        Equal(true, storage.Store.Load().Timer.HasStarted, "pause preserves progress");
        window.Width = 880;
        window.Height = 650;
        Capture(window, output, "compact");
        window.Close();
        Console.WriteLine("PASS: desktop startup, four pages, new task, history, settings, start and pause UI");
    }

    private static T Find<T>(Window window, string name) where T : class =>
        window.FindName(name) as T ?? throw new InvalidOperationException($"Missing UI element {name}");

    private static void Click(Window window, string name) =>
        Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Capture(Window window, string directory, string name)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var content = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth),
            (int)Math.Ceiling(content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(file);
    }

    private static TemporaryStore TemporaryStorage() => new(
        Directory.CreateTempSubdirectory("pomodoro-check-").FullName);

    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{label}: expected {expected}, actual {actual}");
    }

    private sealed class TemporaryStore(string path) : IDisposable
    {
        public FocusStore Store { get; } = new(path);
        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(path))
                File.Delete(file);
            Directory.Delete(path);
        }
    }
}
