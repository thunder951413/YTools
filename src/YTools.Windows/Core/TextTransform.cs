using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace YTools.Core;

/// <summary>
/// Offline text conversions offered by the <c>tx</c> launcher keyword.
/// Mirrors <c>Sources/YToolsCore/TextTransform.swift</c>.
/// </summary>
public enum TextTransformKind
{
    Uppercase,
    Lowercase,
    TitleCase,
    CamelCase,
    SnakeCase,
    KebabCase,
    TrimWhitespace,
    RemoveBlankLines,
    SortLines,
    UniqueLines,
    ReverseLines,
    JsonPretty,
    JsonMinify,
    Base64Encode,
    Base64Decode,
    UrlEncode,
    UrlDecode,
    HtmlEscape,
    HtmlUnescape,
    Md5,
    Sha1,
    Sha256
}

public static class TextTransform
{
    public const int MaximumInputLength = 200_000;

    public static IReadOnlyList<TextTransformKind> All { get; } = Enum.GetValues<TextTransformKind>();

    private static readonly (string Character, string Entity)[] HtmlEntities =
    [
        ("&", "&amp;"), ("<", "&lt;"), (">", "&gt;"), ("\"", "&quot;"), ("'", "&#39;")
    ];

    public static string Title(this TextTransformKind kind) => kind switch
    {
        TextTransformKind.Uppercase => "全部大写",
        TextTransformKind.Lowercase => "全部小写",
        TextTransformKind.TitleCase => "首字母大写",
        TextTransformKind.CamelCase => "驼峰命名",
        TextTransformKind.SnakeCase => "蛇形命名",
        TextTransformKind.KebabCase => "短横线命名",
        TextTransformKind.TrimWhitespace => "去除首尾空白",
        TextTransformKind.RemoveBlankLines => "删除空行",
        TextTransformKind.SortLines => "按行排序",
        TextTransformKind.UniqueLines => "按行去重",
        TextTransformKind.ReverseLines => "行顺序反转",
        TextTransformKind.JsonPretty => "JSON 格式化",
        TextTransformKind.JsonMinify => "JSON 压缩",
        TextTransformKind.Base64Encode => "Base64 编码",
        TextTransformKind.Base64Decode => "Base64 解码",
        TextTransformKind.UrlEncode => "URL 编码",
        TextTransformKind.UrlDecode => "URL 解码",
        TextTransformKind.HtmlEscape => "HTML 转义",
        TextTransformKind.HtmlUnescape => "HTML 反转义",
        TextTransformKind.Md5 => "MD5",
        TextTransformKind.Sha1 => "SHA-1",
        TextTransformKind.Sha256 => "SHA-256",
        _ => kind.ToString()
    };

    public static IReadOnlyList<string> Keywords(this TextTransformKind kind) => kind switch
    {
        TextTransformKind.Uppercase => ["upper", "大写"],
        TextTransformKind.Lowercase => ["lower", "小写"],
        TextTransformKind.TitleCase => ["title", "首字母"],
        TextTransformKind.CamelCase => ["camel", "驼峰"],
        TextTransformKind.SnakeCase => ["snake", "蛇形"],
        TextTransformKind.KebabCase => ["kebab", "短横线"],
        TextTransformKind.TrimWhitespace => ["trim", "去空白"],
        TextTransformKind.RemoveBlankLines => ["noblank", "删空行"],
        TextTransformKind.SortLines => ["sort", "排序"],
        TextTransformKind.UniqueLines => ["uniq", "unique", "去重"],
        TextTransformKind.ReverseLines => ["reverse", "反转"],
        TextTransformKind.JsonPretty => ["json", "格式化"],
        TextTransformKind.JsonMinify => ["minify", "压缩"],
        TextTransformKind.Base64Encode => ["b64", "base64"],
        TextTransformKind.Base64Decode => ["unb64", "b64d"],
        TextTransformKind.UrlEncode => ["url", "urlencode"],
        TextTransformKind.UrlDecode => ["unurl", "urldecode"],
        TextTransformKind.HtmlEscape => ["html", "escape"],
        TextTransformKind.HtmlUnescape => ["unhtml", "unescape"],
        TextTransformKind.Md5 => ["md5"],
        TextTransformKind.Sha1 => ["sha1"],
        TextTransformKind.Sha256 => ["sha256", "sha", "hash", "哈希"],
        _ => []
    };

