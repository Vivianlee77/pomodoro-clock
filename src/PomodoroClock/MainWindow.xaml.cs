using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace PomodoroClock;

public partial class MainWindow : Window
{
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
    private static readonly SolidColorBrush InactiveBar = new(Color.FromRgb(192, 165, 143));
    private readonly FocusData _data;
    private readonly FocusStore _store;
    private readonly FocusTimer _timer;
    private readonly DispatcherTimer _ticker;
    private readonly Forms.NotifyIcon _tray;
    private readonly Forms.ContextMenuStrip _trayMenu;
    private readonly Forms.ToolStripMenuItem _trayToggle;
    private readonly Drawing.Icon _icon;
    private Guid? _editingTaskId;
    private DateTime _localDate;
    private DateTimeOffset _lastTrayTime;
    private DateTimeOffset _feedbackUntil;
    private DateTimeOffset _nextSaveAttempt;
    private bool _allowExit;
    private bool _dirty;
    private bool _trayExplained;

    public MainWindow(FocusStore store, FocusData data)
    {
        _store = store;
        _data = data;
        _timer = new FocusTimer(data);
        InitializeComponent();
        Topmost = _data.Settings.StayOnTop;

        var iconUri = new Uri("/PomodoroClock;component/Assets/tomato.ico", UriKind.Relative);
        using (var stream = Application.GetResourceStream(iconUri)!.Stream)
            _icon = new Drawing.Icon(stream);
        _trayMenu = new Forms.ContextMenuStrip();
        _trayMenu.Items.Add("打开番茄时刻", null, (_, _) => RestoreWindow());
        _trayToggle = (Forms.ToolStripMenuItem)_trayMenu.Items.Add("开始专注", null, (_, _) => ToggleTimer());
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add("退出", null, (_, _) => ExitApplication());
        _tray = new Forms.NotifyIcon { Icon = _icon, Text = "番茄时刻", ContextMenuStrip = _trayMenu, Visible = true };
        _tray.DoubleClick += (_, _) => RestoreWindow();
        _tray.BalloonTipClicked += (_, _) => RestoreWindow();

        _timer.ReloadDurations();
        _localDate = DateTime.Today;
        if (_timer.CompleteIfDue(DateTimeOffset.UtcNow, allowAutoStart: false) is not null)
            Commit();
        HistoryFilter.SelectedIndex = 0;
        Navigate(FocusPage, NavFocus, "专注");
        RefreshData();
        RenderClock(DateTimeOffset.UtcNow);
        if (_store.LoadNotice is { } notice)
            ShowFeedback(notice, seconds: 22);

        _ticker = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(200) };
        _ticker.Tick += (_, _) => OnTick();
        _ticker.Start();
    }

    private void OnTick()
    {
        var now = DateTimeOffset.UtcNow;
        HandleDeadline(now);
        if (_localDate != DateTime.Today)
        {
            _localDate = DateTime.Today;
            RefreshData();
        }
        if (_dirty && now >= _nextSaveAttempt)
            Commit();
        if (Feedback.Visibility == Visibility.Visible && now >= _feedbackUntil)
            Feedback.Visibility = Visibility.Collapsed;
        RenderClock(now);
    }

    private bool HandleDeadline(DateTimeOffset now)
    {
        if (_timer.CompleteIfDue(now) is not { } finished)
            return false;

        Commit();
        RefreshData();
        var next = PhaseText(_timer.Current.Phase);
        var message = $"{PhaseText(finished)}结束。{(_timer.IsRunning ? "已开始" : "接下来是")}{next}。";
        ShowFeedback(message);
        if (_data.Settings.PlaySound)
            SystemSounds.Asterisk.Play();
        if (_data.Settings.ShowNotifications)
            _tray.ShowBalloonTip(4500, "番茄时刻", message, Forms.ToolTipIcon.Info);
        return true;
    }

    private void RenderClock(DateTimeOffset now)
    {
        var state = _timer.Current;
        var remaining = _timer.RemainingAt(now);
        var seconds = (int)Math.Ceiling(remaining.TotalSeconds);
        var time = $"{seconds / 60:00}:{seconds % 60:00}";
        if (TimeLabel.Text != time)
            TimeLabel.Text = time;

        var phase = PhaseText(state.Phase);
        var status = _timer.IsRunning ? $"{phase}中" : state.HasStarted ? "已暂停" : "准备开始";
        var action = _timer.IsRunning ? "暂停" : state.HasStarted ? "继续" : $"开始{phase}";
        PhaseStatus.Text = status;
        CycleLabel.Text = $"本轮 {Math.Min(state.CompletedRounds, _data.Settings.Rounds)} / {_data.Settings.Rounds}";
        ToggleButton.Content = action;
        ResetButton.IsEnabled = state.HasStarted;
        SetPhaseButton(FocusPhase, Phase.Focus, state);
        SetPhaseButton(ShortPhase, Phase.ShortBreak, state);
        SetPhaseButton(LongPhase, Phase.LongBreak, state);

        var accent = state.Phase == Phase.Focus ? "Accent" : "Leaf";
        var brush = (Brush)FindResource(accent);
        Ring.FillBrush = brush;
        Ring.Fraction = remaining.TotalSeconds / state.Duration.TotalSeconds;
        ToggleButton.Background = brush;
        ToggleButton.BorderBrush = brush;

        var task = state.Phase == Phase.Focus && state.HasStarted
            ? state.TaskTitle
            : _data.SelectedTask?.Title;
        SelectedTaskLabel.Text = string.IsNullOrWhiteSpace(task) ? "未关联待办" : "关联待办 · " + task;
        SelectedTaskLabel.ToolTip = task;

        _trayToggle.Text = action;
        if (now - _lastTrayTime >= TimeSpan.FromSeconds(1))
        {
            _tray.Text = $"番茄时刻 · {status} {time}";
            _lastTrayTime = now;
        }
    }

    private static void SetPhaseButton(Button button, Phase phase, TimerState state)
    {
        button.Tag = state.Phase == phase ? "Selected" : null;
        button.IsEnabled = !state.HasStarted || state.Phase == phase;
    }

    private static string PhaseText(Phase phase) => phase switch
    {
        Phase.ShortBreak => "短休息",
        Phase.LongBreak => "长休息",
        _ => "专注"
    };

    private void ToggleClick(object sender, RoutedEventArgs args) => ToggleTimer();

    private void ToggleTimer()
    {
        var now = DateTimeOffset.UtcNow;
        if (!HandleDeadline(now))
        {
            _timer.Toggle(now);
            Commit();
        }
        RenderClock(now);
    }

    private void ResetClick(object sender, RoutedEventArgs args)
    {
        var now = DateTimeOffset.UtcNow;
        if (_timer.Current.HasStarted && !HandleDeadline(now))
        {
            _timer.Reset();
            Commit();
        }
        RenderClock(now);
    }

    private void SkipClick(object sender, RoutedEventArgs args)
    {
        var now = DateTimeOffset.UtcNow;
        if (!HandleDeadline(now))
        {
            _timer.Skip();
            Commit();
            ShowFeedback($"已切换到{PhaseText(_timer.Current.Phase)}。");
        }
        RenderClock(now);
    }

    private void ChooseFocus(object sender, RoutedEventArgs args) => ChoosePhase(Phase.Focus);
    private void ChooseShort(object sender, RoutedEventArgs args) => ChoosePhase(Phase.ShortBreak);
    private void ChooseLong(object sender, RoutedEventArgs args) => ChoosePhase(Phase.LongBreak);

    private void ChoosePhase(Phase phase)
    {
        if (_timer.Current.HasStarted || _timer.Current.Phase == phase)
            return;
        _timer.SelectPhase(phase);
        Commit();
        RenderClock(DateTimeOffset.UtcNow);
    }

    private void RefreshData()
    {
        DateLabel.Text = _localDate.ToString("M月d日  dddd", Chinese);
        var datedSessions = _data.Sessions.ToLookup(session => session.EndedAt.LocalDateTime.Date);
        var today = datedSessions[_localDate].ToArray();
        var minutes = today.Sum(session => session.Minutes);
        TodayTime.Text = FormatMinutes(minutes);
        GoalLabel.Text = $"{today.Length} / {_data.Settings.DailyGoal} 个";
        GoalBar.Maximum = _data.Settings.DailyGoal;
        GoalBar.Value = Math.Min(today.Length, _data.Settings.DailyGoal);

        var dates = Enumerable.Range(0, 7).Select(index => _localDate.AddDays(index - 6)).ToArray();
        var counts = dates.Select(date => datedSessions[date].Count()).ToArray();
        var scale = Math.Max(1, counts.Max());
        WeeklyChart.ItemsSource = dates.Select((date, index) => new
        {
            Day = date.ToString("ddd", Chinese).Replace("周", "", StringComparison.Ordinal),
            CountText = counts[index] == 0 ? "" : counts[index].ToString(Chinese),
            Height = 5 + 34.0 * counts[index] / scale,
            Brush = counts[index] == 0 ? (Brush)FindResource("Stroke") : index == 6 ? (Brush)FindResource("Accent") : InactiveBar,
            Tooltip = $"{date:M月d日} · {counts[index]} 个番茄"
        }).ToArray();

        RefreshTasks();
        RefreshHistory();
    }

    private void RefreshTasks()
    {
        var open = _data.Tasks.Where(task => !task.Done).ToArray();
        QuickEmpty.Visibility = open.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        QuickTasks.ItemsSource = open.Take(4).Select(task => new
        {
            task.Id,
            task.Title,
            Background = FindResource(task.Id == _data.SelectedTaskId ? "Tint" : "Card")
        }).ToArray();
        TaskTally.Text = $"{open.Length} 项待办 · {_data.Tasks.Count - open.Length} 项已完成";
        TasksEmpty.Visibility = _data.Tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AllTasks.ItemsSource = _data.Tasks.OrderBy(task => task.Done).Select(task => new
        {
            task.Id,
            task.Title,
            task.Done,
            SelectLabel = task.Id == _data.SelectedTaskId ? "取消关联" : "关联专注",
            CanSelect = !task.Done
        }).ToArray();
    }

    private void AddQuickTask(object sender, RoutedEventArgs args) => SaveTask(QuickTitle, null);
    private void SaveTaskClick(object sender, RoutedEventArgs args) => SaveTask(TaskTitleInput, _editingTaskId);

    private void TaskInputKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || sender is not TextBox input)
            return;
        SaveTask(input, input == TaskTitleInput ? _editingTaskId : null);
        args.Handled = true;
    }

    private void SaveTask(TextBox input, Guid? taskId)
    {
        var name = input.Text.Trim();
        if (name.Length == 0)
        {
            ShowFeedback("请输入待办名称。");
            input.Focus();
            return;
        }
        if (taskId is null)
            _data.Tasks.Add(new FocusTask { Title = name });
        else if (_data.Tasks.Find(task => task.Id == taskId) is { } existing)
            existing.Title = name;

        if (input == TaskTitleInput)
            ClearTaskEdit();
        else
            input.Clear();

        ShowFeedback(taskId is null ? "已添加待办。" : "已保存待办。");
        Commit();
        RefreshTasks();
        RenderClock(DateTimeOffset.UtcNow);
    }

    private void SelectTaskClick(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { CommandParameter: Guid id } || _data.Tasks.Find(task => task.Id == id && !task.Done) is null)
            return;

        var selected = _data.SelectedTaskId != id;
        _data.SelectedTaskId = selected ? id : null;
        ShowFeedback(selected ? "已关联到下一次开始的专注。" : "已取消待办关联。");
        Commit();
        RefreshTasks();
        RenderClock(DateTimeOffset.UtcNow);
    }

    private void ToggleTaskDone(object sender, RoutedEventArgs args)
    {
        if (sender is not CheckBox { CommandParameter: Guid id } || _data.Tasks.Find(task => task.Id == id) is not { } task)
            return;
        task.Done = !task.Done;
        if (task.Done && _data.SelectedTaskId == id)
            _data.SelectedTaskId = null;
        Commit();
        RefreshTasks();
        RenderClock(DateTimeOffset.UtcNow);
    }

    private void EditTaskClick(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { CommandParameter: Guid id } || _data.Tasks.Find(task => task.Id == id) is not { } task)
            return;
        _editingTaskId = id;
        TaskTitleInput.Text = task.Title;
        TaskSubmit.Content = "保存待办";
        TaskEditHelp.Visibility = Visibility.Visible;
        TaskTitleInput.Focus();
        TaskTitleInput.SelectAll();
    }

    private void CancelTaskEdit(object sender, RoutedEventArgs args) => ClearTaskEdit();

    private void ClearTaskEdit()
    {
        _editingTaskId = null;
        TaskTitleInput.Clear();
        TaskSubmit.Content = "添加待办";
        TaskEditHelp.Visibility = Visibility.Collapsed;
    }

    private void DeleteTaskClick(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { CommandParameter: Guid id } || _data.Tasks.Find(task => task.Id == id) is not { } task)
            return;
        if (MessageBox.Show(this, $"删除「{task.Title}」？已有的专注记录会保留。", "删除待办",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _data.Tasks.Remove(task);
        if (_data.SelectedTaskId == id)
            _data.SelectedTaskId = null;
        if (_editingTaskId == id)
            ClearTaskEdit();
        Commit();
        RefreshTasks();
        RenderClock(DateTimeOffset.UtcNow);
    }

    private FocusSession[] FilteredSessions()
    {
        var from = HistoryFilter.SelectedIndex switch
        {
            0 => _localDate.AddDays(-6),
            1 => _localDate.AddDays(-29),
            _ => DateTime.MinValue
        };
        return _data.Sessions.Where(session => session.EndedAt.LocalDateTime >= from)
            .OrderByDescending(session => session.EndedAt).ToArray();
    }

    private void HistoryFilterChanged(object sender, SelectionChangedEventArgs args)
    {
        if (HistoryItems is not null)
            RefreshHistory();
    }

    private void RefreshHistory()
    {
        var sessions = FilteredSessions();
        HistorySummary.Text = $"{sessions.Length} 个番茄 · {FormatMinutes(sessions.Sum(session => session.Minutes))}";
        HistoryEmpty.Visibility = sessions.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = sessions.Length > 0;
        HistoryItems.ItemsSource = sessions.Select(session => new
        {
            LocalTime = session.EndedAt.LocalDateTime.ToString("MM-dd  HH:mm", Chinese),
            Title = string.IsNullOrEmpty(session.TaskTitle) ? "未关联待办" : session.TaskTitle,
            Duration = $"{session.Minutes} 分钟"
        }).ToArray();
    }

    private void ExportHistory(object sender, RoutedEventArgs args)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"专注记录-{DateTime.Today:yyyy-MM-dd}.csv",
            AddExtension = true
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            SessionExport.Write(dialog.FileName, FilteredSessions());
            ShowFeedback("已导出当前筛选范围的记录。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowFeedback($"导出失败。{error.Message}", seconds: 18);
        }
    }

    private static string FormatMinutes(int minutes) => minutes switch
    {
        < 60 => $"{minutes} 分钟",
        _ when minutes % 60 == 0 => $"{minutes / 60} 小时",
        _ => $"{minutes / 60} 小时 {minutes % 60} 分"
    };

    private void LoadSettingsForm(FocusSettings settings)
    {
        FocusMinutes.Text = settings.FocusMinutes.ToString(Chinese);
        ShortMinutes.Text = settings.ShortBreakMinutes.ToString(Chinese);
        LongMinutes.Text = settings.LongBreakMinutes.ToString(Chinese);
        Rounds.Text = settings.Rounds.ToString(Chinese);
        DailyGoal.Text = settings.DailyGoal.ToString(Chinese);
        AutoBreak.IsChecked = settings.AutoStartBreaks;
        AutoFocus.IsChecked = settings.AutoStartFocus;
        NotifySetting.IsChecked = settings.ShowNotifications;
        SoundSetting.IsChecked = settings.PlaySound;
        TraySetting.IsChecked = settings.CloseToTray;
        TopSetting.IsChecked = settings.StayOnTop;
    }

    private void SaveSettingsClick(object sender, RoutedEventArgs args)
    {
        if (!ReadNumber(FocusMinutes, "专注时长", 180, out var focus)
            || !ReadNumber(ShortMinutes, "短休息", 60, out var shortBreak)
            || !ReadNumber(LongMinutes, "长休息", 120, out var longBreak)
            || !ReadNumber(Rounds, "长休息前的番茄数", 12, out var rounds)
            || !ReadNumber(DailyGoal, "每日番茄目标", 40, out var goal))
            return;

        _data.Settings = new FocusSettings
        {
            FocusMinutes = focus, ShortBreakMinutes = shortBreak, LongBreakMinutes = longBreak,
            Rounds = rounds, DailyGoal = goal, AutoStartBreaks = AutoBreak.IsChecked == true,
            AutoStartFocus = AutoFocus.IsChecked == true, ShowNotifications = NotifySetting.IsChecked == true,
            PlaySound = SoundSetting.IsChecked == true, CloseToTray = TraySetting.IsChecked == true,
            StayOnTop = TopSetting.IsChecked == true
        };
        Topmost = _data.Settings.StayOnTop;
        _timer.ReloadDurations();
        ShowFeedback(_timer.Current.HasStarted ? "已保存设置。新时长从下一段计时生效。" : "已保存设置。");
        Commit();
        RefreshData();
        RenderClock(DateTimeOffset.UtcNow);
    }

    private bool ReadNumber(TextBox input, string label, int maximum, out int value)
    {
        if (int.TryParse(input.Text, NumberStyles.None, Chinese, out value) && value >= 1 && value <= maximum)
            return true;
        input.Focus();
        input.SelectAll();
        ShowFeedback($"{label}请输入 1–{maximum} 之间的整数。");
        return false;
    }

    private void RestoreDefaults(object sender, RoutedEventArgs args)
    {
        LoadSettingsForm(new FocusSettings());
        ShowFeedback("已填入默认值。点击「保存设置」应用。");
    }

    private void OpenDataFolder(object sender, RoutedEventArgs args)
    {
        try
        {
            Directory.CreateDirectory(_store.DirectoryPath);
            Process.Start(new ProcessStartInfo(_store.DirectoryPath) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            ShowFeedback($"无法打开数据文件夹。{error.Message}", seconds: 18);
        }
    }

    private void ShowFocus(object? sender, RoutedEventArgs? args) => Navigate(FocusPage, NavFocus, "专注");
    private void ShowTasks(object? sender, RoutedEventArgs? args) => Navigate(TasksPage, NavTasks, "待办");
    private void ShowHistory(object? sender, RoutedEventArgs? args) => Navigate(HistoryPage, NavHistory, "记录");

    private void ShowSettings(object? sender, RoutedEventArgs? args)
    {
        if (SettingsPage.Visibility != Visibility.Visible)
            LoadSettingsForm(_data.Settings);
        Navigate(SettingsPage, NavSettings, "设置");
    }

    private void Navigate(FrameworkElement page, Button button, string title)
    {
        FocusPage.Visibility = page == FocusPage ? Visibility.Visible : Visibility.Collapsed;
        TasksPage.Visibility = page == TasksPage ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = page == HistoryPage ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        NavFocus.Tag = button == NavFocus ? "Selected" : null;
        NavTasks.Tag = button == NavTasks ? "Selected" : null;
        NavHistory.Tag = button == NavHistory ? "Selected" : null;
        NavSettings.Tag = button == NavSettings ? "Selected" : null;
        PageTitle.Text = title;
        PageScroll.ScrollToTop();
    }

    private void WindowKeyDown(object sender, KeyEventArgs args)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (args.Key)
            {
                case Key.D1: ShowFocus(sender, args); break;
                case Key.D2: ShowTasks(sender, args); break;
                case Key.D3: ShowHistory(sender, args); break;
                case Key.D4: ShowSettings(sender, args); break;
                default: return;
            }
            args.Handled = true;
        }
        else if (args.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None
                 && Keyboard.FocusedElement is not (TextBoxBase or ButtonBase or ComboBox))
        {
            ToggleTimer();
            args.Handled = true;
        }
    }

    private void ShowFeedback(string message, int seconds = 8)
    {
        if (_dirty && DateTimeOffset.UtcNow < _nextSaveAttempt)
            return;
        Feedback.Text = message;
        Feedback.Visibility = Visibility.Visible;
        _feedbackUntil = DateTimeOffset.UtcNow.AddSeconds(seconds);
    }

    private void Commit()
    {
        try
        {
            _store.Save(_data);
            if (_dirty)
                Feedback.Visibility = Visibility.Collapsed;
            _dirty = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _dirty = true;
            Feedback.Text = $"本地数据保存失败，应用会重试。{error.Message}";
            Feedback.Visibility = Visibility.Visible;
            _feedbackUntil = DateTimeOffset.MaxValue;
            _nextSaveAttempt = DateTimeOffset.UtcNow.AddSeconds(10);
        }
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _allowExit = true;
        Close();
    }

    private void WindowClosing(object? sender, CancelEventArgs args)
    {
        if (!_allowExit && _data.Settings.CloseToTray)
        {
            args.Cancel = true;
            Hide();
            if (!_trayExplained && _data.Settings.ShowNotifications)
            {
                _trayExplained = true;
                _tray.ShowBalloonTip(3200, "番茄时刻", "已隐藏到系统托盘。双击图标可打开窗口。", Forms.ToolTipIcon.Info);
            }
            return;
        }
        if (!_dirty)
            return;
        Commit();
        if (_dirty && MessageBox.Show(this, "本地数据仍无法保存。确认退出并放弃未保存的更改？",
            "番茄时刻", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            _allowExit = false;
            args.Cancel = true;
        }
    }

    protected override void OnClosed(EventArgs args)
    {
        _ticker.Stop();
        _tray.Dispose();
        _trayMenu.Dispose();
        _icon.Dispose();
        base.OnClosed(args);
        Application.Current.Shutdown();
    }
}
