import Foundation
import XCTest
@testable import YTools
@testable import YToolsCore

final class SharedVectorTests: XCTestCase {
    private static var vectorsDirectory: URL {
        URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .appendingPathComponent("SharedVectors", isDirectory: true)
    }

    private func loadVector<T: Decodable>(_ name: String, as type: T.Type) throws -> T {
        let url = Self.vectorsDirectory.appendingPathComponent(name)
        let data = try Data(contentsOf: url)
        return try JSONDecoder().decode(T.self, from: data)
    }

    // MARK: - Calculator

    private struct CalculatorVectors: Decodable {
        struct ValidCase: Decodable { let expression: String; let formatted: String }
        struct ErrorCase: Decodable { let expression: String; let error: String }
        let valid: [ValidCase]
        let errors: [ErrorCase]
    }

    func testSharedCalculatorVectors() throws {
        let vectors = try loadVector("calculator.json", as: CalculatorVectors.self)
        let calculator = ExpressionCalculator()

        for item in vectors.valid {
            let value = try calculator.evaluate(item.expression)
            XCTAssertEqual(
                calculator.format(value),
                item.formatted,
                "Expression '\(item.expression)' formatted unexpectedly"
            )
        }

        for item in vectors.errors {
            let expected: CalculatorError = item.error == "divisionByZero" ? .divisionByZero : .invalidExpression
            XCTAssertThrowsError(try calculator.evaluate(item.expression), "Expected error for '\(item.expression)'") { error in
                XCTAssertEqual(error as? CalculatorError, expected)
            }
        }
    }

    // MARK: - TranslationCore

    private struct TranslationVectors: Decodable {
        struct DirectionCase: Decodable { let text: String; let primary: String; let secondary: String; let expected: String }
        struct QueryCase: Decodable { let query: String; let keywords: [String]; let expected: String? }
        struct EndpointCase: Decodable { let baseUrl: String; let format: String; let expectedUrl: String?; let rejection: String? }
        let directions: [DirectionCase]
        let queries: [QueryCase]
        let endpoints: [EndpointCase]
    }

    func testSharedTranslationVectors() throws {
        let vectors = try loadVector("translation.json", as: TranslationVectors.self)

        for item in vectors.directions {
            let primary = try XCTUnwrap(TranslationLanguage(rawValue: item.primary))
            let secondary = try XCTUnwrap(TranslationLanguage(rawValue: item.secondary))
            let expected = try XCTUnwrap(TranslationLanguage(rawValue: item.expected))
            XCTAssertEqual(
                TranslationDirection.target(for: item.text, primary: primary, secondary: secondary),
                expected,
                "Direction mismatch for '\(item.text)'"
            )
        }

        for item in vectors.queries {
            XCTAssertEqual(
                TranslationQuery.parse(item.query, keywords: item.keywords),
                item.expected,
                "Query parse mismatch for '\(item.query)'"
            )
        }

        for item in vectors.endpoints {
            let format = try XCTUnwrap(TranslationAPIFormat(rawValue: item.format))
            let result = TranslationEndpointPolicy.requestURL(baseURL: item.baseUrl, format: format)
            switch result {
            case let .success(url):
                XCTAssertNil(item.rejection, "Expected rejection for '\(item.baseUrl)'")
                XCTAssertEqual(url.absoluteString, item.expectedUrl)
            case let .failure(rejection):
                XCTAssertNil(item.expectedUrl, "Unexpected rejection \(rejection) for '\(item.baseUrl)'")
                XCTAssertEqual(String(describing: rejection), item.rejection)
            }
        }
    }

    // MARK: - YTCE2 Cloud Sync Envelope

    private struct CloudEnvelopeVectors: Decodable {
        struct ValidCase: Decodable { let name: String; let passphrase: String; let envelopeBase64: String; let expectedPlaintextUtf8: String }
        struct InvalidCase: Decodable { let name: String; let passphrase: String; let envelopeBase64: String }
        let valid: [ValidCase]
        let invalid: [InvalidCase]
    }

    func testSharedCloudSyncEnvelopeVectors() throws {
        let vectors = try loadVector("cloud_sync_envelope.json", as: CloudEnvelopeVectors.self)

        for item in vectors.valid {
            let envelope = try XCTUnwrap(Data(base64Encoded: item.envelopeBase64))
            let clear = try CloudCryptography.open(envelope, passphrase: item.passphrase)
            XCTAssertEqual(String(data: clear, encoding: .utf8), item.expectedPlaintextUtf8, "Vector \(item.name)")
        }

        for item in vectors.invalid {
            let envelope = try XCTUnwrap(Data(base64Encoded: item.envelopeBase64))
            XCTAssertThrowsError(try CloudCryptography.open(envelope, passphrase: item.passphrase), "Vector \(item.name) should fail")
        }
    }

    // MARK: - Offline Tools

    private struct OfflineToolsVectors: Decodable {
        struct NumberBaseCase: Decodable { let query: String; let expectedTitles: [String] }
        struct PercentCase: Decodable { let query: String; let expectedFormatted: String }
        struct TransformCase: Decodable { let kind: String; let input: String; let expected: String? }
        struct ColorCase: Decodable { let query: String; let hex: String; let rgb: String; let hsl: String }
        struct SensitiveCase: Decodable { let text: String; let sensitive: Bool }
        let numberBases: [NumberBaseCase]
        let percentages: [PercentCase]
        let textTransforms: [TransformCase]
        let colors: [ColorCase]
        let sensitiveText: [SensitiveCase]
    }

    func testSharedOfflineToolsVectors() throws {
        let vectors = try loadVector("offline_tools.json", as: OfflineToolsVectors.self)
        let calculator = ExpressionCalculator()

        for item in vectors.numberBases {
            let actual = NumberBaseConverter.results(for: item.query).map(\.title)
            XCTAssertEqual(actual, item.expectedTitles, "NumberBase mismatch for '\(item.query)'")
        }

        for item in vectors.percentages {
            let result = try XCTUnwrap(PercentCalculator.evaluate(item.query), "Expected percent result for '\(item.query)'")
            XCTAssertEqual(calculator.format(result.value), item.expectedFormatted)
        }

        for item in vectors.textTransforms {
            let transform = try XCTUnwrap(TextTransform(rawValue: item.kind), "Unknown transform \(item.kind)")
            XCTAssertEqual(transform.apply(item.input), item.expected, "Transform \(item.kind) mismatch")
        }

        for item in vectors.colors {
            let color = try XCTUnwrap(ColorValue.parse(item.query), "Expected color for '\(item.query)'")
            XCTAssertEqual(color.hex, item.hex)
            XCTAssertEqual(color.rgb, item.rgb)
            XCTAssertEqual(color.hsl, item.hsl)
        }

        for item in vectors.sensitiveText {
            XCTAssertEqual(SensitiveTextDetector.looksSensitive(item.text), item.sensitive, "Sensitive mismatch for '\(item.text)'")
        }
    }
}
