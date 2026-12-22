using HmmReborn.Api.Contracts;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// The Ranqueada screen's season and schedule. Section "Ranked" of the config:
/// <code>
/// "Ranked": {
///   "SeasonId": 1, "SeasonStart": "2026-12-01T00:00:00-03:00", "SeasonEnd": "2027-03-01T00:00:00-03:00",
///   "TimeZone": "America/Sao_Paulo",
///   "Windows": [ { "Days": "Daily", "Open": "19:00", "Close": "23:00" }, { "Days": "Sat,Sun", "Open": "14:00", "Close": "18:00" } ],
///   "QueueEnabled": false
/// }
/// </code>
/// Days: "Daily", or days of the week (Sun, Mon, Tue, Wed, Thu, Fri, Sat). Open/Close: local time of TimeZone.
/// QueueEnabled: there is no ranked matchmaking yet, so the game keeps JOGAR off even inside a window.
/// </summary>
public class RankedOptions
{
    public const string Section = "Ranked";
    public long SeasonId { get; set; } = 1;
    public DateTimeOffset SeasonStart { get; set; } = new(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(-3));
    public DateTimeOffset SeasonEnd { get; set; } = new(2027, 3, 1, 0, 0, 0, TimeSpan.FromHours(-3));
    public string TimeZone { get; set; } = "America/Sao_Paulo";
    public List<RankedWindow>? Windows { get; set; }
    public bool QueueEnabled { get; set; }
}

public class RankedWindow
{
    public string Days { get; set; } = "Daily";
    public string Open { get; set; } = "19:00";
    public string Close { get; set; } = "23:00";
}

public static class RankedEndpoints
{
    private const int DaysAhead = 14;

    public static void Map(WebApplication app)
    {
        app.MapGet("/ranked/config", (IOptions<RankedOptions> o) => Results.Ok(Build(o.Value, DateTimeOffset.UtcNow)))
            .WithTags("Perfil").RequireAuthorization();
    }

    /// <summary>The season, and the queue periods (UTC) from today up to two weeks ahead.</summary>
    public static RankedConfigDto Build(RankedOptions o, DateTimeOffset now)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(o.TimeZone); }
        catch { tz = TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT"); }

        var windows = o.Windows is { Count: > 0 } w ? w : new List<RankedWindow> { new() };
        var periods = new List<RankedPeriodDto>();
        DateTime today = TimeZoneInfo.ConvertTime(now, tz).Date;
        for (int d = -1; d <= DaysAhead; d++)
        {
            DateTime day = today.AddDays(d);
            foreach (var win in windows)
            {
                if (!Matches(win.Days, day.DayOfWeek)) continue;
                if (!TimeSpan.TryParse(win.Open, out var open) || !TimeSpan.TryParse(win.Close, out var close)) continue;
                DateTime openLocal = day + open, closeLocal = day + close;
                if (closeLocal <= openLocal) closeLocal = closeLocal.AddDays(1); // crosses midnight
                var openUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(openLocal, DateTimeKind.Unspecified), tz);
                var closeUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(closeLocal, DateTimeKind.Unspecified), tz);
                if (closeUtc <= now.UtcDateTime) continue;
                periods.Add(new RankedPeriodDto(openUtc.ToString("o"), closeUtc.ToString("o")));
            }
        }
        periods.Sort((a, b) => string.CompareOrdinal(a.Open, b.Open));
        return new RankedConfigDto(o.SeasonId, o.SeasonStart.UtcDateTime.ToString("o"), o.SeasonEnd.UtcDateTime.ToString("o"),
            o.QueueEnabled, periods);
    }

    private static bool Matches(string days, DayOfWeek day)
    {
        if (string.IsNullOrWhiteSpace(days) || days.Trim().Equals("Daily", StringComparison.OrdinalIgnoreCase)) return true;
        string me = day.ToString()[..3];
        return days.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(x => x.Length >= 3 && x[..3].Equals(me, StringComparison.OrdinalIgnoreCase));
    }
}
