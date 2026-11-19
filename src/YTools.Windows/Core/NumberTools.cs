using System.Globalization;
using System.Text;

namespace YTools.Core;

/// <summary>
/// Integer base conversion for <c>0x</c>, <c>0b</c>, <c>0o</c> literals and <c>255 to hex</c>.
/// Mirrors <c>Sources/YToolsCore/NumberTools.swift</c>.
/// </summary>
public static class NumberBaseConverter
{
    public sealed record Line(string Title, string Label);

    private static readonly (string Keyword, int Base)[] BaseKeywords =
    [
        ("hex", 16), ("bin", 2), ("oct", 8), ("dec", 10),
        ("十六进制", 16), ("二进制", 2), ("八进制", 8), ("十进制", 10)
    ];

    private static readonly string[] Joiners = [" to ", " in ", " 转 ", "转"];

    public static IReadOnlyList<Line> Results(string rawQuery)
    {
        var query = rawQuery.Trim().ToLowerInvariant();
        if (query.Length == 0 || query.Length > 80)
        {
            return [];
        }

        var source = query;
        int? target = null;
        foreach (var (keyword, baseValue) in BaseKeywords)
        {
            foreach (var joiner in Joiners)
            {
                var suffix = joiner + keyword;
                if (source.EndsWith(suffix, StringComparison.Ordinal))
                {
                    source = source[..^suffix.Length].Trim();
                    target = baseValue;
                }
            }
        }

        if (Parse(source) is not { } value)
        {
            return [];
        }

        // A bare decimal number is only converted when a target base was asked for.
        if (target is null && value.Base == 10)
        {
            return [];
        }

        int[] bases = target is { } explicitTarget
            ? [explicitTarget]
            : new[] { 10, 16, 2, 8 }.Where(b => b != value.Base).ToArray();

        return bases.Select(b => new Line(Format(value.Number, b), Label(b))).ToList();
    }

    internal static (long Number, int Base)? Parse(string text)
    {
        var body = text.Replace("_", "", StringComparison.Ordinal);
        var negative = false;
        if (body.StartsWith('-'))
        {
            negative = true;
            body = body[1..];
        }

        int radix;
        if (body.StartsWith("0x", StringComparison.Ordinal))
        {
            radix = 16;
            body = body[2..];
        }
        else if (body.StartsWith("0b", StringComparison.Ordinal))
        {
            radix = 2;
            body = body[2..];
        }
        else if (body.StartsWith("0o", StringComparison.Ordinal))
        {
            radix = 8;
            body = body[2..];
        }
        else
        {
            radix = 10;
        }

        if (body.Length == 0 || body.Length > 64 || !TryParseUnsigned(body, radix, out var magnitude))
        {
            return null;
        }

        const ulong maxSigned = (ulong)long.MaxValue;
        if (negative)
        {
            if (magnitude > maxSigned + 1UL)
            {
                return null;
            }

            return (magnitude == maxSigned + 1UL ? long.MinValue : -(long)magnitude, radix);
        }

        if (magnitude > maxSigned)
        {
            return null;
        }

        return ((long)magnitude, radix);
    }

    internal static string Format(long value, int radix)
    {
        if (radix == 10)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        var prefix = radix switch
        {
            16 => "0x",
            2 => "0b",
            8 => "0o",
            _ => ""
        };
        var sign = value < 0 ? "-" : "";
        var magnitude = value == long.MinValue ? (ulong)long.MaxValue + 1UL : (ulong)Math.Abs(value);
        var digits = FormatUnsigned(magnitude, radix);
        if (radix == 2)
        {
            var pad = (4 - digits.Length % 4) % 4;
            var padded = new string('0', pad) + digits;
            var grouped = new StringBuilder(padded.Length + padded.Length / 4);
            for (var index = 0; index < padded.Length; index += 4)
            {
                if (index > 0)
                {
                    grouped.Append('_');
                }

                grouped.Append(padded, index, 4);
            }

            digits = grouped.ToString();
        }

        return sign + prefix + digits;
    }