    public static TextTransformKind? Matching(string keyword)
    {
        var lowered = keyword.ToLowerInvariant();
        foreach (var kind in All)
        {
            if (kind.Keywords().Contains(lowered, StringComparer.Ordinal))
            {
                return kind;
            }
        }

        return null;
    }

    public static string? Apply(this TextTransformKind kind, string input)
    {
        if (string.IsNullOrEmpty(input) || Encoding.UTF8.GetByteCount(input) > MaximumInputLength)
        {
            return null;
        }

        var output = kind switch
        {
            TextTransformKind.Uppercase => input.ToUpperInvariant(),
            TextTransformKind.Lowercase => input.ToLowerInvariant(),
            TextTransformKind.TitleCase => TitleCased(input),
            TextTransformKind.CamelCase => JoinWords(input, WordStyle.Camel),
            TextTransformKind.SnakeCase => JoinWords(input, WordStyle.Snake),
            TextTransformKind.KebabCase => JoinWords(input, WordStyle.Kebab),
            TextTransformKind.TrimWhitespace => string.Join('\n', Lines(input).Select(line => line.Trim(' ', '\t'))).Trim(),
            TextTransformKind.RemoveBlankLines => string.Join('\n', Lines(input).Where(line => !string.IsNullOrWhiteSpace(line))),
            TextTransformKind.SortLines => string.Join('\n', Lines(input).OrderBy(line => line, NumericStringComparer.Instance)),
            TextTransformKind.UniqueLines => UniqueLines(input),
            TextTransformKind.ReverseLines => string.Join('\n', Enumerable.Reverse(Lines(input))),
            TextTransformKind.JsonPretty => FormatJson(input, pretty: true),
            TextTransformKind.JsonMinify => FormatJson(input, pretty: false),
            TextTransformKind.Base64Encode => Convert.ToBase64String(Encoding.UTF8.GetBytes(input)),
            TextTransformKind.Base64Decode => Base64Decoded(input),
            TextTransformKind.UrlEncode => Uri.EscapeDataString(input),
            TextTransformKind.UrlDecode => UrlDecoded(input),
            TextTransformKind.HtmlEscape => HtmlEscaped(input),
            TextTransformKind.HtmlUnescape => HtmlUnescaped(input),
            TextTransformKind.Md5 => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant(),
            TextTransformKind.Sha1 => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant(),
            TextTransformKind.Sha256 => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant(),
            _ => null
        };

        return string.IsNullOrEmpty(output) || string.Equals(output, input, StringComparison.Ordinal) ? null : output;
    }

