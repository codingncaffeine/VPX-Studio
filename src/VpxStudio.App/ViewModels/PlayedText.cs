using System.Globalization;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>Puts a table's play history into words.</summary>
public static class PlayedText
{
    /// <summary>"Last played 2 days ago · 1 h 5 min in total · 4 plays", or "Not played yet."</summary>
    public static string Long(TableStats stats, DateTimeOffset now)
    {
        var parts = new[]
        {
            stats.LastPlayed is { } last ? "Last played " + When(last, now) : null,
            stats.PlayTime is { } time ? Duration(time) + " in total" : null,
            stats.Plays switch { null or <= 0 => null, 1 => "1 play", var plays => $"{plays} plays" },
        }.Where(part => part is not null).ToList();
        return parts.Count > 0 ? string.Join(" · ", parts) : "Not played yet.";
    }

    /// <summary>For a card: "Played 2 days ago · 1 h 5 min", or nothing for a table not played yet.</summary>
    public static string Short(TableStats stats, DateTimeOffset now)
    {
        if (stats.LastPlayed is not { } last)
        {
            return "Not played yet";
        }

        return "Played " + When(last, now) + (stats.PlayTime is { } time ? " · " + Duration(time) : "");
    }

    public static string When(DateTimeOffset moment, DateTimeOffset now)
    {
        var local = moment.ToOffset(now.Offset);
        var days = (now.Date - local.Date).Days;
        if (now - moment < TimeSpan.FromMinutes(2) && now >= moment.AddMinutes(-2))
        {
            return "just now";
        }

        return days switch
        {
            <= 0 => "today at " + local.ToString("t", CultureInfo.CurrentCulture),
            1 => "yesterday",
            < 7 => $"{days} days ago",
            _ => "on " + local.ToString("MMM d, yyyy", CultureInfo.CurrentCulture),
        };
    }

    public static string Duration(TimeSpan time) => time switch
    {
        { TotalMinutes: < 1 } => "under a minute",
        { TotalHours: < 1 } => $"{(int)time.TotalMinutes} min",
        _ => time.Minutes == 0 ? $"{(int)time.TotalHours} h" : $"{(int)time.TotalHours} h {time.Minutes} min",
    };

}
