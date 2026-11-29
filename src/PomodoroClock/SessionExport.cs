using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PomodoroClock;

public static class SessionExport
{
    public static void Write(string path, IEnumerable<FocusSession> sessions)
    {
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.WriteLine("结束时间,专注分钟数,任务");
        foreach (var session in sessions)
        {
            writer.Write(session.EndedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            writer.Write(',');
            writer.Write(session.Minutes.ToString(CultureInfo.InvariantCulture));
            writer.Write(',');
            writer.WriteLine(CsvTitle(session.TaskTitle));
        }
    }

    private static string CsvTitle(string title)
    {
        var trimmed = title.AsSpan().TrimStart();
        if (!trimmed.IsEmpty && trimmed[0] is '=' or '+' or '-' or '@')
            title = "'" + title;
        return "\"" + title.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