    private static string[] Lines(string input) => input.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static string UniqueLines(string input)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return string.Join('\n', Lines(input).Where(seen.Add));
    }

    private static string TitleCased(string input)
    {
        var result = new StringBuilder(input.Length);
        var atWordStart = true;
        foreach (var ch in input)
        {
            if (char.IsLetterOrDigit(ch))
            {
                result.Append(atWordStart ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
                atWordStart = false;
            }
            else
            {
                result.Append(ch);
                atWordStart = true;
            }
        }

        return result.ToString();
    }

    private enum WordStyle { Camel, Snake, Kebab }

    internal static List<string> Words(string input)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        var previousWasLower = false;
        foreach (var ch in input)
        {
            if (!char.IsLetterOrDigit(ch))
            {
                if (current.Length > 0)
                {
                    words.Add(current.ToString().ToLowerInvariant());
                    current.Clear();
                }

                previousWasLower = false;
                continue;
            }

            if (char.IsUpper(ch) && previousWasLower && current.Length > 0)
            {
                words.Add(current.ToString().ToLowerInvariant());
                current.Clear();
            }

            current.Append(ch);
            previousWasLower = char.IsLower(ch) || char.IsDigit(ch);
        }

        if (current.Length > 0)
        {
            words.Add(current.ToString().ToLowerInvariant());
        }

        return words;
    }

    private static string? JoinWords(string input, WordStyle style)
    {
        var parts = Words(input);
        if (parts.Count == 0)
        {
            return null;
        }

        return style switch
        {
            WordStyle.Camel => string.Concat(parts.Select((word, index) =>
                index == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..])),
            WordStyle.Snake => string.Join('_', parts),
            WordStyle.Kebab => string.Join('-', parts),
            _ => null
        };
    }

    private static string? FormatJson(string input, bool pretty)
    {
        try
        {
            using var document = JsonDocument.Parse(input);
            if (document.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            {
                return null;
            }

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Indented = pretty,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
            {
                WriteElement(writer, document.RootElement, sortKeys: pretty);
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteElement(Utf8JsonWriter writer, JsonElement element, bool sortKeys)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var properties = element.EnumerateObject().ToList();
                if (sortKeys)
                {
                    properties.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
                }

                foreach (var property in properties)
                {
                    writer.WritePropertyName(property.Name);
                    WriteElement(writer, property.Value, sortKeys);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteElement(writer, item, sortKeys);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string? Base64Decoded(string input)
    {
        var normalized = input.Trim().Replace('-', '+').Replace('_', '/');
        if (normalized.Length % 4 == 1)
        {
            return null;
        }

        while (normalized.Length % 4 != 0)
        {
            normalized += "=";
        }

        try
        {
            var bytes = Convert.FromBase64String(normalized);
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            var text = utf8.GetString(bytes);
            foreach (var ch in text)
            {
                if (char.IsControl(ch) && ch is not ('\n' or '\r' or '\t'))
                {
                    return null;
                }
            }

            return text;
        }
        catch
        {
            return null;
        }
    }

    private static string? UrlDecoded(string input)
    {
        try
        {
            var decoded = Uri.UnescapeDataString(input.Replace('+', ' '));
            return string.Equals(decoded, input, StringComparison.Ordinal) ? null : decoded;
        }
        catch
        {
            return null;
        }
    }

    private static string HtmlEscaped(string input)
    {
        var output = input;
        foreach (var (character, entity) in HtmlEntities)
        {
            output = output.Replace(character, entity, StringComparison.Ordinal);
        }

        return output;
    }

    private static string HtmlUnescaped(string input)
    {
        var output = input
            .Replace("&#x27;", "'", StringComparison.Ordinal)
            .Replace("&apos;", "'", StringComparison.Ordinal)
            .Replace("&nbsp;", "\u00A0", StringComparison.Ordinal);
        for (var i = HtmlEntities.Length - 1; i >= 0; i--)
        {
            output = output.Replace(HtmlEntities[i].Entity, HtmlEntities[i].Character, StringComparison.Ordinal);
        }

        return output;
    }

    private sealed class NumericStringComparer : IComparer<string>
    {
        public static readonly NumericStringComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) { return 0; }
            if (x is null) { return -1; }
            if (y is null) { return 1; }

            int ix = 0, iy = 0;
            while (ix < x.Length && iy < y.Length)
            {
                if (char.IsAsciiDigit(x[ix]) && char.IsAsciiDigit(y[iy]))
                {
                    var sx = ix;
                    while (ix < x.Length && char.IsAsciiDigit(x[ix])) { ix++; }
                    var sy = iy;
                    while (iy < y.Length && char.IsAsciiDigit(y[iy])) { iy++; }

                    var nx = x.AsSpan(sx, ix - sx).TrimStart('0');
                    var ny = y.AsSpan(sy, iy - sy).TrimStart('0');
                    var cmp = nx.Length.CompareTo(ny.Length);
                    if (cmp == 0) { cmp = nx.SequenceCompareTo(ny); }
                    if (cmp != 0) { return cmp; }
                }
                else
                {
                    var cmp = StringComparer.CurrentCulture.Compare(x[ix].ToString(), y[iy].ToString());
                    if (cmp != 0) { return cmp; }
                    ix++;
                    iy++;
                }
            }

            return x.Length.CompareTo(y.Length);
        }
    }
}

/// <summary>Parses <c>tx …</c> launcher queries.</summary>
public sealed record TextTransformQuery(TextTransformKind? Transform, string? Text)
{
    public static readonly string[] Prefixes = ["tx", "转换"];

    public static TextTransformQuery? Parse(string query)
    {
        var trimmed = query.Trim();
        var lowered = trimmed.ToLowerInvariant();
        var prefix = Prefixes.FirstOrDefault(p => lowered == p || lowered.StartsWith(p + " ", StringComparison.Ordinal));
        if (prefix is null)
        {
            return null;
        }

        var rest = trimmed[prefix.Length..].Trim();
        if (rest.Length == 0)
        {
            return new TextTransformQuery(null, null);
        }

        var spaceIndex = rest.IndexOf(' ');
        var firstWord = spaceIndex >= 0 ? rest[..spaceIndex] : rest;
        if (TextTransform.Matching(firstWord) is { } transform)
        {
            var remainder = spaceIndex >= 0 ? rest[(spaceIndex + 1)..].Trim() : "";
            return new TextTransformQuery(transform, remainder.Length == 0 ? null : remainder);
        }

        return new TextTransformQuery(null, rest);
    }
}
