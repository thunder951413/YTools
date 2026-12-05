import Foundation
import XCTest
@testable import YTools

@MainActor
final class TranslationCredentialTests: XCTestCase {
    func testCredentialsAreBoundToTheNormalizedEndpointAndLegacyKeysAreNeverSent() async throws {
        struct LegacyCredentials: Encodable { let apiKey: String }

        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("ytools-translation-\(UUID())")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let store = SecureCodableStore(fileURL: directory.appendingPathComponent("key.enc")) { _ in Data(repeating: 0, count: 32) }
        XCTAssertTrue(store.save(LegacyCredentials(apiKey: "legacy-fixture-key")))
        let transport = TranslationTransport()
        let service = AITranslationService(credentialStore: store, sendRequest: { await transport.send($0) })
        var first = AITranslationSettings()
        first.enabled = true
        first.baseURL = "https://first.example/v1"
        var equivalent = first
        equivalent.baseURL = "https://FIRST.example:443/v1/chat/completions/"
        var second = first
        second.provider = .custom
        second.baseURL = "https://second.example/v1"
        var otherPath = first
        otherPath.baseURL = "https://first.example/other"
        var local = first
        local.provider = .ollama
        local.baseURL = "http://localhost:11434/v1"

        let legacyAvailable = await service.hasAPIKey(settings: first)
        XCTAssertFalse(legacyAvailable)
        await assertMissingKey(service, settings: first)
        let firstSave = await service.saveAPIKey("first-key", settings: first)
        XCTAssertNil(firstSave)
        let equivalentAvailable = await service.hasAPIKey(settings: equivalent)
        XCTAssertTrue(equivalentAvailable)
        await assertMissingKey(service, settings: second)
        await assertMissingKey(service, settings: otherPath)
        let initialRequests = await transport.requests
        XCTAssertTrue(initialRequests.isEmpty)

        let secondSave = await service.saveAPIKey("second-key", settings: second)
        XCTAssertNil(secondSave)
        _ = try await service.translate("hello", settings: equivalent)
        _ = try await service.translate("hello", settings: second)
        _ = try await service.translate("hello", settings: local)
        let requests = await transport.requests
        XCTAssertEqual(requests, [
            .init(endpoint: "https://first.example/v1/chat/completions", authorization: "Bearer first-key"),
            .init(endpoint: "https://second.example/v1/chat/completions", authorization: "Bearer second-key"),
            .init(endpoint: "http://localhost:11434/v1/chat/completions", authorization: nil)
        ])

        let cleared = await service.saveAPIKey("", settings: first)
        XCTAssertNil(cleared)
        await assertMissingKey(service, settings: first)
        let reloaded = AITranslationService(credentialStore: store)
        let firstAvailable = await reloaded.hasAPIKey(settings: first)
        let secondAvailable = await reloaded.hasAPIKey(settings: second)
        XCTAssertFalse(firstAvailable)
        XCTAssertTrue(secondAvailable)
    }

    private func assertMissingKey(_ service: AITranslationService, settings: AITranslationSettings) async {
        do {
            _ = try await service.translate("hello", settings: settings)
            XCTFail("Expected the request to require a key bound to its endpoint")
        } catch {
            XCTAssertEqual(error as? AITranslationError, .missingKey)
        }
    }
}

private actor TranslationTransport {
    struct Request: Equatable, Sendable {
        let endpoint: String?
        let authorization: String?
    }

    private(set) var requests: [Request] = []

    func send(_ request: URLRequest) -> (Int, Data) {
        requests.append(.init(endpoint: request.url?.absoluteString, authorization: request.value(forHTTPHeaderField: "Authorization")))
        return (200, Data(#"{"choices":[{"message":{"content":"你好"}}]}"#.utf8))
    }
}
