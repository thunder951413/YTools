import AppKit
import UniformTypeIdentifiers
import YToolsCore

enum ActionExecutionOutcome {
    case hidePanel
    case keepPanel
    case backgroundStarted
    case navigate(String)
    case preview(URL)
    case clearFileBufferAndHide
}

@MainActor
protocol SnippetSaving: AnyObject {
    var saveError: String? { get }
    func save(text: String, title: String?, keyword: String, collection: String) -> Bool
    func savePersisted(text: String, title: String?, keyword: String, collection: String) async -> Bool
}

extension SnippetSaving {
    func save(text: String) -> Bool {
        save(text: text, title: nil, keyword: "", collection: "默认")
    }

    func savePersisted(text: String) async -> Bool {
        await savePersisted(text: text, title: nil, keyword: "", collection: "默认")
    }
}

@MainActor
protocol RecentDocumentsRecording: AnyObject {
    func record(_ url: URL)
}

/// Executes the bounded native action vocabulary. LauncherModel owns selection
/// state; this object owns AppKit/System side effects and file operation errors.
@MainActor
final class ActionDispatcher {
    // Finder.sdef declares the bounded empty-trash command as `fndr/empt`.
    // Keep both codes compile-time fixed and never attach user-provided parameters.
    private static let finderEventClass: AEEventClass = 0x666E6472 // 'fndr'
    private static let finderEmptyTrashEvent: AEEventID = 0x656D7074 // 'empt'

    private let snippets: any SnippetSaving
    private let recentDocuments: any RecentDocumentsRecording
    private let fileOperations = FileOperationService()
    private var fileOperationTask: Task<Void, Never>?
    private var compressionTask: Task<Void, Never>?
    private var isShuttingDown = false
    private(set) var isBusy = false
    private(set) var isChoosingDestination = false
    private(set) var statusText = ""
    var onStatusChanged: ((Bool, String) -> Void)?
    var onDestinationPickerClosed: (() -> Void)?
    private let chooseFileDestination: (FileOperationService.Operation) -> URL?

    func flushPendingOperations() async {
        isShuttingDown = true
        await fileOperationTask?.value
        await compressionTask?.value
    }

    func cancelFileOperation() { fileOperationTask?.cancel() }

    func clearStatus() {
        guard !isBusy else { return }
        statusText = ""
        onStatusChanged?(false, "")
    }
    private let onOpenSettings: () -> Void
    private let onShowLargeType: (String) -> Void
    private let onShowQRCode: (String) -> Void
    private let onOpenTranslator: (String) -> Void
    struct Settings {
        var behavior = BehaviorSettings()
        var clipboard = ClipboardBehaviorSettings()
        var fileActions = FileActionSettings()
    }

    /// Current behaviour preferences; LauncherModel keeps this pointed at AppPreferences.
    var settingsProvider: () -> Settings = { Settings() }

    init(
        snippets: any SnippetSaving,
        recentDocuments: any RecentDocumentsRecording,
        onOpenSettings: @escaping () -> Void,
        onShowLargeType: @escaping (String) -> Void,
        onShowQRCode: @escaping (String) -> Void = { _ in },
        onOpenTranslator: @escaping (String) -> Void = { _ in },
        chooseFileDestination: ((FileOperationService.Operation) -> URL?)? = nil
    ) {
        self.snippets = snippets
        self.recentDocuments = recentDocuments
        self.onOpenSettings = onOpenSettings
        self.onShowLargeType = onShowLargeType
        self.onShowQRCode = onShowQRCode
        self.onOpenTranslator = onOpenTranslator
        self.chooseFileDestination = chooseFileDestination ?? Self.pickFileDestination
    }

