using Xunit;
using YTools.Core;
using YTools.ModuleKit;
using YTools.Services.Modules;

namespace YTools.Windows.Tests;

public sealed class OfflineToolsTests
{
    [Fact]
    public void DateTimeToolsHandlesTimestampsWorldClockAndArithmetic()
    {
        var fixedNow = new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero);
        var tools = new DateTimeTools(fixedNow, TimeZoneInfo.Utc);

        var current = tools.Results("now");
        Assert.Equal(3, current.Count);
        Assert.Equal(fixedNow.ToUnixTimeSeconds().ToString(), current[0].CopyText);

        var decoded = tools.Results("1760443200");
        Assert.Equal(2, decoded.Count);
        Assert.Equal("2025-10-14T12:00:00Z", decoded[1].CopyText);

        var diff = tools.Results("2026-10-24 - 2026-10-14");
        Assert.Single(diff);
        Assert.Equal("10", diff[0].CopyText);

        var plus = tools.Results("2026-10-14 + 7d");
        Assert.Single(plus);
        Assert.Equal("2026-10-21", plus[0].CopyText);

        var clock = tools.Results("time tokyo");
        Assert.NotEmpty(clock);
        Assert.Contains(clock, line => line.Title.Contains("东京", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OfflineToolModulesPassPolicyAndUseConcealedCopyForPasswords()
    {
        var policy = new ModuleResultPolicy();

        var generator = new GeneratorModule();
        var pwdResults = await generator.SearchAsync(new ModuleSearchRequest("pwd 24", 10, CancellationToken.None));
        var validatedPwd = pwdResults
            .Select(item => policy.Sanitize(item, generator.Descriptor))
            .Where(item => item is not null)
            .Select(item => item!)
            .ToList();
        Assert.Equal(3, validatedPwd.Count);
        Assert.All(validatedPwd, item =>
        {
            var action = Assert.IsType<ResultAction.CopyConcealed>(item.Action);
            Assert.Equal(24, action.Text.Length);
        });

        var tx = new TextTransformModule();
        var txResults = await tx.SearchAsync(new ModuleSearchRequest("tx json {\"b\":2,\"a\":1}", 10, CancellationToken.None));
        var validatedTx = txResults
            .Select(item => policy.Sanitize(item, tx.Descriptor))
            .Where(item => item is not null)
            .Select(item => item!)
            .ToList();
        Assert.Single(validatedTx);
        var copy = Assert.IsType<ResultAction.Copy>(validatedTx[0].Action);
        Assert.Contains("\"a\": 1", copy.Text, StringComparison.Ordinal);

        var calc = new CalculatorModule();
        var pctResults = await calc.SearchAsync(new ModuleSearchRequest("300 的 20%", 10, CancellationToken.None));
        Assert.Single(pctResults);
        Assert.Equal("60", pctResults[0].Title);
    }
}
