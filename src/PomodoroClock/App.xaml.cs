using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace PomodoroClock;

public partial class App : Application
{
    private Mutex? _instance;
    private bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);
        _instance = new Mutex(true, @"Local\PomodoroClock.Desktop", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("番茄时刻正在运行。可从任务栏或系统托盘打开它。", "番茄时刻");
            Shutdown();
            return;
        }

        try
        {
            var dataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PomodoroClock");
            var dataOption = Array.IndexOf(args.Args, "--data-directory");
            if (dataOption >= 0 && args.Args.ElementAtOrDefault(dataOption + 1) is { } overrideDirectory)
                dataDirectory = Path.GetFullPath(overrideDirectory);

            var store = new FocusStore(dataDirectory);
            MainWindow = new MainWindow(store, store.Load());
            MainWindow.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show($"无法启动番茄时刻。\n{error.Message}", "番茄时刻", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs args)
    {
        if (_ownsMutex)
            _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(args);
    }
}
