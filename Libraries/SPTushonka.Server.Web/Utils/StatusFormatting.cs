using System.Globalization;

namespace SPTarkov.Server.Web.Utils;

public static class StatusFormatting
{
    public static string FormatUptime(long seconds)
    {
        var uptime = TimeSpan.FromSeconds(Math.Max(0, seconds));

        if (uptime.TotalDays >= 1)
        {
            return $"{(int)uptime.TotalDays}d {uptime.Hours}h";
        }

        return uptime.TotalHours >= 1 ? $"{(int)uptime.TotalHours}h {uptime.Minutes}m" : $"{uptime.Minutes}m";
    }

    public static string FormatAgo(DateTime time)
    {
        var elapsed = DateTime.Now - time;

        if (elapsed.TotalMinutes < 1)
        {
            return "just now";
        }

        if (elapsed.TotalHours < 1)
        {
            return $"{(int)elapsed.TotalMinutes} min ago";
        }

        return elapsed.TotalDays < 1 ? $"{(int)elapsed.TotalHours} h ago" : time.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
    }
}
