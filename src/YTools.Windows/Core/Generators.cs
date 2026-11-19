using System.Globalization;
using System.Security.Cryptography;

namespace YTools.Core;

/// <summary>
/// Random secrets for <c>pwd</c> / <c>uuid</c> and color literal parsing.
/// Mirrors <c>Sources/YToolsCore/Generators.swift</c>.
/// </summary>
public static class PasswordGenerator
{
    public const int MinimumLength = 8;
    public const int MaximumLength = 64;

    private static readonly char[] Lowercase = "abcdefghijkmnopqrstuvwxyz".ToCharArray();
    private static readonly char[] Uppercase = "ABCDEFGHJKLMNPQRSTUVWXYZ".ToCharArray();
    private static readonly char[] Digits = "23456789".ToCharArray();
    private static readonly char[] Symbols = "!@#$%^&*-_=+?".ToCharArray();

    private static readonly string[] Keywords = ["pwd", "password", "密码", "生成密码"];

    /// <summary>
    /// Every password contains at least one character from each enabled class
    /// and avoids look-alike characters (0/O, 1/l/I). Uses the system CSPRNG.
    /// </summary>
    public static string Generate(int length, bool includeSymbols, Func<int, int>? nextInt = null)
    {
        var bounded = Math.Clamp(length, MinimumLength, MaximumLength);
        var rng = nextInt ?? (maxExclusive => RandomNumberGenerator.GetInt32(maxExclusive));
        var classes = includeSymbols
            ? new[] { Lowercase, Uppercase, Digits, Symbols }
            : new[] { Lowercase, Uppercase, Digits };
        var all = classes.SelectMany(group => group).ToArray();

        var characters = new char[bounded];
        var index = 0;
        foreach (var group in classes)
        {
            characters[index++] = group[rng(group.Length)];
        }

        while (index < bounded)
        {
            characters[index++] = all[rng(all.Length)];
        }

        // Fisher-Yates shuffle.
        for (var i = bounded - 1; i > 0; i--)
        {
            var j = rng(i + 1);
            (characters[i], characters[j]) = (characters[j], characters[i]);
        }

        return new string(characters);
    }

    /// <summary>Accepts <c>pwd</c>, <c>pwd 24</c>, <c>password 32</c>, <c>密码 16</c>.</summary>
    public static int? Parse(string rawQuery, int defaultLength = 20)
    {
        var parts = rawQuery.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !Keywords.Contains(parts[0], StringComparer.Ordinal))
        {
            return null;
        }

        if (parts.Length == 1)
        {
            return Math.Clamp(defaultLength, MinimumLength, MaximumLength);
        }

        if (parts.Length == 2
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var length)
            && length is >= MinimumLength and <= MaximumLength)
        {
            return length;
        }

        return null;
    }
}

public static class UuidGenerator
{
    public static bool Matches(string rawQuery)
    {
        var trimmed = rawQuery.Trim().ToLowerInvariant();
        return trimmed is "uuid" or "guid";
    }

    public static string Generate(bool uppercase = false)
    {
        var value = Guid.NewGuid().ToString("D");
        return uppercase ? value.ToUpperInvariant() : value;
    }
}

