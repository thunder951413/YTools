using System.Text;
using YTools.Core;
using YTools.ModuleKit;

namespace YTools.Services.Modules;

internal static class OfflineToolText
{
    public static string Title(string text, int limit = 160)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n');
        var firstLine = lines.Length > 0 ? lines[0] : text;
        var title = firstLine.Length > limit ? firstLine[..limit] + "…" : firstLine;
        if (lines.Length > 1)
        {
            title += $"  (+{lines.Length - 1} 行)";
        }

        return title.Length == 0 ? "（空白）" : title;
    }

    public static string StableId(string value)
    {
        ulong hash = 14_695_981_039_346_656_037;
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            hash ^= b;
            hash *= 1_099_511_628_211;
        }

        return hash.ToString("x");
    }
}

public sealed class NumberBaseModule : IYToolsModule
{
    public ModuleDescriptor Descriptor { get; } = new("number-base", "进制转换");

    public Task<IReadOnlyList<LauncherResult>> SearchAsync(ModuleSearchRequest request)
    {
        var lines = NumberBaseConverter.Results(request.Query);
        if (lines.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<LauncherResult>>([]);
        }

        IReadOnlyList<LauncherResult> results = lines
            .Select((line, index) => new LauncherResult(
                $"number-base:{line.Label}:{line.Title}",
                Descriptor.Id,
                line.Title,
                $"{line.Label} · 回车复制",
                new ResultIcon.System("number"),
                1_030 - index,
                new ResultAction.Copy(line.Title)))
            .ToList();
        return Task.FromResult(results);
    }
}

public sealed class DateTimeModule : IYToolsModule
{
    public ModuleDescriptor Descriptor { get; } = new("date-time", "时间与日期");

    public Task<IReadOnlyList<LauncherResult>> SearchAsync(ModuleSearchRequest request)
    {
        var tools = new DateTimeTools();
        var lines = tools.Results(request.Query);
        if (lines.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<LauncherResult>>([]);
        }

        IReadOnlyList<LauncherResult> results = lines
            .Select((line, index) => new LauncherResult(
                $"date-time:{index}:{OfflineToolText.StableId(line.CopyText)}",
                Descriptor.Id,
                line.Title,
                line.Subtitle + " · 回车复制",
                new ResultIcon.System("clock"),
                1_035 - index,
                new ResultAction.Copy(line.CopyText)))
            .ToList();
        return Task.FromResult(results);
    }
}

public sealed class GeneratorModule : IYToolsModule
{
    public ModuleDescriptor Descriptor { get; } = new("generators", "生成工具");

    public Task<IReadOnlyList<LauncherResult>> SearchAsync(ModuleSearchRequest request)
    {
        var query = request.Query;
        if (PasswordGenerator.Parse(query, defaultLength: 20) is { } length)
        {
            var items = new List<LauncherResult>(3);
            for (var index = 0; index < 3; index++)
            {
                var password = PasswordGenerator.Generate(length, includeSymbols: true);
                items.Add(new LauncherResult(
                    $"generators:password:{index}",
                    Descriptor.Id,
                    password,
                    $"{length} 位随机密码（含符号） · 本机生成 · 回车复制（不写入历史）",
                    new ResultIcon.System("key"),
                    1_040 - index,
                    new ResultAction.CopyConcealed(password)));
            }

            return Task.FromResult<IReadOnlyList<LauncherResult>>(items);
        }

        if (UuidGenerator.Matches(query))
        {
            var items = new List<LauncherResult>(3);
            for (var index = 0; index < 3; index++)
            {
                var value = UuidGenerator.Generate(uppercase: false);
                items.Add(new LauncherResult(
                    $"generators:uuid:{index}",
                    Descriptor.Id,
                    value,
                    "UUID v4 · 回车复制",
                    new ResultIcon.System("number.square"),
                    1_040 - index,
                    new ResultAction.Copy(value)));
            }

            return Task.FromResult<IReadOnlyList<LauncherResult>>(items);
        }

        if (ColorValue.Parse(query) is { } color)
        {
            var entries = new[] { (color.Hex, "HEX"), (color.Rgb, "RGB"), (color.Hsl, "HSL") };
            IReadOnlyList<LauncherResult> items = entries
                .Select((entry, index) => new LauncherResult(
                    $"generators:color:{entry.Item2}:{color.Hex}",
                    Descriptor.Id,
                    entry.Item1,
                    $"{entry.Item2} · 回车复制",
                    new ResultIcon.System("paintpalette"),
                    1_040 - index,
                    new ResultAction.Copy(entry.Item1)))
                .ToList();
            return Task.FromResult(items);
        }

        return Task.FromResult<IReadOnlyList<LauncherResult>>([]);
    }
}

public sealed class TextTransformModule : IYToolsModule
{
    public ModuleDescriptor Descriptor { get; } = new("text-transform", "文本转换");

    public Task<IReadOnlyList<LauncherResult>> SearchAsync(ModuleSearchRequest request)
    {
        if (TextTransformQuery.Parse(request.Query) is not { } parsed)
        {
            return Task.FromResult<IReadOnlyList<LauncherResult>>([]);
        }

        if (string.IsNullOrEmpty(parsed.Text))
        {
            return Task.FromResult<IReadOnlyList<LauncherResult>>(
            [
                new LauncherResult(
                    "text-transform:empty",
                    Descriptor.Id,
                    "输入要转换的文本",
                    "用法：tx [转换类型] 文本（例如 tx json {\"a\":1}、tx b64 hello、tx sha256 test）",
                    new ResultIcon.System("textformat"),
                    1_040,
                    new ResultAction.None())
            ]);
        }

        var transforms = parsed.Transform is { } single ? [single] : TextTransform.All;
        var results = new List<LauncherResult>();
        var index = 0;
        foreach (var transform in transforms)
        {
            if (transform.Apply(parsed.Text) is not { } output)
            {
                index++;
                continue;
            }

            results.Add(new LauncherResult(
                $"text-transform:{transform}:{OfflineToolText.StableId(parsed.Text)}",
                Descriptor.Id,
                OfflineToolText.Title(output),
                $"{transform.Title()} · 回车复制",
                new ResultIcon.System("textformat"),
                1_040 - index,
                new ResultAction.Copy(output)));
            index++;
        }

        return Task.FromResult<IReadOnlyList<LauncherResult>>(results);
    }
}
