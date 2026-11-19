using System.Globalization;

namespace YTools.Core;

public sealed record DateTimeLine(string Title, string Subtitle, string CopyText);

public enum TimestampUnit
{
    Automatic,
    Seconds,
    Milliseconds
}

/// <summary>
/// Offline timestamp conversion, date arithmetic and world clock.
/// Mirrors <c>Sources/YToolsCore/DateTimeTools.swift</c>.
/// </summary>
public sealed class DateTimeTools
{
    public static readonly IReadOnlyList<string> DefaultWorldClockZones =
    [
        "Asia/Shanghai", "America/New_York", "Europe/London", "America/Los_Angeles"
    ];

    private static readonly string[] WeekdayNames = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];

    public DateTimeOffset Now { get; }
    public TimeZoneInfo LocalTimeZone { get; }
    public TimestampUnit TimestampUnit { get; }
    public IReadOnlyList<string> WorldClockZones { get; }

    public DateTimeTools(
        DateTimeOffset? now = null,
        TimeZoneInfo? localTimeZone = null,
        TimestampUnit timestampUnit = TimestampUnit.Automatic,
        IReadOnlyList<string>? worldClockZones = null)
    {
        Now = now ?? DateTimeOffset.UtcNow;
        LocalTimeZone = localTimeZone ?? TimeZoneInfo.Local;
        TimestampUnit = timestampUnit;
        WorldClockZones = worldClockZones ?? DefaultWorldClockZones;
    }

    public IReadOnlyList<DateTimeLine> Results(string rawQuery)
    {
        var query = rawQuery.Trim();
        if (query.Length == 0 || query.Length > 80)
        {
            return [];
        }

        var lowered = query.ToLowerInvariant();
        if (lowered is "now" or "ts" or "timestamp" or "时间戳" or "现在")
        {
            return CurrentTimestamp();
        }

        if (ParseTimestamp(lowered) is { } instant)
        {
            return DescribeTimestamp(instant);
        }

        if (WorldClock(lowered) is { } clock)
        {
            return clock;
        }

        return DateArithmetic(lowered);
    }

    private IReadOnlyList<DateTimeLine> CurrentTimestamp()
    {
        var seconds = Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var milliseconds = Now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var iso = FormatIso8601(Now);
        return
        [
            new DateTimeLine(seconds, "当前 Unix 时间戳（秒）", seconds),
            new DateTimeLine(milliseconds, "当前 Unix 时间戳（毫秒）", milliseconds),
            new DateTimeLine(iso, "当前 ISO 8601（UTC）", iso)
        ];
    }

    internal DateTimeOffset? ParseTimestamp(string query)
    {
        var digits = query;
        foreach (var prefix in new[] { "ts ", "时间戳 " })
        {
            if (digits.StartsWith(prefix, StringComparison.Ordinal))
            {
                digits = digits[prefix.Length..].Trim();
                break;
            }
        }

        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)
            || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        bool useMilliseconds;
        switch (TimestampUnit)
        {
            case TimestampUnit.Seconds:
                useMilliseconds = false;
                break;
            case TimestampUnit.Milliseconds:
                useMilliseconds = true;
                break;
            default:
                if (digits.Length is >= 9 and <= 10)
                {
                    useMilliseconds = false;
                }
                else if (digits.Length is >= 12 and <= 13)
                {
                    useMilliseconds = true;
                }
                else
                {
                    return null;
                }

                break;
        }

        var seconds = useMilliseconds ? value / 1_000d : value;
        if (seconds >= 253_402_300_800d)
        {
            return null;
        }

        return useMilliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds(value)
            : DateTimeOffset.FromUnixTimeSeconds(value);
    }

    private IReadOnlyList<DateTimeLine> DescribeTimestamp(DateTimeOffset instant)
    {
        var local = Format(instant, LocalTimeZone);
        var iso = FormatIso8601(instant);
        return
        [
            new DateTimeLine(local, $"本地时间 · {Relative(instant, Now)}", local),
            new DateTimeLine(iso, "ISO 8601（UTC）", iso)
        ];
    }

    private IReadOnlyList<DateTimeLine>? WorldClock(string query)
    {
        if (query is "time" or "clock" or "时间" or "世界时间" or "时区")
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lines = new List<DateTimeLine>();
            if (seen.Add(LocalTimeZone.Id) && LineForZone(LocalTimeZone, WorldCity.DisplayName(LocalTimeZone.Id), isLocal: true) is { } localLine)
            {
                lines.Add(localLine);
            }

            foreach (var zoneId in WorldClockZones)
            {
                if (TryFindZone(zoneId, out var zone) && seen.Add(zone.Id) && LineForZone(zone, WorldCity.DisplayName(zoneId), isLocal: zone.Id == LocalTimeZone.Id) is { } line)
                {
                    lines.Add(line);
                }
            }

            return lines;
        }

        string city;
        if (new[] { "time ", "时间 ", "clock " }.FirstOrDefault(prefix => query.StartsWith(prefix, StringComparison.Ordinal)) is { } matchedPrefix)
        {
            city = query[matchedPrefix.Length..];
        }
        else if (query.EndsWith("时间", StringComparison.Ordinal) && query.Length > 2)
        {
            city = query[..^2];
        }
        else
        {
            return null;
        }

        var matches = WorldCity.Search(city.Trim());
        if (matches.Count == 0)
        {
            return null;
        }

        var results = new List<DateTimeLine>();
        foreach (var match in matches.Take(5))
        {
            if (TryFindZone(match.ZoneIdentifier, out var zone)
                && LineForZone(zone, match.Name, isLocal: zone.Id == LocalTimeZone.Id) is { } line)
            {
                results.Add(line);
            }
        }

        return results;
    }

    private DateTimeLine? LineForZone(TimeZoneInfo zone, string label, bool isLocal)
    {
        var converted = TimeZoneInfo.ConvertTime(Now, zone);
        var localNow = TimeZoneInfo.ConvertTime(Now, LocalTimeZone);
        var time = converted.ToString("HH:mm", CultureInfo.InvariantCulture);
        var offsetHours = (zone.GetUtcOffset(Now) - LocalTimeZone.GetUtcOffset(Now)).TotalHours;
        var difference = offsetHours == 0
            ? "与本地相同"
            : $"{(offsetHours > 0 ? "+" : "")}{Trimmed(offsetHours)} 小时";
        var dayDelta = (converted.Date - localNow.Date).Days;
        var day = dayDelta == 0 ? "今天" : dayDelta > 0 ? "明天" : "昨天";
        var localSuffix = isLocal ? " · 本地" : "";
        var fullText = Format(Now, zone);
        return new DateTimeLine(
            $"{time}  {label}",
            $"{converted.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {day} · {UtcOffset(zone, Now)} · {difference}{localSuffix}",
            fullText);
    }

    private IReadOnlyList<DateTimeLine> DateArithmetic(string query)
    {
        var compact = query.Replace(" ", "", StringComparison.Ordinal);
        if (compact.Length == 0)
        {
            return [];
        }

        int? splitIndex = null;
        for (var i = 1; i < compact.Length; i++)
        {
            if (compact[i] is '+' or '-' && ParseDate(compact[..i]) is not null)
            {
                splitIndex = i;
            }
        }

        if (splitIndex is not { } idx)
        {
            return ParseDate(compact) is { } single ? DescribeDate(single, query) : [];
        }

        var leftText = compact[..idx];
        var rightText = compact[(idx + 1)..];
        var sign = compact[idx] == '+' ? 1 : -1;
        if (ParseDate(leftText) is not { } left)
        {
            return [];
        }

        if (ParseDate(rightText) is { } right)
        {
            if (sign >= 0)
            {
                return [];
            }

            var days = (left.Date - right.Date).Days;
            var weeks = Trimmed(days / 7d);
            return
            [
                new DateTimeLine(
                    $"{days} 天",
                    $"{left.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} 与 {right.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} 相差 · 约 {weeks} 周",
                    days.ToString(CultureInfo.InvariantCulture))
            ];
        }

        if (ParseOffset(rightText) is not { } offset)
        {
            return [];
        }

        var result = AddOffset(left, offset.Unit, sign * offset.Amount);
        return result is { } computed ? DescribeDate(computed, query) : [];
    }

    private IReadOnlyList<DateTimeLine> DescribeDate(DateTime localDateTime, string expression)
    {
        var hasTime = localDateTime.TimeOfDay != TimeSpan.Zero;
        var text = localDateTime.ToString(hasTime ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var localToday = TimeZoneInfo.ConvertTime(Now, LocalTimeZone).Date;
        var days = (localDateTime.Date - localToday).Days;
        var distance = days == 0 ? "今天" : days > 0 ? $"{days} 天后" : $"{-days} 天前";
        var weekday = WeekdayNames[(int)localDateTime.DayOfWeek];
        var week = ISOWeek.GetWeekOfYear(localDateTime);
        return
        [
            new DateTimeLine($"{text} {weekday}", $"{distance} · 第 {week} 周 · {expression}", text)
        ];
    }

    private DateTime? ParseDate(string text)
    {
        var localNow = TimeZoneInfo.ConvertTime(Now, LocalTimeZone).DateTime;
        switch (text)
        {
            case "today" or "今天" or "今日": return localNow.Date;
            case "now" or "现在": return localNow;
            case "tomorrow" or "明天": return localNow.Date.AddDays(1);
            case "yesterday" or "昨天": return localNow.Date.AddDays(-1);
        }

        var parts = text.Split(['-', '/', '.'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3 && parts[0].Length == 4
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            && year is >= 1 and <= 9999 && month is >= 1 and <= 12
            && day >= 1 && day <= DateTime.DaysInMonth(year, month))
        {
            return new DateTime(year, month, day);
        }

        return null;
    }

    private enum OffsetUnit { Day, Week, Month, Year, Hour, Minute }

    private static (OffsetUnit Unit, int Amount)? ParseOffset(string text)
    {
        var digitCount = 0;
        while (digitCount < text.Length && char.IsAsciiDigit(text[digitCount]))
        {
            digitCount++;
        }

        if (digitCount == 0 || digitCount > 6
            || !int.TryParse(text[..digitCount], NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            return null;
        }

        OffsetUnit? unit = text[digitCount..] switch
        {
            "d" or "day" or "days" or "天" or "日" => OffsetUnit.Day,
            "w" or "week" or "weeks" or "周" or "星期" or "个星期" => OffsetUnit.Week,
            "m" or "mo" or "month" or "months" or "月" or "个月" => OffsetUnit.Month,
            "y" or "year" or "years" or "年" => OffsetUnit.Year,
            "h" or "hour" or "hours" or "小时" or "个小时" => OffsetUnit.Hour,
            "min" or "minute" or "minutes" or "分钟" => OffsetUnit.Minute,
            _ => null
        };
        return unit is { } resolved ? (resolved, amount) : null;
    }

    private static DateTime? AddOffset(DateTime value, OffsetUnit unit, int amount)
    {
        try
        {
            return unit switch
            {
                OffsetUnit.Day => value.AddDays(amount),
                OffsetUnit.Week => value.AddDays(amount * 7),
                OffsetUnit.Month => value.AddMonths(amount),
                OffsetUnit.Year => value.AddYears(amount),
                OffsetUnit.Hour => value.AddHours(amount),
                OffsetUnit.Minute => value.AddMinutes(amount),
                _ => null
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static bool TryFindZone(string identifier, out TimeZoneInfo zone)
    {
        if (string.Equals(identifier, "UTC", StringComparison.OrdinalIgnoreCase))
        {
            zone = TimeZoneInfo.Utc;
            return true;
        }

        if (TimeZoneInfo.TryFindSystemTimeZoneById(identifier, out var direct))
        {
            zone = direct;
            return true;
        }

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(identifier, out var windowsId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out var mapped))
        {
            zone = mapped;
            return true;
        }

        zone = TimeZoneInfo.Utc;
        return false;
    }

    private static string Format(DateTimeOffset instant, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(instant, zone);
        return local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    internal static string FormatIso8601(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    internal static string UtcOffset(TimeZoneInfo zone, DateTimeOffset at)
    {
        var offset = zone.GetUtcOffset(at);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return abs.Minutes == 0
            ? $"UTC{sign}{(int)abs.TotalHours}"
            : string.Create(CultureInfo.InvariantCulture, $"UTC{sign}{(int)abs.TotalHours}:{abs.Minutes:D2}");
    }

    internal static string Trimmed(double value) =>
        Math.Round(value) == value
            ? ((int)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("F1", CultureInfo.InvariantCulture);

    internal static string Relative(DateTimeOffset instant, DateTimeOffset now)
    {
        var seconds = (instant - now).TotalSeconds;
        var magnitude = Math.Abs(seconds);
        var suffix = seconds >= 0 ? "后" : "前";
        return magnitude switch
        {
            < 60 => "刚刚",
            < 3_600 => $"{(int)(magnitude / 60)} 分钟{suffix}",
            < 86_400 => $"{(int)(magnitude / 3_600)} 小时{suffix}",
            < 86_400 * 365 => $"{(int)(magnitude / 86_400)} 天{suffix}",
            _ => $"{Trimmed(Math.Round(magnitude / (86_400 * 365.2425) * 10) / 10)} 年{suffix}"
        };
    }
}

public sealed record WorldCity(string Name, IReadOnlyList<string> Aliases, string ZoneIdentifier)
{
    public static IReadOnlyList<WorldCity> Search(string query)
    {
        var needle = query.ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
        if (needle.Length == 0)
        {
            return [];
        }

        var exact = All.Where(city => city.Aliases.Contains(needle, StringComparer.Ordinal) || city.Name == needle).ToList();
        if (exact.Count > 0)
        {
            return exact;
        }

        return All.Where(city =>
            city.Name.StartsWith(needle, StringComparison.Ordinal)
            || city.Aliases.Any(alias => alias.StartsWith(needle, StringComparison.Ordinal))).ToList();
    }

    public static string DisplayName(string zoneIdentifier)
    {
        var match = All.FirstOrDefault(city => string.Equals(city.ZoneIdentifier, zoneIdentifier, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return match.Name;
        }

        var parts = zoneIdentifier.Split('/');
        return parts.Length > 1 ? parts[^1].Replace('_', ' ') : zoneIdentifier;
    }

    public static readonly IReadOnlyList<WorldCity> All =
    [
        new("北京", ["beijing", "peking", "china", "中国"], "Asia/Shanghai"),
        new("上海", ["shanghai"], "Asia/Shanghai"),
        new("香港", ["hongkong", "hk"], "Asia/Hong_Kong"),
        new("台北", ["taipei", "台湾"], "Asia/Taipei"),
        new("首尔", ["seoul", "韩国", "korea"], "Asia/Seoul"),
        new("东京", ["tokyo", "日本", "japan"], "Asia/Tokyo"),
        new("新加坡", ["singapore", "sg"], "Asia/Singapore"),
        new("吉隆坡", ["kualalumpur", "马来西亚"], "Asia/Kuala_Lumpur"),
        new("曼谷", ["bangkok", "泰国"], "Asia/Bangkok"),
        new("胡志明市", ["hochiminh", "saigon", "越南", "河内", "hanoi"], "Asia/Ho_Chi_Minh"),
        new("雅加达", ["jakarta", "印尼"], "Asia/Jakarta"),
        new("马尼拉", ["manila", "菲律宾"], "Asia/Manila"),
        new("新德里", ["newdelhi", "delhi", "india", "印度", "孟买", "mumbai"], "Asia/Kolkata"),
        new("迪拜", ["dubai", "阿联酋"], "Asia/Dubai"),
        new("莫斯科", ["moscow", "俄罗斯"], "Europe/Moscow"),
        new("伊斯坦布尔", ["istanbul", "土耳其"], "Europe/Istanbul"),
        new("柏林", ["berlin", "德国", "germany"], "Europe/Berlin"),
        new("巴黎", ["paris", "法国", "france"], "Europe/Paris"),
        new("伦敦", ["london", "英国", "uk"], "Europe/London"),
        new("马德里", ["madrid", "西班牙"], "Europe/Madrid"),
        new("罗马", ["rome", "意大利"], "Europe/Rome"),
        new("阿姆斯特丹", ["amsterdam", "荷兰"], "Europe/Amsterdam"),
        new("苏黎世", ["zurich", "瑞士"], "Europe/Zurich"),
        new("斯德哥尔摩", ["stockholm", "瑞典"], "Europe/Stockholm"),
        new("开罗", ["cairo", "埃及"], "Africa/Cairo"),
        new("约翰内斯堡", ["johannesburg", "南非"], "Africa/Johannesburg"),
        new("纽约", ["newyork", "ny", "nyc", "华盛顿", "washington", "波士顿", "boston"], "America/New_York"),
        new("多伦多", ["toronto"], "America/Toronto"),
        new("芝加哥", ["chicago"], "America/Chicago"),
        new("丹佛", ["denver"], "America/Denver"),
        new("洛杉矶", ["losangeles", "la", "旧金山", "sanfrancisco", "sf", "西雅图", "seattle", "硅谷"], "America/Los_Angeles"),
        new("温哥华", ["vancouver"], "America/Vancouver"),
        new("墨西哥城", ["mexicocity", "墨西哥"], "America/Mexico_City"),
        new("圣保罗", ["saopaulo", "巴西"], "America/Sao_Paulo"),
        new("布宜诺斯艾利斯", ["buenosaires", "阿根廷"], "America/Argentina/Buenos_Aires"),
        new("悉尼", ["sydney", "澳大利亚", "australia"], "Australia/Sydney"),
        new("墨尔本", ["melbourne"], "Australia/Melbourne"),
        new("奥克兰", ["auckland", "新西兰"], "Pacific/Auckland"),
        new("檀香山", ["honolulu", "夏威夷", "hawaii"], "Pacific/Honolulu"),
        new("UTC", ["utc", "gmt", "协调世界时"], "UTC")
    ];
}