/// <summary>Color literals: <c>#RGB</c>, <c>#RRGGBB</c>, <c>rgb(r, g, b)</c>, <c>hsl(h, s%, l%)</c>.</summary>
public readonly record struct ColorValue
{
    public int Red { get; }
    public int Green { get; }
    public int Blue { get; }

    public ColorValue(int red, int green, int blue)
    {
        Red = Math.Clamp(red, 0, 255);
        Green = Math.Clamp(green, 0, 255);
        Blue = Math.Clamp(blue, 0, 255);
    }

    public string Hex => string.Create(CultureInfo.InvariantCulture, $"#{Red:X2}{Green:X2}{Blue:X2}");
    public string Rgb => string.Create(CultureInfo.InvariantCulture, $"rgb({Red}, {Green}, {Blue})");

    public string Hsl
    {
        get
        {
            var r = Red / 255d;
            var g = Green / 255d;
            var b = Blue / 255d;
            var maximum = Math.Max(r, Math.Max(g, b));
            var minimum = Math.Min(r, Math.Min(g, b));
            var lightness = (maximum + minimum) / 2d;
            var hue = 0d;
            var saturation = 0d;
            var delta = maximum - minimum;
            if (delta > 0)
            {
                saturation = delta / (1d - Math.Abs(2d * lightness - 1d));
                if (maximum == r)
                {
                    hue = 60d * (((g - b) / delta) % 6d);
                }
                else if (maximum == g)
                {
                    hue = 60d * ((b - r) / delta + 2d);
                }
                else
                {
                    hue = 60d * ((r - g) / delta + 4d);
                }

                if (hue < 0)
                {
                    hue += 360d;
                }
            }

            var h = (int)Math.Round(hue, MidpointRounding.AwayFromZero);
            var s = (int)Math.Round(saturation * 100d, MidpointRounding.AwayFromZero);
            var l = (int)Math.Round(lightness * 100d, MidpointRounding.AwayFromZero);
            return string.Create(CultureInfo.InvariantCulture, $"hsl({h}, {s}%, {l}%)");
        }
    }

    public static ColorValue? Parse(string rawQuery)
    {
        var query = rawQuery.Trim().ToLowerInvariant();
        if (query.StartsWith('#'))
        {
            var digits = query[1..];
            if (!digits.All(IsHexDigit))
            {
                return null;
            }

            var expanded = digits.Length switch
            {
                3 => string.Concat(digits[0], digits[0], digits[1], digits[1], digits[2], digits[2]),
                6 => digits,
                _ => null
            };
            if (expanded is null || !int.TryParse(expanded, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            {
                return null;
            }

            return new ColorValue((value >> 16) & 0xFF, (value >> 8) & 0xFF, value & 0xFF);
        }

        if (FunctionArguments(query, "rgb") is { Length: 3 } rgbArgs)
        {
            if (int.TryParse(rgbArgs[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var r)
                && int.TryParse(rgbArgs[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)
                && int.TryParse(rgbArgs[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var b)
                && r is >= 0 and <= 255 && g is >= 0 and <= 255 && b is >= 0 and <= 255)
            {
                return new ColorValue(r, g, b);
            }

            return null;
        }

        if (FunctionArguments(query, "hsl") is { Length: 3 } hslArgs
            && double.TryParse(hslArgs[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var hue)
            && double.TryParse(hslArgs[1].Replace("%", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var sat)
            && double.TryParse(hslArgs[2].Replace("%", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var light)
            && hue is >= 0 and <= 360 && sat is >= 0 and <= 100 && light is >= 0 and <= 100)
        {
            return FromHsl(hue, sat / 100d, light / 100d);
        }

        return null;
    }

    private static bool IsHexDigit(char ch) => ch is (>= '0' and <= '9') or (>= 'a' and <= 'f');

    private static string[]? FunctionArguments(string query, string name)
    {
        if (!query.StartsWith(name + "(", StringComparison.Ordinal) || !query.EndsWith(')'))
        {
            return null;
        }

        var inner = query[(name.Length + 1)..^1];
        return inner.Split(',').Select(part => part.Trim()).ToArray();
    }

    private static ColorValue FromHsl(double hue, double saturation, double lightness)
    {
        var chroma = (1d - Math.Abs(2d * lightness - 1d)) * saturation;
        var segment = hue / 60d;
        var x = chroma * (1d - Math.Abs(segment % 2d - 1d));
        (double r, double g, double b) = segment switch
        {
            < 1d => (chroma, x, 0d),
            < 2d => (x, chroma, 0d),
            < 3d => (0d, chroma, x),
            < 4d => (0d, x, chroma),
            < 5d => (x, 0d, chroma),
            _ => (chroma, 0d, x)
        };
        var m = lightness - chroma / 2d;
        return new ColorValue(
            (int)Math.Round((r + m) * 255d, MidpointRounding.AwayFromZero),
            (int)Math.Round((g + m) * 255d, MidpointRounding.AwayFromZero),
            (int)Math.Round((b + m) * 255d, MidpointRounding.AwayFromZero));
    }
}