    func execute(_ action: ResultAction) -> ActionExecutionOutcome {
        guard !isBusy, !isShuttingDown else { return .keepPanel }
        clearStatus()
        switch action {
        case let .copy(text):
            copyText(text)
        case let .copyConcealed(text):
            copyConcealedText(text)
        case let .paste(text):
            let target = PasteService.shared.previousApplication
            guard let changeCount = PasteService.copyText(text) else {
                ToastPresenter.show("无法写入系统剪贴板")
                return .keepPanel
            }
            if !PasteService.shared.paste(into: target, changeCount: changeCount) {
                PasteService.shared.reportPasteUnavailable()
            }
        case let .open(url):
            guard url.isFileURL else {
                showAlert(title: "已阻止外部链接", message: "YTools 只允许打开本机文件和应用。")
                return .keepPanel
            }
            return openLocalURL(url)
        case let .reveal(url):
            guard url.isFileURL else { return .keepPanel }
            NSWorkspace.shared.activateFileViewerSelecting([url])
        case let .navigate(path):
            return .navigate(path)
        case let .editQuery(text):
            return .navigate(text)
        case let .showQRCode(text):
            onShowQRCode(text)
        case let .openTranslator(text):
            onOpenTranslator(text)
        case let .hideApplication(bundleID):
            NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).forEach { $0.hide() }
        case let .quitApplication(bundleID):
            let applications = NSRunningApplication.runningApplications(withBundleIdentifier: bundleID)
            guard !applications.isEmpty else { return .keepPanel }
            if settingsProvider().behavior.confirmQuitApplication {
                let name = applications.first?.localizedName ?? bundleID
                guard confirm(title: "退出“\(name)”？", message: "应用会收到正常退出请求，未保存的内容由应用自行提示。", button: "退出") else {
                    return .keepPanel
                }
            }
            applications.forEach { $0.terminate() }
        case .showTrash:
            let trash = FileManager.default.urls(for: .trashDirectory, in: .userDomainMask).first
                ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".Trash")
            NSWorkspace.shared.open(trash)
        case .emptyTrash:
            return emptyTrash()
        case .startScreenSaver:
            NSWorkspace.shared.open(URL(fileURLWithPath: "/System/Library/CoreServices/ScreenSaverEngine.app"))
        case .sleepDisplays:
            do {
                try runFixedSystemCommand()
            } catch {
                showAlert(title: "无法关闭显示器", message: error.localizedDescription)
                return .keepPanel
            }
        case .openFocusSettings:
            return openSystemSettingsPane("com.apple.Focus-Settings.extension")
        case .openAppearanceSettings:
            return openSystemSettingsPane("com.apple.Appearance-Settings.extension")
        case .openSettings:
            onOpenSettings()
        case .lockScreen:
            if !ScreenLock.lock() {
                do { try runFixedSystemCommand() } catch {
                    showAlert(title: "无法锁定屏幕", message: "锁定屏幕需要辅助功能权限，可在 YTools 设置 › 权限中开启。")
                    return .keepPanel
                }
            }
        case .ejectDisks:
            let volumes = DiskEjector.ejectableVolumes()
            guard !volumes.isEmpty else {
                showAlert(title: "没有可推出的磁盘", message: "当前没有已装载的外接磁盘或磁盘映像。")
                return .keepPanel
            }
            Task { [weak self] in
                let outcome = await DiskEjector.ejectAll()
                if !outcome.failed.isEmpty {
                    self?.showAlert(title: "部分磁盘无法推出", message: outcome.failed.joined(separator: "\n") + "\n\n可能有应用正在使用这些磁盘。")
                } else {
                    NSSound(named: "Pop")?.play()
                }
            }
        case .toggleMute:
            guard let muted = SystemAudio.isMuted(), SystemAudio.setMuted(!muted) else {
                showAlert(title: "无法切换静音", message: "当前输出设备不支持静音控制。")
                return .keepPanel
            }
        case let .setVolume(percent):
            guard SystemAudio.setVolume(percent: percent) else {
                showAlert(title: "无法设置音量", message: "当前输出设备不支持软件音量控制。")
                return .keepPanel
            }
        case .sleepComputer:
            return performPower(.sleep)
        case .restartComputer:
            return performPower(.restart)
        case .shutDownComputer:
            return performPower(.shutDown)
        case .none:
            return .keepPanel
        }
        return .hidePanel
    }

    private func performPower(_ action: PowerAction) -> ActionExecutionOutcome {
        if settingsProvider().behavior.confirmPowerActions {
            guard confirm(title: "确定要\(action.title)吗？", message: action == .sleep
                          ? "Mac 将立即进入睡眠。"
                          : "所有应用会先收到正常退出请求；有未保存内容的应用可以取消。", button: action.title) else {
                return .keepPanel
            }
        }
        do {
            try action.perform()
        } catch {
            showAlert(title: "无法\(action.title)", message: "macOS 拒绝了请求：\(error.localizedDescription)")
            return .keepPanel
        }
        return .hidePanel
    }

    private func withModalGuard<T>(_ body: () -> T) -> T {
        isChoosingDestination = true
        defer {
            onDestinationPickerClosed?()
            isChoosingDestination = false
        }
        return body()
    }

    private func confirm(title: String, message: String, button: String) -> Bool {
        withModalGuard {
            let alert = NSAlert()
            alert.messageText = title
            alert.informativeText = message
            alert.alertStyle = .warning
            alert.addButton(withTitle: button)
            alert.addButton(withTitle: "取消")
            return alert.runModal() == .alertFirstButtonReturn
        }
    }

    func execute(_ kind: LauncherActionKind) -> ActionExecutionOutcome {
        guard !isBusy, !isShuttingDown else { return .keepPanel }
        clearStatus()
        switch kind {
        case let .perform(action):
            return execute(action)
        case let .copyPath(url):
            copyText(url.path)
        case let .copyText(text):
            copyText(text)
        case let .largeType(text):
            onShowLargeType(text)
        case let .saveSnippet(text):
            Task { [weak self, snippets] in
                guard await snippets.savePersisted(text: text) else {
                    self?.showAlert(title: "无法保存文本片段", message: snippets.saveError ?? "加密存储当前不可用。")
                    return
                }
                NSSound(named: "Glass")?.play()
            }
            return .hidePanel
        case let .preview(url):
            return .preview(url)
        case let .openWith(url):
            return openWithApplication(url)
        case let .copyFile(url):
            return beginFileOperation(.copy, source: url)
        case let .moveFile(url):
            return beginFileOperation(.move, source: url)
        case let .trash(url):
            return moveToTrash(url)
        case let .openMany(urls):
            let failed = urls.filter {
                !FileManager.default.fileExists(atPath: $0.path) || !NSWorkspace.shared.open($0)
            }
            guard failed.isEmpty else {
                showBatchFailure(title: "部分项目无法打开", failed: failed)
                return .keepPanel
            }
            return .clearFileBufferAndHide
        case let .revealMany(urls):
            let failed = urls.filter { !FileManager.default.fileExists(atPath: $0.path) }
            guard failed.isEmpty else {
                showBatchFailure(title: "部分项目已不存在", failed: failed)
                return .keepPanel
            }
            NSWorkspace.shared.activateFileViewerSelecting(urls)
            return .clearFileBufferAndHide
        case let .copyPaths(urls):
            copyText(urls.map(\.path).joined(separator: "\n"))
        case let .newFile(directory):
            let suggested = "未命名." + settingsProvider().fileActions.newFileExtension
            guard let name = promptForName(title: "新建文件", message: directory.path, initial: suggested, button: "创建") else {
                return .keepPanel
            }
            let target = directory.appendingPathComponent(name)
            do {
                try Data().write(to: target, options: .withoutOverwriting)
            } catch {
                showAlert(title: "无法创建文件", message: FileManager.default.fileExists(atPath: target.path)
                          ? "已存在同名项目，未覆盖。" : error.localizedDescription)
                return .keepPanel
            }
            NSWorkspace.shared.activateFileViewerSelecting([target])
        case let .newFolder(directory):
            guard let name = promptForName(title: "新建文件夹", message: directory.path, initial: "未命名文件夹", button: "创建") else {
                return .keepPanel
            }
            let target = directory.appendingPathComponent(name, isDirectory: true)
            do {
                try FileManager.default.createDirectory(at: target, withIntermediateDirectories: false)
            } catch {
                showAlert(title: "无法创建文件夹", message: FileManager.default.fileExists(atPath: target.path)
                          ? "已存在同名项目，未覆盖。" : error.localizedDescription)
                return .keepPanel
            }
            NSWorkspace.shared.activateFileViewerSelecting([target])
        case let .rename(url):
            guard FileManager.default.fileExists(atPath: url.path) else {
                showAlert(title: "项目已不存在", message: url.path)
                return .keepPanel
            }
            guard let name = promptForName(title: "重命名", message: url.deletingLastPathComponent().path,
                                           initial: url.lastPathComponent, button: "重命名"),
                  name != url.lastPathComponent else { return .keepPanel }
            let target = url.deletingLastPathComponent().appendingPathComponent(name)
            do {
                // moveItem refuses to replace an existing item.
                try FileManager.default.moveItem(at: url, to: target)
            } catch {
                showAlert(title: "无法重命名", message: FileManager.default.fileExists(atPath: target.path)
                          ? "已存在同名项目，未覆盖。" : error.localizedDescription)
                return .keepPanel
            }
            NSWorkspace.shared.activateFileViewerSelecting([target])
        case let .compress(url):
            let reveal = settingsProvider().fileActions.revealArchiveAfterCompression
            ToastPresenter.show("正在压缩“\(url.lastPathComponent)”…", systemImage: "archivebox")
            let previousCompression = compressionTask
            compressionTask = Task {
                _ = await previousCompression?.value
                do {
                    let archive = try await Task.detached(priority: .userInitiated) {
                        try ZipArchiveWriter.archive(url)
                    }.value
                    ToastPresenter.show("已压缩为 \(archive.lastPathComponent)", systemImage: "archivebox.fill")
                    if reveal { NSWorkspace.shared.activateFileViewerSelecting([archive]) }
                } catch {
                    ToastPresenter.show("压缩失败：\(error.localizedDescription)", systemImage: "exclamationmark.triangle.fill",
                                        duration: .seconds(3))
                }
            }
        case let .openInTerminal(directory):
            let terminal = settingsProvider().fileActions.terminal
            guard let application = NSWorkspace.shared.urlForApplication(withBundleIdentifier: terminal.bundleIdentifier)
                    ?? NSWorkspace.shared.urlForApplication(withBundleIdentifier: TerminalApplication.terminal.bundleIdentifier) else {
                showAlert(title: "找不到终端应用", message: "请在设置 › 文件中选择已安装的终端。")
                return .keepPanel
            }
            NSWorkspace.shared.open([directory], withApplicationAt: application, configuration: NSWorkspace.OpenConfiguration())
        case let .transfer(url, destination, move):
            return startFileOperation(move ? .move : .copy, source: url, directory: destination)
        }
        return .hidePanel
    }

    /// Modal name prompt that keeps the launcher panel from hiding while open.
    private func promptForName(title: String, message: String, initial: String, button: String) -> String? {
        isChoosingDestination = true
        defer {
            onDestinationPickerClosed?()
            isChoosingDestination = false
        }
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = message
        alert.addButton(withTitle: button)
        alert.addButton(withTitle: "取消")
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 300, height: 24))
        field.stringValue = initial
        alert.accessoryView = field
        alert.window.initialFirstResponder = field
        guard alert.runModal() == .alertFirstButtonReturn else { return nil }
        let name = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard Self.isValidFileName(name) else {
            showAlert(title: "名称无效", message: "名称不能为空，不能包含“/”或“:”，也不能是“.”或“..”。")
            return nil
        }
        return name
    }

    static func isValidFileName(_ name: String) -> Bool {
        !name.isEmpty && name.utf8.count <= 255 && !name.contains("/") && !name.contains(":")
            && name != "." && name != ".." && !name.contains("\0")
    }

    func reveal(_ url: URL) {
        guard url.isFileURL else { return }
        NSWorkspace.shared.activateFileViewerSelecting([url])
    }

    func copyPath(_ url: URL) {
        copyText(url.path)
    }

    private func openLocalURL(_ url: URL) -> ActionExecutionOutcome {
        guard FileManager.default.fileExists(atPath: url.path) else {
            showAlert(title: "项目已不存在", message: url.path)
            return .keepPanel
        }

        if url.pathExtension.caseInsensitiveCompare("app") == .orderedSame {
            let configuration = NSWorkspace.OpenConfiguration()
            configuration.activates = true
            NSWorkspace.shared.openApplication(at: url, configuration: configuration) { [weak self] _, error in
                guard let error else { return }
                Task { @MainActor [weak self] in
                    self?.showAlert(title: "无法启动应用", message: error.localizedDescription)
                }
            }
            return .hidePanel
        }

        guard NSWorkspace.shared.open(url) else {
            showAlert(title: "无法打开项目", message: url.path)
            return .keepPanel
        }
        recentDocuments.record(url)
        return .hidePanel
    }

    private func beginFileOperation(
        _ operation: FileOperationService.Operation,
        source: URL
    ) -> ActionExecutionOutcome {
        guard source.isFileURL, FileManager.default.fileExists(atPath: source.path) else {
            showAlert(title: "项目已不存在", message: source.path)
            return .keepPanel
        }
        isChoosingDestination = true
        defer {
            // Return focus before releasing the resign-key guard, including
            // cancellation. The native modal picker does not restore our panel.
            onDestinationPickerClosed?()
            isChoosingDestination = false
        }
        guard let directory = chooseFileDestination(operation) else { return .keepPanel }

        return startFileOperation(operation, source: source, directory: directory)
    }

    private static func pickFileDestination(_ operation: FileOperationService.Operation) -> URL? {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.prompt = operation == .move ? "移动到这里" : "复制到这里"
        return panel.runModal() == .OK ? panel.url : nil
    }

    /// Also used by isolated regression tests without opening a native picker.
    func startFileOperation(_ operation: FileOperationService.Operation, source: URL, directory: URL) -> ActionExecutionOutcome {
        guard !isBusy, !isShuttingDown else { return .keepPanel }
        isBusy = true
        let verb = operation == .move ? "移动" : "复制"
        statusText = "正在\(verb)“\(source.lastPathComponent)” → \(directory.path)"
        onStatusChanged?(true, statusText)
        fileOperationTask = Task { [self, fileOperations] in
            do {
                try await fileOperations.perform(operation, source: source, destinationDirectory: directory) { [weak self] progress in
                    await self?.updateFileProgress(progress, verb: verb, name: source.lastPathComponent)
                }
                statusText = "\(verb)完成：\(source.lastPathComponent) → \(directory.path)"
            } catch is CancellationError {
                statusText = "\(verb)已取消，临时目标已清理。"
            } catch {
                statusText = "\(verb)失败：\(error.localizedDescription)"
            }
            isBusy = false
            onStatusChanged?(false, statusText)
        }
        return .backgroundStarted
    }

    private func updateFileProgress(_ progress: FileTransferProgress, verb: String, name: String) {
        guard isBusy else { return }
        statusText = "\(verb)“\(name)” · \(progress.detail)"
        onStatusChanged?(true, statusText)
    }

    private func openWithApplication(_ url: URL) -> ActionExecutionOutcome {
        guard url.isFileURL, FileManager.default.fileExists(atPath: url.path) else {
            showAlert(title: "项目已不存在", message: url.path)
            return .keepPanel
        }
        let selectedApplicationURL = withModalGuard { () -> URL? in
            let panel = NSOpenPanel()
            panel.canChooseDirectories = false
            panel.canChooseFiles = true
            panel.allowsMultipleSelection = false
            panel.allowedContentTypes = [.applicationBundle]
            panel.directoryURL = URL(fileURLWithPath: "/Applications", isDirectory: true)
            panel.prompt = "使用此应用打开"
            return panel.runModal() == .OK ? panel.url : nil
        }
        guard let applicationURL = selectedApplicationURL else { return .keepPanel }
        recentDocuments.record(url)
        Task { [weak self] in
            do {
                try await NSWorkspace.shared.open(
                    [url],
                    withApplicationAt: applicationURL,
                    configuration: NSWorkspace.OpenConfiguration()
                )
            } catch {
                self?.showAlert(title: "无法打开文件", message: error.localizedDescription)
            }
        }
        return .hidePanel
    }

    private func moveToTrash(_ url: URL) -> ActionExecutionOutcome {
        guard url.isFileURL, FileManager.default.fileExists(atPath: url.path) else {
            showAlert(title: "项目已不存在", message: url.path)
            return .keepPanel
        }
        let confirmed = withModalGuard {
            let alert = NSAlert()
            alert.messageText = "将“\(url.lastPathComponent)”移入废纸篓？"
            alert.informativeText = "YTools 不会永久删除项目。你仍可从访达废纸篓恢复。"
            alert.alertStyle = .warning
            alert.addButton(withTitle: "移入废纸篓")
            alert.addButton(withTitle: "取消")
            return alert.runModal() == .alertFirstButtonReturn
        }
        guard confirmed else { return .keepPanel }
        NSWorkspace.shared.recycle([url]) { [weak self] _, error in
            guard let error else { return }
            Task { @MainActor in
                self?.showAlert(title: "无法移入废纸篓", message: error.localizedDescription)
            }
        }
        return .hidePanel
    }

    private func emptyTrash() -> ActionExecutionOutcome {
        let confirmed = withModalGuard {
            let alert = NSAlert()
            alert.messageText = "永久清空废纸篓？"
            alert.informativeText = "Finder 将永久删除所有磁盘卷废纸篓中的项目，此操作无法撤销。"
            alert.alertStyle = .critical
            alert.addButton(withTitle: "清空废纸篓")
            alert.addButton(withTitle: "取消")
            return alert.runModal() == .alertFirstButtonReturn
        }
        guard confirmed else { return .keepPanel }

        let target = NSAppleEventDescriptor(bundleIdentifier: "com.apple.finder")
        guard let targetDescriptor = target.aeDesc else {
            showAlert(title: "无法连接 Finder", message: "无法创建受控的 Finder 请求。")
            return .keepPanel
        }

        let permission = AEDeterminePermissionToAutomateTarget(
            targetDescriptor,
            Self.finderEventClass,
            Self.finderEmptyTrashEvent,
            true
        )
        guard permission == noErr else {
            let message = permission == errAEEventNotPermitted
                ? "请在“系统设置 → 隐私与安全性 → 自动化”中允许 YTools 控制 Finder。"
                : "Finder 自动化请求失败（错误 \(permission)）。"
            showAlert(title: "无法清空废纸篓", message: message)
            return .keepPanel
        }

        let event = NSAppleEventDescriptor(
            eventClass: Self.finderEventClass,
            eventID: Self.finderEmptyTrashEvent,
            targetDescriptor: target,
            returnID: AEReturnID(kAutoGenerateReturnID),
            transactionID: AETransactionID(kAnyTransactionID)
        )
        do {
            _ = try event.sendEvent(options: [.noReply, .canInteract], timeout: 10)
        } catch {
            showAlert(title: "无法清空废纸篓", message: error.localizedDescription)
            return .keepPanel
        }
        return .hidePanel
    }

    private func openSystemSettingsPane(_ identifier: String) -> ActionExecutionOutcome {
        guard let url = URL(string: "x-apple.systempreferences:\(identifier)"),
              NSWorkspace.shared.open(url) else {
            showAlert(title: "无法打开系统设置", message: "当前 macOS 版本不支持该设置面板。")
            return .keepPanel
        }
        return .hidePanel
    }

    private func copyText(_ text: String) {
        PasteService.copyText(text)
    }

    private func copyConcealedText(_ text: String) {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        let concealedType = NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType")
        let autoGeneratedType = NSPasteboard.PasteboardType("org.nspasteboard.AutoGeneratedType")
        pasteboard.declareTypes([.string, concealedType, autoGeneratedType], owner: nil)
        pasteboard.setString(text, forType: .string)
        pasteboard.setData(Data(), forType: concealedType)
        pasteboard.setData(Data(), forType: autoGeneratedType)
    }

    private func runFixedSystemCommand() throws {
        let executable = "/usr/bin/pmset"
        guard FileManager.default.isExecutableFile(atPath: executable) else {
            throw CocoaError(.fileNoSuchFile)
        }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = ["displaysleepnow"]
        try process.run()
    }

    private func showAlert(title: String, message: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = message
        alert.alertStyle = .warning
        alert.addButton(withTitle: "好")
        alert.runModal()
    }

    private func showBatchFailure(title: String, failed: [URL]) {
        let names = failed.prefix(8).map(\.lastPathComponent).joined(separator: "\n")
        let remainder = failed.count > 8 ? "\n另有 \(failed.count - 8) 项" : ""
        showAlert(
            title: title,
            message: "失败项目仍保留在文件缓冲区：\n\(names)\(remainder)"
        )
    }
}
