namespace YTools.Core;

/// <summary>
/// Heuristics for clipboard text that should not linger in history: one-time
/// codes, API keys and long random tokens. Mirrors
/// <c>Sources/YToolsCore/SensitiveTextDetector.swift</c>.
/// </summary>
public static class SensitiveTextDetector
{
    private static readonly string[] KnownPrefixes =
    [
        "sk-", "sk_live_", "sk_test_", "rk_live_", "pk_live_", "ghp_", "gho_", "ghu_", "ghs_", "github_pat_",
        "glpat-", "xoxb-", "xoxp-", "AKIA", "ASIA", "AIza", "ya29.", "eyJ"
    ];

    public static bool LooksSensitive(string text)
    {
        var value = text.Trim();
        if (value.Length == 0 || value.Length > 4_096 || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (IsOneTimeCode(value))
        {
            return true;
        }

        if (value.Length >= 16 && KnownPrefixes.Any(prefix => value.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return true;
        }

        return IsRandomToken(value);
    }

    /// <summary>4–8 digit codes, optionally split with a hyphen (e.g. 123-456).</summary>
    internal static bool IsOneTimeCode(string value)
    {
        var digits = value.Replace("-", "", StringComparison.Ordinal);
        if (digits.Length is < 4 or > 8 || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        return digits.Length >= 6 || value.Contains('-');
    }

    /// <summary>At least 24 ASCII characters mixing lowercase, uppercase and digits with high variety.</summary>
    internal static bool IsRandomToken(string value)
    {
        if (value.Length < 24 || !value.All(ch => char.IsAscii(ch) && !char.IsWhiteSpace(ch)))
        {
            return false;
        }

        if (value.StartsWith("http://", StringComparison.Ordinal)
            || value.StartsWith("https://", StringComparison.Ordinal)
            || (value.Contains('/') && value.Contains('.')))
        {
            return false;
        }

        var classes = 0;
        if (value.Any(char.IsAsciiLetterLower)) { classes++; }
        if (value.Any(char.IsAsciiLetterUpper)) { classes++; }
        if (value.Any(char.IsAsciiDigit)) { classes++; }
        if (classes < 3)
        {
            return false;
        }

        var distinct = new HashSet<char>(value).Count;
        return (double)distinct / value.Length > 0.35;
    }
}
