using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PomodoroClock;

public enum Phase { Focus, ShortBreak, LongBreak }

public sealed class FocusSettings
{
    public int FocusMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public int Rounds { get; set; } = 4;
    public int DailyGoal { get; set; } = 8;
    public bool AutoStartBreaks { get; set; }
    public bool AutoStartFocus { get; set; }
    public bool PlaySound { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool StayOnTop { get; set; }

    public int MinutesFor(Phase phase) => phase switch
    {
        Phase.ShortBreak => ShortBreakMinutes,
        Phase.LongBreak => LongBreakMinutes,
        _ => FocusMinutes
    };
}

public sealed class FocusTask
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public bool Done { get; set; }
}

public sealed record FocusSession(DateTimeOffset EndedAt, int Minutes, Guid? TaskId, string TaskTitle);

public sealed class TimerState
{
    public Phase Phase { get; set; }
    public int CompletedRounds { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(25);
    public TimeSpan PausedRemaining { get; set; } = TimeSpan.FromMinutes(25);
    public DateTimeOffset? DueAt { get; set; }
    public bool HasStarted { get; set; }
    public Guid? TaskId { get; set; }
    public string TaskTitle { get; set; } = "";
}

public sealed class FocusData
{
    public FocusSettings Settings { get; set; } = new();
    public List<FocusTask> Tasks { get; set; } = [];
    public List<FocusSession> Sessions { get; set; } = [];
    public TimerState Timer { get; set; } = new();
    public Guid? SelectedTaskId { get; set; }

    [JsonIgnore]
    public FocusTask? SelectedTask => Tasks.Find(task => task.Id == SelectedTaskId && !task.Done);
}

public sealed class FocusStore(string directory)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private string DataPath => Path.Combine(directory, "data.json");
    private string BackupPath => DataPath + ".bak";
    public string DirectoryPath => directory;
    public string? LoadNotice { get; private set; }

    public FocusData Load()
    {
        if (Read(DataPath) is { } current)
            return current;

        if (Read(BackupPath) is { } backup)
        {
            PreserveUnreadableFile();
            LoadNotice = "已从最近一次备份恢复本地数据。";
            return backup;
        }

        if (File.Exists(DataPath) || File.Exists(BackupPath))
        {
            PreserveUnreadableFile();
            LoadNotice = "无法读取原有记录。原文件已保留，可从数据文件夹查看。";
        }
        return new FocusData();
    }

    public void Save(FocusData data)
    {
        Directory.CreateDirectory(directory);
        var temporary = DataPath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, data, JsonOptions);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(DataPath))
            File.Replace(temporary, DataPath, BackupPath);
        else
            File.Move(temporary, DataPath);
    }

    private static FocusData? Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<FocusData>(stream, JsonOptions);
            return data is { Settings: not null, Timer: not null, Tasks: not null, Sessions: not null }
                && data.Settings.FocusMinutes is >= 1 and <= 180
                && data.Settings.ShortBreakMinutes is >= 1 and <= 60
                && data.Settings.LongBreakMinutes is >= 1 and <= 120
                && data.Settings.Rounds is >= 1 and <= 12
                && data.Settings.DailyGoal is >= 1 and <= 40
                && data.Timer.Duration > TimeSpan.Zero
                && data.Timer.Duration <= TimeSpan.FromHours(3)
                && data.Timer.PausedRemaining >= TimeSpan.Zero
                && data.Timer.PausedRemaining <= data.Timer.Duration
                && Enum.IsDefined(data.Timer.Phase)
                && data.Timer.TaskTitle is not null
                && data.Tasks.All(task => task is { Title: not null })
                && data.Sessions.All(session => session is { TaskTitle: not null, Minutes: >= 1 and <= 180 })
                    ? data
                    : null;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    private void PreserveUnreadableFile()
    {
        if (File.Exists(DataPath))
            File.Move(DataPath, DataPath + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
    }
}
