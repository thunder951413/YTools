import AppKit
import ApplicationServices
import Carbon

/// Pastes into the application that was frontmost before YTools appeared.
/// Requires the Accessibility permission to post ⌘V; without it callers fall
/// back to "copy only" so nothing is lost.
@MainActor
final class PasteService {
    static let shared = PasteService()

    private(set) var previousApplication: NSRunningApplication?

    /// Call before YTools activates itself.
    func rememberFrontmostApplication() {
        let front = NSWorkspace.shared.frontmostApplication
        guard front?.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return }
        previousApplication = front
    }

    var isTrusted: Bool { AXIsProcessTrusted() }

    /// Shows the system prompt that leads to Privacy & Security › Accessibility.
    func requestTrust() {
        let options = ["AXTrustedCheckOptionPrompt": true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
    }

    @discardableResult
    static func copyText(_ text: String) -> Int? {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        guard pasteboard.setString(text, forType: .string) else { return nil }
        return pasteboard.changeCount
    }

    /// Re-activates the captured app and sends ⌘V only while the same clipboard
    /// write is current. Returns false if the request cannot be started.
    @discardableResult
    func paste(into target: NSRunningApplication?, changeCount: Int, delay: Duration = .milliseconds(60)) -> Bool {
        guard isTrusted, let application = target, !application.isTerminated else { return false }
        Task { @MainActor in
            @MainActor
            func stillCurrent() -> Bool {
                previousApplication === application && !application.isTerminated
            }
            @MainActor
            func clipboardUnchanged() -> Bool { NSPasteboard.general.changeCount == changeCount }
            @MainActor
            func targetHasFocus() -> Bool {
                NSWorkspace.shared.frontmostApplication?.processIdentifier == application.processIdentifier
            }

            try? await Task.sleep(for: delay)
            guard !Task.isCancelled, stillCurrent(), clipboardUnchanged() else {
                showCancelled()
                return
            }
            // Hand activation over explicitly; macOS 14 ignores a plain
            // activate() request coming from an app that is not frontmost.
            NSApp.yieldActivation(to: application)
            application.activate()
            // Send ⌘V only once the target owns the keyboard, otherwise the
            // keystroke lands in YTools or nowhere.
            for _ in 0..<40 {
                if targetHasFocus() || !stillCurrent() || !clipboardUnchanged() { break }
                try? await Task.sleep(for: .milliseconds(15))
            }
            let pasted = await Self.pasteAfterFocusSettles(
                wait: { try? await Task.sleep(for: .milliseconds(40)) },
                clipboardUnchanged: clipboardUnchanged,
                targetStillHasFocus: { self.isTrusted && stillCurrent() && targetHasFocus() }
            ) {
                Self.postKeyStroke(CGKeyCode(kVK_ANSI_V), flags: .maskCommand, targetPID: application.processIdentifier)
            }
            if !pasted { showCancelled() }
        }
        return true
    }

    static func pasteAfterFocusSettles(
        wait: @MainActor () async -> Void, clipboardUnchanged: @MainActor () -> Bool,
        targetStillHasFocus: @MainActor () -> Bool, sendPaste: @MainActor () -> Bool
    ) async -> Bool {
        await wait()
        guard !Task.isCancelled, clipboardUnchanged(), targetStillHasFocus() else { return false }
        return sendPaste()
    }

    private func showCancelled() {
        ToastPresenter.show("已取消自动粘贴，请确认目标应用和剪贴板内容后手动粘贴", systemImage: "doc.on.clipboard")
    }

    private var promptedThisSession = false

    /// Explains why a choice was only copied. The first time in a session it
    /// also opens the system permission prompt.
    func reportPasteUnavailable() {
        guard !isTrusted else {
            ToastPresenter.show("已复制；没有可粘贴的目标应用", systemImage: "doc.on.clipboard")
            return
        }
        ToastPresenter.show("已复制。自动粘贴需要“辅助功能”权限；若列表里已勾选 YTools，请移除后重新添加",
                            systemImage: "hand.raised.fill", duration: .seconds(4))
        if !promptedThisSession {
            promptedThisSession = true
            requestTrust()
        }
    }

    @discardableResult
    nonisolated static func postKeyStroke(_ key: CGKeyCode, flags: CGEventFlags, targetPID: pid_t? = nil) -> Bool {
        let source = CGEventSource(stateID: .privateState)
        guard let down = CGEvent(keyboardEventSource: source, virtualKey: key, keyDown: true),
              let up = CGEvent(keyboardEventSource: source, virtualKey: key, keyDown: false) else { return false }
        down.flags = flags
        up.flags = flags
        if let targetPID {
            down.postToPid(targetPID)
            up.postToPid(targetPID)
        } else {
            down.post(tap: .cghidEventTap)
            up.post(tap: .cghidEventTap)
        }
        return true
    }
}
