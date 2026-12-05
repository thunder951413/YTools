import XCTest
@testable import YTools

@MainActor
final class PasteServiceTests: XCTestCase {
    func testPasteRechecksFocusAndClipboardAfterTheFinalWait() async {
        for (keepsFocus, keepsClipboard, expectedSends) in [(true, true, 1), (false, true, 0), (true, false, 0)] {
            var hasFocus = true
            var clipboardUnchanged = true
            var sends = 0
            let pasted = await PasteService.pasteAfterFocusSettles(wait: {
                hasFocus = keepsFocus
                clipboardUnchanged = keepsClipboard
            }, clipboardUnchanged: { clipboardUnchanged }, targetStillHasFocus: { hasFocus }) {
                sends += 1
                return true
            }
            XCTAssertEqual(sends, expectedSends)
            XCTAssertEqual(pasted, expectedSends == 1)
        }
    }
}
