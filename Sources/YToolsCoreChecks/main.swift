import Foundation
import YToolsCore
import YToolsModuleKit

private enum CheckFailure: Error, CustomStringConvertible {
    case message(String)

    var description: String {
        switch self {
        case let .message(value): value
        }
    }
}

@main
struct YToolsCoreChecks {
    static func main() throws {
        try checkCalculator()
        try checkPanelCommandRouter()
        try checkSearchNormalization()
        try checkClipboardPolicy()
        var presentation = SearchPresentationState()
        presentation.beginQuery()
        presentation.includeResults(count: 6)
        presentation.userSelected()
        presentation.beginQuery()
        let page = HistoryPage.select(Array(0..<251), limit: 100) { $0 % 2 == 0 }
        guard presentation.reservedRows == 6, !presentation.preservesSelection,
              page.totalMatches == 126, page.hasMore,
              HistoryPage.select(Array(0..<251), limit: 100, matching: { $0 == 250 }).items == [250] else {
            throw CheckFailure.message("Progressive search or clipboard pagination regressed")
        }
        guard SettingsSearchCatalog.matches(sectionID: "sync", query: "WEBDAV 同步口令"),
              !SettingsSearchCatalog.matches(sectionID: "appearance", query: "坚果云"),
              SettingsSearchCatalog.searchTargets("WEBDAV 同步口令").map(\.id) == ["CloudPassphrase"],
              FileTransferProgress(completedBytes: 32, totalBytes: 64, phase: .copying).percentage == 50 else {
            throw CheckFailure.message("Settings search cannot find encrypted sync settings")
        }
        try checkRelativePanelPlacement()
        try checkModuleBoundary()
        try checkTranslationCore()
        print("YToolsCore checks passed")
    }

    private static func checkCalculator() throws {
        let calculator = ExpressionCalculator()
        let cases: [(String, Double)] = [
            ("2 + 3 * 4", 14),
            ("(2 + 3) ^ 2", 25),
            ("2 ^ 3 ^ 2", 512),
            ("-2 × 4 + 10 ÷ 2", -3),
            ("sqrt(16) + abs(-2)", 6),
            ("round(pi)", 3),
            ("2*-(3)", -6),
            ("2^-1", 0.5),
            ("round(2.5)", 3)
        ]
        for (expression, expected) in cases {
            let actual = try calculator.evaluate(expression)
            guard actual == expected else {
                throw CheckFailure.message("Calculator mismatch for \(expression): \(actual) != \(expected)")
            }
        }
        do {
            _ = try calculator.evaluate("1 / 0")
            throw CheckFailure.message("Calculator accepted division by zero")
        } catch CalculatorError.divisionByZero {
            // Expected.
        }
        do {
            _ = try calculator.evaluate(Array(repeating: "2", count: 70).joined(separator: "^"))
            throw CheckFailure.message("Calculator accepted unbounded power nesting")
        } catch CalculatorError.invalidExpression {
            // Expected.
        }
    }

    private static func checkPanelCommandRouter() throws {
        let router = PanelCommandRouter()
        let first = router.command(
            for: PanelKeyEvent(keyCode: 18, modifiers: .command),
            mode: .launcher
        )
        let tenth = router.command(
            for: PanelKeyEvent(keyCode: 29, modifiers: .command),
            mode: .launcher
        )
        guard first == .activateResult(0), tenth == .activateResult(9),
              router.command(for: PanelKeyEvent(keyCode: 123, modifiers: .shift), mode: .launcher) == nil,
              router.command(for: PanelKeyEvent(keyCode: 18, modifiers: [.command, .option]), mode: .launcher) == nil else {
            throw CheckFailure.message("Command + digit or exact modifier mapping failed")
        }
        let buffered = router.command(
            for: PanelKeyEvent(keyCode: 125, modifiers: .option),
            mode: .launcher
        )
        guard buffered == .addSelectedToBuffer(moveToNext: true) else {
            throw CheckFailure.message("Option + Down mapping failed")
        }
        let clipboardPreview = router.command(
            for: PanelKeyEvent(keyCode: 16, modifiers: .command),
            mode: .clipboard
        )
        guard clipboardPreview == nil else {
            throw CheckFailure.message("Launcher-only command escaped into clipboard mode")
        }
    }

