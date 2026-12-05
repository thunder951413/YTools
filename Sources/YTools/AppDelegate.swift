import AppKit
import Carbon
import Combine
import YToolsCore

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private let preferences = AppPreferences()
    private var panelController: SearchPanelController?
    private var settingsController: SettingsWindowController?
    private var translatorController: TranslatorWindowController?
    private var translatorMenuItem: NSMenuItem?
    private var snippets: SnippetManager?
    private var recentDocuments: RecentDocumentsManager?
    private var clipboard: ClipboardHistoryManager?
    private var hotKeyManager: HotKeyManager?
    private var statusItem: NSStatusItem?
    private var pauseClipboardMenuItem: NSMenuItem?
    private var launcherMenuItem: NSMenuItem?
    private var clipboardMenuItem: NSMenuItem?
    private var lastWorkingLauncherHotKey: HotKeyDefinition?
    private var lastWorkingClipboardHotKey: HotKeyDefinition?
    private var themeCancellable: AnyCancellable?
    private var sequentialPasteCancellable: AnyCancellable?
    private var aiTranslationCancellable: AnyCancellable?
    private var clipboardPausedCancellable: AnyCancellable?

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        applyAppearance(preferences.theme)
        themeCancellable = preferences.$theme
            .removeDuplicates()
            .sink { [weak self] in self?.applyAppearance($0) }

        let clipboard = ClipboardHistoryManager(preferences: preferences)
        let snippets = SnippetManager()
        let recentDocuments = RecentDocumentsManager()
        let settingsController = SettingsWindowController(
            preferences: preferences,
            clipboard: clipboard,
            snippets: snippets,
            recentDocuments: recentDocuments
        )
        let translatorController = TranslatorWindowController(
            preferences: preferences,
            onOpenSettings: { [weak settingsController] in settingsController?.show() }
        )
        let panelController = SearchPanelController(
            preferences: preferences,
            clipboard: clipboard,
            snippets: snippets,
            recentDocuments: recentDocuments,
            onOpenSettings: { [weak settingsController] in settingsController?.show() },
            onOpenTranslator: { [weak translatorController] text in translatorController?.show(text: text) }
        )
        let hotKeyManager = HotKeyManager()
        self.panelController = panelController
        self.settingsController = settingsController
        self.translatorController = translatorController
        self.snippets = snippets
        self.recentDocuments = recentDocuments
        self.clipboard = clipboard
        self.hotKeyManager = hotKeyManager
        preferences.hotKeysDidChange = { [weak self] in self?.configureHotKeys() }
        sequentialPasteCancellable = preferences.$clipboardBehavior
            .map(\.sequentialPaste)
            .removeDuplicates()
            .dropFirst()
            .sink { [weak self] _ in self?.configureHotKeys() }
        aiTranslationCancellable = preferences.$aiTranslation
            .map(\.enabled)
            .removeDuplicates()
            .dropFirst()
            .sink { [weak self] _ in self?.configureHotKeys() }
        clipboardPausedCancellable = preferences.$clipboardPaused
            .removeDuplicates()
            .sink { [weak self] paused in self?.updatePauseClipboardMenuItem(paused: paused) }
        preferences.menuBarVisibilityDidChange = { [weak self] in self?.updateStatusItemVisibility() }
        preferences.clearUsageLearningHandler = { [weak panelController] in
            panelController?.clearUsageLearning()
        }
        configureHotKeys()
        configureApplicationMenu()
        configureStatusItem()
        updateStatusItemVisibility()

        panelController.showLauncher()
    }

    private func configureHotKeys() {
        guard let hotKeyManager else { return }
        hotKeyManager.removeAll()
        preferences.hotKeyError = nil

        if !registerHotKeys(
            launcher: preferences.launcherHotKey,
            clipboard: preferences.clipboardHotKey
        ) {
            hotKeyManager.removeAll()
            let hadPreviousHotKeys = lastWorkingLauncherHotKey != nil
            let launcher = lastWorkingLauncherHotKey ?? HotKeyDefinition(
                keyCode: UInt32(kVK_Space),
                modifiers: UInt32(controlKey) | UInt32(optionKey)
            )
            let clipboard = lastWorkingClipboardHotKey ?? HotKeyDefinition(
                keyCode: UInt32(kVK_ANSI_C),
                modifiers: UInt32(controlKey) | UInt32(optionKey) | UInt32(cmdKey)
            )
            if registerHotKeys(launcher: launcher, clipboard: clipboard) {
                preferences.restoreHotKeysWithoutNotifying(
                    launcher: launcher,
                    clipboard: clipboard
                )
                lastWorkingLauncherHotKey = launcher
                lastWorkingClipboardHotKey = clipboard
                preferences.hotKeyError = hadPreviousHotKeys
                    ? "新快捷键已被占用，已恢复上一个可用组合。"
                    : "默认快捷键被占用，已启用备用组合。"
            } else {
                hotKeyManager.removeAll()
                preferences.hotKeyError = "快捷键已被 macOS 或其他应用占用，请在启动器中按 Command+, 打开设置后更换。"
            }
        } else {
            lastWorkingLauncherHotKey = preferences.launcherHotKey
            lastWorkingClipboardHotKey = preferences.clipboardHotKey
        }
        registerAuxiliaryHotKeys()
        launcherMenuItem?.title = "显示启动器（\(preferences.launcherHotKey.displayString)）"
        clipboardMenuItem?.title = "剪贴板历史（\(preferences.clipboardHotKey.displayString)）"
    }

    /// Tool shortcuts and user-defined shortcuts. A shortcut that is already
    /// taken is reported in settings instead of blocking the others.
    private func registerAuxiliaryHotKeys() {
        guard let hotKeyManager else { return }
        var unavailable = Set<String>()
        if let shortcut = preferences.toolHotKeys.recognizeText,
           !hotKeyManager.register(id: 10, keyCode: shortcut.keyCode, modifiers: shortcut.modifiers, action: {
               TextRecognitionService.shared.start()
           }) {
            unavailable.insert("recognizeText")
        }
        if preferences.clipboardEnabled, preferences.clipboardBehavior.sequentialPaste,
           let shortcut = preferences.toolHotKeys.sequentialPaste,
           !hotKeyManager.register(id: 11, keyCode: shortcut.keyCode, modifiers: shortcut.modifiers, action: { [weak self] in
               Task { await self?.clipboard?.pasteNextInSequence() }
           }) {
            unavailable.insert("sequentialPaste")
        }
        if preferences.aiTranslation.enabled,
           let shortcut = preferences.toolHotKeys.translator,
           !hotKeyManager.register(id: 12, keyCode: shortcut.keyCode, modifiers: shortcut.modifiers, action: { [weak self] in
               self?.translatorController?.toggle()
           }) {
            unavailable.insert("translator")
        }
        translatorMenuItem?.title = preferences.aiTranslation.enabled
            ? (preferences.toolHotKeys.translator.map { "AI 翻译（\($0.displayString)）" } ?? "AI 翻译")
            : "AI 翻译"
        for (index, custom) in preferences.customHotKeys.prefix(64).enumerated() {
            let registered = hotKeyManager.register(
                id: UInt32(100 + index), keyCode: custom.hotKey.keyCode, modifiers: custom.hotKey.modifiers
            ) { [weak self] in
                self?.perform(custom)
            }
            if !registered { unavailable.insert(custom.id.uuidString) }
        }
        if preferences.unavailableHotKeyIDs != unavailable { preferences.unavailableHotKeyIDs = unavailable }
    }

    private func perform(_ shortcut: CustomHotKey) {
        switch shortcut.target {
        case let .application(path):
            guard let canonicalPath = MacApplicationPathPolicy.normalize(path: path, requireExistingBundle: true) else {
                let name = URL(fileURLWithPath: path).lastPathComponent
                ToastPresenter.show("找不到有效应用：\(name)", systemImage: "exclamationmark.triangle.fill")
                return
            }
            let url = URL(fileURLWithPath: canonicalPath, isDirectory: true)
            NSWorkspace.shared.openApplication(at: url, configuration: NSWorkspace.OpenConfiguration())
        case let .folder(path):
            let canonicalURL = URL(fileURLWithPath: path, isDirectory: true)
                .standardizedFileURL
                .resolvingSymlinksInPath()
                .standardizedFileURL
            var isDirectory: ObjCBool = false
            guard FileManager.default.fileExists(atPath: canonicalURL.path, isDirectory: &isDirectory),
                  isDirectory.boolValue else {
                ToastPresenter.show("找不到文件夹：\(path)", systemImage: "exclamationmark.triangle.fill")
                return
            }
            NSWorkspace.shared.open(canonicalURL)
        case let .snippet(id):
            guard let text = snippets?.expandedContent(for: id) else {
                ToastPresenter.show("文本片段已被删除", systemImage: "exclamationmark.triangle.fill")
                return
            }
            PasteService.shared.rememberFrontmostApplication()
            let target = PasteService.shared.previousApplication
            guard let changeCount = PasteService.copyText(text) else {
                ToastPresenter.show("无法写入系统剪贴板")
                return
            }
            if !PasteService.shared.paste(into: target, changeCount: changeCount, delay: .milliseconds(10)) {
                ToastPresenter.show("已复制“\(shortcut.title)”；开启辅助功能权限后可直接粘贴", systemImage: "doc.on.clipboard")
            }
        }
    }

    private func registerHotKeys(
        launcher: HotKeyDefinition,
        clipboard: HotKeyDefinition
    ) -> Bool {
        guard let hotKeyManager else { return false }
        let launcherRegistered = hotKeyManager.register(
            id: 1,
            keyCode: launcher.keyCode,
            modifiers: launcher.modifiers
        ) { [weak panelController] in
            panelController?.toggleLauncher()
        }
        let clipboardRegistered = !preferences.clipboardEnabled || hotKeyManager.register(
            id: 2,
            keyCode: clipboard.keyCode,
            modifiers: clipboard.modifiers
        ) { [weak panelController] in
            panelController?.toggleClipboard()
        }
        return launcherRegistered && clipboardRegistered
    }

    private func configureApplicationMenu() {
        let menu = NSMenu()
        let appItem = menu.addItem(withTitle: "YTools", action: nil, keyEquivalent: "")
        let appMenu = NSMenu(title: "YTools")
        appMenu.addItem(withTitle: "设置…", action: #selector(showSettings), keyEquivalent: ",").target = self
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "退出 YTools", action: #selector(quit), keyEquivalent: "q").target = self
        appItem.submenu = appMenu
        menu.addItem(withTitle: "编辑", action: nil, keyEquivalent: "").submenu = NativeEditingMenu.make()
        NSApp.mainMenu = menu
    }

    private func configureStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName: "command.circle", accessibilityDescription: "YTools")
        let menu = NSMenu()
        launcherMenuItem = menu.addItem(
            withTitle: "显示启动器（\(preferences.launcherHotKey.displayString)）",
            action: #selector(showLauncher),
            keyEquivalent: ""
        )
        clipboardMenuItem = menu.addItem(
            withTitle: "剪贴板历史（\(preferences.clipboardHotKey.displayString)）",
            action: #selector(showClipboard),
            keyEquivalent: ""
        )
        let pauseItem = menu.addItem(
            withTitle: "暂停剪贴板记录",
            action: #selector(toggleClipboardPause),
            keyEquivalent: ""
        )
        pauseClipboardMenuItem = pauseItem
        updatePauseClipboardMenuItem(paused: preferences.clipboardPaused)
        translatorMenuItem = menu.addItem(
            withTitle: preferences.toolHotKeys.translator.map { "AI 翻译（\($0.displayString)）" } ?? "AI 翻译",
            action: #selector(showTranslator),
            keyEquivalent: ""
        )
        menu.addItem(withTitle: "识别屏幕文字（OCR）", action: #selector(recognizeText), keyEquivalent: "")
        menu.addItem(.separator())
        let privacyItem = menu.addItem(withTitle: "默认本机模式 · 联网功能均需手动开启", action: nil, keyEquivalent: "")
        privacyItem.isEnabled = false
        menu.addItem(.separator())
        menu.addItem(withTitle: "设置…", action: #selector(showSettings), keyEquivalent: ",")
        menu.addItem(.separator())
        menu.addItem(withTitle: "退出 YTools", action: #selector(quit), keyEquivalent: "q")
        menu.items.forEach { $0.target = self }
        item.menu = menu
        statusItem = item
    }

    private func updateStatusItemVisibility() {
        statusItem?.isVisible = preferences.showMenuBarIcon
    }

    @objc private func showLauncher() { panelController?.showLauncher() }
    @objc private func showClipboard() { panelController?.showClipboard() }
    @objc private func showSettings() { settingsController?.show() }
    @objc private func showTranslator() { translatorController?.show() }
    @objc private func recognizeText() { TextRecognitionService.shared.start() }
    @objc private func toggleClipboardPause() {
        preferences.clipboardPaused.toggle()
        updatePauseClipboardMenuItem(paused: preferences.clipboardPaused)
    }

    private func updatePauseClipboardMenuItem(paused: Bool) {
        pauseClipboardMenuItem?.state = paused ? .on : .off
        pauseClipboardMenuItem?.title = paused
            ? "继续剪贴板记录"
            : "暂停剪贴板记录"
    }
    @objc private func quit() { NSApp.terminate(nil) }

    private var terminationFlushStarted = false
    private var terminationFlushFinished = false

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if terminationFlushFinished { return .terminateNow }
        guard !terminationFlushStarted else { return .terminateLater }
        terminationFlushStarted = true
        Task { [weak self] in
            await self?.panelController?.flushPendingActions()
            await self?.clipboard?.flushPendingChanges()
            await self?.snippets?.flushPendingChanges()
            await self?.recentDocuments?.flushPendingChanges()
            self?.finishTermination()
        }
        // Watchdog: a multi-GB copy or a stuck keychain prompt must not block
        // quit or logout forever. Staged copies are safe to cancel (the target
        // only appears on commit), so cancel first, then stop waiting.
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(10))
            guard let self, !self.terminationFlushFinished else { return }
            self.panelController?.cancelFileOperation()
            try? await Task.sleep(for: .seconds(10))
            self.finishTermination()
        }
        return .terminateLater
    }

    private func finishTermination() {
        guard !terminationFlushFinished else { return }
        terminationFlushFinished = true
        NSApp.reply(toApplicationShouldTerminate: true)
    }

    func applicationWillTerminate(_ notification: Notification) {
        panelController?.shutdown()
        settingsController?.shutdown()
        translatorController?.shutdown()
        hotKeyManager?.shutdown()
        themeCancellable?.cancel()
    }

    private func applyAppearance(_ theme: AppTheme) {
        switch theme {
        case .system:
            NSApp.appearance = nil
        case .light:
            NSApp.appearance = NSAppearance(named: .aqua)
        case .dark:
            NSApp.appearance = NSAppearance(named: .darkAqua)
        }
        NSApp.windows.forEach {
            $0.contentView?.needsDisplay = true
            $0.invalidateShadow()
        }
    }
}
