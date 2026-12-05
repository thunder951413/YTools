import XCTest
@testable import YTools

@MainActor
final class PasteServiceTests: XCTestCase {
    @MainActor
    private final class PasteState {
        var hasFocus = true
        var clipboardUnchanged = true
        var sends = 0
    }

    func testPasteRechecksFocusAndClipboardAfterTheFinalWait() async {
        for (keepsFocus, keepsClipboard, expectedSends) in [(true, true, 1), (false, true, 0), (true, false, 0)] {
            let state = PasteState()
            let pasted = await PasteService.pasteAfterFocusSettles(wait: {
                state.hasFocus = keepsFocus
                state.clipboardUnchanged = keepsClipboard
            }, clipboardUnchanged: { state.clipboardUnchanged }, targetStillHasFocus: { state.hasFocus }) {
                state.sends += 1
                return true
            }
            XCTAssertEqual(state.sends, expectedSends)
            XCTAssertEqual(pasted, expectedSends == 1)
        }
    }
}
