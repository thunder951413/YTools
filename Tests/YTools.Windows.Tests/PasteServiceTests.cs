using YTools.Services;

namespace YTools.Windows.Tests;

public sealed class PasteServiceTests
{
    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    public async Task PasteRechecksFocusAndClipboardAfterTheFinalWait(bool keepsFocus, bool keepsClipboard, int expectedSends)
    {
        var hasFocus = true;
        var clipboardUnchanged = true;
        var sends = 0;
        var pasted = await PasteService.PasteAfterFocusSettlesAsync(() =>
        {
            hasFocus = keepsFocus;
            clipboardUnchanged = keepsClipboard;
            return Task.CompletedTask;
        }, () => clipboardUnchanged, () => hasFocus, () =>
        {
            sends++;
            return true;
        });

        Assert.Equal(expectedSends, sends);
        Assert.Equal(expectedSends == 1, pasted);
    }
}
