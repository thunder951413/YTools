using System.IO;
using System.Text;
using System.Text.Json;
using Xunit;
using YTools.Core;
using YTools.Services;

namespace YTools.Windows.Tests;

public sealed class SharedVectorTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static string VectorsDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "Tests", "SharedVectors");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Tests/SharedVectors from " + AppContext.BaseDirectory);
    }

    private static T LoadVector<T>(string fileName)
    {
        var path = Path.Combine(VectorsDirectory(), fileName);
        var json = File.ReadAllText(path, Encoding.UTF8);
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize {fileName}");
    }

    private sealed record CalculatorVectors(List<CalculatorValidCase> Valid, List<CalculatorErrorCase> Errors);
    private sealed record CalculatorValidCase(string Expression, string Formatted);
    private sealed record CalculatorErrorCase(string Expression, string Error);

    [Fact]
    public void SharedCalculatorVectorsMatch()
    {
        var vectors = LoadVector<CalculatorVectors>("calculator.json");

        foreach (var item in vectors.Valid)
        {
            var value = ExpressionCalculator.Evaluate(item.Expression);
            Assert.Equal(item.Formatted, ExpressionCalculator.Format(value));
        }

        foreach (var item in vectors.Errors)
        {
            var expected = item.Error == "divisionByZero"
                ? CalculatorError.DivisionByZero
                : CalculatorError.InvalidExpression;
            var ex = Assert.Throws<CalculatorException>(() => ExpressionCalculator.Evaluate(item.Expression));
            Assert.Equal(expected, ex.Error);
        }
    }

    private sealed record TranslationVectors(
        List<DirectionCase> Directions,
        List<QueryCase> Queries,
        List<EndpointCase> Endpoints);

    private sealed record DirectionCase(string Text, string Primary, string Secondary, string Expected);
    private sealed record QueryCase(string Query, List<string> Keywords, string? Expected);
    private sealed record EndpointCase(string BaseUrl, string Format, string? ExpectedUrl, string? Rejection);

    private static TranslationLanguage ParseLanguage(string raw) => raw switch
    {
        "zh-Hans" => TranslationLanguage.ChineseSimplified,
        "zh-Hant" => TranslationLanguage.ChineseTraditional,
        "en" => TranslationLanguage.English,
        "ja" => TranslationLanguage.Japanese,
        "ko" => TranslationLanguage.Korean,
        "fr" => TranslationLanguage.French,
        "de" => TranslationLanguage.German,
        "es" => TranslationLanguage.Spanish,
        "ru" => TranslationLanguage.Russian,
        _ => throw new ArgumentOutOfRangeException(nameof(raw), raw, null)
    };

    private static TranslationApiFormat ParseFormat(string raw) => raw switch
    {
        "openAICompatible" => TranslationApiFormat.OpenAICompatible,
        "anthropic" => TranslationApiFormat.Anthropic,
        _ => throw new ArgumentOutOfRangeException(nameof(raw), raw, null)
    };

    private static TranslationEndpointRejection ParseRejection(string raw) => raw switch
    {
        "invalid" => TranslationEndpointRejection.Invalid,
        "insecureScheme" => TranslationEndpointRejection.InsecureScheme,
        "embeddedCredentials" => TranslationEndpointRejection.EmbeddedCredentials,
        "queryOrFragment" => TranslationEndpointRejection.QueryOrFragment,
        _ => throw new ArgumentOutOfRangeException(nameof(raw), raw, null)
    };

    [Fact]
    public void SharedTranslationVectorsMatch()
    {
        var vectors = LoadVector<TranslationVectors>("translation.json");

        foreach (var item in vectors.Directions)
        {
            var actual = TranslationDirection.Target(
                item.Text,
                ParseLanguage(item.Primary),
                ParseLanguage(item.Secondary));
            Assert.Equal(ParseLanguage(item.Expected), actual);
        }

        foreach (var item in vectors.Queries)
        {
            Assert.Equal(item.Expected, TranslationQuery.Parse(item.Query, item.Keywords));
        }

        foreach (var item in vectors.Endpoints)
        {
            var ok = TranslationEndpointPolicy.TryCreateRequestUri(
                item.BaseUrl,
                ParseFormat(item.Format),
                out var uri,
                out var rejection);
            if (item.ExpectedUrl is not null)
            {
                Assert.True(ok, $"Expected '{item.BaseUrl}' to be accepted");
                Assert.Equal(item.ExpectedUrl, uri.AbsoluteUri);
            }
            else
            {
                Assert.False(ok, $"Expected '{item.BaseUrl}' to be rejected");
                Assert.Equal(ParseRejection(item.Rejection!), rejection);
            }
        }
    }

    private sealed record CloudEnvelopeVectors(
        List<CloudEnvelopeValidCase> Valid,
        List<CloudEnvelopeInvalidCase> Invalid);

    private sealed record CloudEnvelopeValidCase(
        string Name,
        string Passphrase,
        string EnvelopeBase64,
        string ExpectedPlaintextUtf8);

    private sealed record CloudEnvelopeInvalidCase(
        string Name,
        string Passphrase,
        string EnvelopeBase64);

    [Fact]
    public void SharedCloudSyncEnvelopeVectorsMatch()
    {
        var vectors = LoadVector<CloudEnvelopeVectors>("cloud_sync_envelope.json");

        foreach (var item in vectors.Valid)
        {
            var envelope = Convert.FromBase64String(item.EnvelopeBase64);
            var clear = ClipboardCloudCryptography.Open(envelope, item.Passphrase);
            Assert.Equal(item.ExpectedPlaintextUtf8, Encoding.UTF8.GetString(clear));
        }

        foreach (var item in vectors.Invalid)
        {
            var envelope = Convert.FromBase64String(item.EnvelopeBase64);
            Assert.ThrowsAny<Exception>(() => ClipboardCloudCryptography.Open(envelope, item.Passphrase));
        }
    }

    private sealed record OfflineToolsVectors(
        List<NumberBaseCase> NumberBases,
        List<PercentCase> Percentages,
        List<TransformCase> TextTransforms,
        List<ColorCase> Colors,
        List<SensitiveCase> SensitiveText);

    private sealed record NumberBaseCase(string Query, List<string> ExpectedTitles);
    private sealed record PercentCase(string Query, string ExpectedFormatted);
    private sealed record TransformCase(string Kind, string Input, string? Expected);
    private sealed record ColorCase(string Query, string Hex, string Rgb, string Hsl);
    private sealed record SensitiveCase(string Text, bool Sensitive);

    [Fact]
    public void SharedOfflineToolsVectorsMatch()
    {
        var vectors = LoadVector<OfflineToolsVectors>("offline_tools.json");

        foreach (var item in vectors.NumberBases)
        {
            var actual = NumberBaseConverter.Results(item.Query).Select(line => line.Title).ToList();
            Assert.Equal(item.ExpectedTitles, actual);
        }

        foreach (var item in vectors.Percentages)
        {
            var result = PercentCalculator.Evaluate(item.Query);
            Assert.NotNull(result);
            Assert.Equal(item.ExpectedFormatted, ExpressionCalculator.Format(result!.Value));
        }

        foreach (var item in vectors.TextTransforms)
        {
            Assert.True(Enum.TryParse<TextTransformKind>(item.Kind, ignoreCase: true, out var kind), $"Unknown transform {item.Kind}");
            Assert.Equal(item.Expected, kind.Apply(item.Input));
        }

        foreach (var item in vectors.Colors)
        {
            var color = ColorValue.Parse(item.Query);
            Assert.NotNull(color);
            Assert.Equal(item.Hex, color!.Value.Hex);
            Assert.Equal(item.Rgb, color.Value.Rgb);
            Assert.Equal(item.Hsl, color.Value.Hsl);
        }

        foreach (var item in vectors.SensitiveText)
        {
            Assert.Equal(item.Sensitive, SensitiveTextDetector.LooksSensitive(item.Text));
        }
    }
}