    private static bool TryParseUnsigned(string digits, int radix, out ulong result)
    {
        result = 0;
        var rad = (ulong)radix;
        foreach (var ch in digits)
        {
            int digit;
            if (ch is >= '0' and <= '9')
            {
                digit = ch - '0';
            }
            else if (ch is >= 'a' and <= 'f')
            {
                digit = 10 + (ch - 'a');
            }
            else if (ch is >= 'A' and <= 'F')
            {
                digit = 10 + (ch - 'A');
            }
            else
            {
                return false;
            }

            if (digit >= radix)
            {
                return false;
            }

            var d = (ulong)digit;
            if (result > (ulong.MaxValue - d) / rad)
            {
                return false;
            }

            result = result * rad + d;
        }

        return true;
    }

    private static string FormatUnsigned(ulong value, int radix)
    {
        if (value == 0)
        {
            return "0";
        }

        const string alphabet = "0123456789ABCDEF";
        var buffer = new char[64];
        var position = buffer.Length;
        var rad = (ulong)radix;
        while (value > 0)
        {
            buffer[--position] = alphabet[(int)(value % rad)];
            value /= rad;
        }

        return new string(buffer, position, buffer.Length - position);
    }

    private static string Label(int radix) => radix switch
    {
        16 => "十六进制",
        2 => "二进制",
        8 => "八进制",
        _ => "十进制"
    };
}

/// <summary>
/// Percentage shorthands the expression calculator does not cover:
/// <c>200+15%</c>, <c>200-15%</c>, <c>20% of 300</c> and <c>300 的 20%</c>.
/// Mirrors <c>Sources/YToolsCore/NumberTools.swift</c>.
/// </summary>
public static class PercentCalculator
{
    public sealed record Result(double Value, string Explanation);

    public static Result? Evaluate(string rawQuery)
    {
        var query = rawQuery.Trim().ToLowerInvariant().Replace('％', '%');
        if (!query.Contains('%') || query.Length > 120)
        {
            return null;
        }

        var ofIndex = query.IndexOf(" of ", StringComparison.Ordinal);
        if (ofIndex >= 0)
        {
            return PercentOf(query[..ofIndex], query[(ofIndex + 4)..]);
        }

        var deIndex = query.IndexOf('的');
        if (deIndex >= 0)
        {
            return PercentOf(query[(deIndex + 1)..], query[..deIndex]);
        }

        if (!query.EndsWith('%'))
        {
            return null;
        }

        var body = query[..^1];
        var operatorIndex = body.LastIndexOfAny(['+', '-']);
        if (operatorIndex <= 0)
        {
            return null;
        }

        var baseText = body[..operatorIndex];
        var percentText = body[(operatorIndex + 1)..].Trim();
        if (!TryEvaluateExpression(baseText, out var baseValue)
            || !double.TryParse(percentText, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
        {
            return null;
        }

        var sign = body[operatorIndex] == '+' ? 1d : -1d;
        var value = baseValue * (1d + sign * percent / 100d);
        if (!double.IsFinite(value))
        {
            return null;
        }

        return new Result(
            value,
            $"{ExpressionCalculator.Format(baseValue)} {(sign > 0 ? "+" : "−")} {ExpressionCalculator.Format(percent)}%");
    }

    private static Result? PercentOf(string percentText, string baseText)
    {
        var trimmed = percentText.Trim();
        if (!trimmed.EndsWith('%'))
        {
            return null;
        }

        var numberText = trimmed[..^1].Trim();
        if (!double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
            || !TryEvaluateExpression(baseText, out var baseValue))
        {
            return null;
        }

        var value = baseValue * percent / 100d;
        if (!double.IsFinite(value))
        {
            return null;
        }

        return new Result(value, $"{ExpressionCalculator.Format(baseValue)} 的 {ExpressionCalculator.Format(percent)}%");
    }

    private static bool TryEvaluateExpression(string expression, out double value)
    {
        try
        {
            value = ExpressionCalculator.Evaluate(expression);
            return double.IsFinite(value);
        }
        catch
        {
            value = 0;
            return false;
        }
    }
}