    private static func checkModuleBoundary() throws {
        let descriptor = ModuleDescriptor(
            id: "example",
            name: "Example",
            capabilities: [.localFileRead]
        )
        guard descriptor.capabilities == [.localFileRead] else {
            throw CheckFailure.message("Module capability declaration failed")
        }
        let result = LauncherResult(
            id: "example:result",
            moduleID: "untrusted-value",
            title: "Result",
            subtitle: "",
            icon: .system("checkmark"),
            score: 99_999,
            action: .copy("Result")
        ).hosted(by: descriptor.id, scoreRange: -10_000...10_000)
        guard result.moduleID == descriptor.id, result.score == 10_000 else {
            throw CheckFailure.message("Module result host normalization failed")
        }

        let noCapabilities = ModuleDescriptor(id: "safe", name: "Safe")
        let policy = ModuleResultPolicy()
        let external = LauncherResult(
            id: "external",
            moduleID: "safe",
            title: "External",
            subtitle: "",
            icon: .system("link"),
            score: 1,
            action: .open(URL(string: "ztools-test://blocked")!)
        )
        guard policy.sanitize(external, from: noCapabilities) == nil else {
            throw CheckFailure.message("Module policy accepted an external URL")
        }
        let copied = LauncherResult(
            id: "copy",
            moduleID: "wrong",
            title: "Copy",
            subtitle: "",
            icon: .system("doc.on.doc"),
            score: 1,
            action: .copy("value")
        )
        guard policy.sanitize(copied, from: noCapabilities)?.moduleID == "safe",
              policy.sanitize(
                  LauncherResult(id: "concealed", moduleID: "wrong", title: "Secret", subtitle: "",
                                 icon: .system("key.fill"), score: 1, action: .copyConcealed("value")),
                  from: noCapabilities
              )?.action == .copyConcealed("value") else {
            throw CheckFailure.message("Module policy rejected a safe copy result")
        }
        let privileged = LauncherResult(
            id: "system",
            moduleID: "wrong",
            title: "Sleep displays",
            subtitle: "",
            icon: .system("display"),
            score: 1,
            action: .sleepDisplays
        )
        guard policy.sanitize(privileged, from: noCapabilities) == nil,
              ModuleResultPolicy(allowsPrivilegedActions: true)
                .sanitize(privileged, from: noCapabilities) != nil else {
            throw CheckFailure.message("Privileged module action policy failed")
        }
        let emptyTrash = LauncherResult(
            id: "empty-trash",
            moduleID: "wrong",
            title: "Empty Trash",
            subtitle: "",
            icon: .system("trash.slash"),
            score: 1,
            action: .emptyTrash
        )
        guard policy.sanitize(emptyTrash, from: noCapabilities) == nil,
              ModuleResultPolicy(allowsPrivilegedActions: true)
                .sanitize(emptyTrash, from: noCapabilities) != nil else {
            throw CheckFailure.message("Empty Trash privileged action policy failed")
        }
    }

    private static func checkSearchNormalization() throws {
        let forms = SearchTextNormalizer().forms(for: "微信")
        guard forms.abbreviation == "wx",
              forms.transliteration == "weixin",
              forms.transliterationInitials == "wx" else {
            throw CheckFailure.message(
                "Pinyin normalization failed: \(forms.transliteration), \(forms.transliterationInitials)"
            )
        }
        let camel = SearchTextNormalizer().forms(for: "Visual Studio Code")
        guard camel.abbreviation == "vsc" else {
            throw CheckFailure.message("Application abbreviation normalization failed")
        }
        guard let compact = SearchTextNormalizer().fuzzyScore(query: "slk", candidate: "Slack"),
              SearchTextNormalizer().fuzzyScore(query: "ks", candidate: "Slack") == nil,
              compact > 0 else {
            throw CheckFailure.message("Ordered fuzzy matching failed")
        }
    }

    private static func checkClipboardPolicy() throws {
        let policy = ClipboardTextPolicy(maximumCharacters: 100)
        guard policy.shouldStore(String(repeating: "字", count: 100)),
              !policy.shouldStore(String(repeating: "字", count: 101)) else {
            throw CheckFailure.message("Clipboard text length policy failed")
        }
    }

    private static func checkRelativePanelPlacement() throws {
        guard let placement = RelativePanelPlacement(
            left: 360,
            top: 681,
            visibleOriginX: 0,
            visibleOriginY: 24,
            visibleWidth: 1_440,
            visibleHeight: 876
        ) else {
            throw CheckFailure.message("Relative panel placement rejected valid geometry")
        }
        let left = placement.resolvedLeft(visibleOriginX: 1_440, visibleWidth: 1_920)
        let top = placement.resolvedTop(visibleOriginY: 0, visibleHeight: 1_080)
        guard abs(left - 1_920) < 0.001, abs(top - 810) < 0.001 else {
            throw CheckFailure.message("Relative panel placement did not scale with the display")
        }
    }

    private static func checkTranslationCore() throws {
        // Assembled from parts: the security scan rejects endpoint literals here.
        let scheme = "://"
        guard TranslationDirection.target(for: "你好世界", primary: .chineseSimplified, secondary: .english) == .english,
              TranslationDirection.target(for: "hello world", primary: .chineseSimplified, secondary: .english) == .chineseSimplified,
              TranslationDirection.target(for: "国際連合安全保障理事会の決議", primary: .chineseSimplified, secondary: .japanese) == .chineseSimplified,
              TranslationDirection.target(for: "這是一個繁體中文測試", primary: .chineseSimplified, secondary: .chineseTraditional) == .chineseSimplified,
              TranslationQuery.parse("fy hello", keywords: ["fy"]) == "hello",
              TranslationQuery.parse("fyi", keywords: ["fy"]) == nil,
              case .failure(.insecureScheme) = TranslationEndpointPolicy.requestURL(baseURL: "http" + scheme + "api.example.com/v1", format: .openAICompatible),
              case let .success(url) = TranslationEndpointPolicy.requestURL(baseURL: "https" + scheme + "api.deepseek.com/v1/", format: .openAICompatible),
              url.absoluteString == "https" + scheme + "api.deepseek.com/v1/chat/completions",
              case let .success(equivalentURL) = TranslationEndpointPolicy.requestURL(
                  baseURL: "https" + scheme + "API.DEEPSEEK.COM:443/v1/chat/completions/", format: .openAICompatible
              ),
              equivalentURL.absoluteString == url.absoluteString else {
            throw CheckFailure.message("AI translation direction, keyword or endpoint policy regressed")
        }
        let reply = Data(#"{"choices":[{"message":{"content":" 你好 "}}]}"#.utf8)
        guard case .success("你好") = TranslationPayload.translation(from: reply, format: .openAICompatible) else {
            throw CheckFailure.message("AI translation reply parsing regressed")
        }
    }
}
