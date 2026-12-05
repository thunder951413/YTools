import AppKit
import SwiftUI

struct PanelRootView: View {
    @ObservedObject var state: PanelState
    @ObservedObject var launcher: LauncherModel
    @ObservedObject var clipboard: ClipboardHistoryManager
    @ObservedObject var preferences: AppPreferences
    let onHide: () -> Void
    let onClipboardActivate: (Int?, NSRunningApplication?) -> Void

    var body: some View {
        Group {
            switch state.mode {
            case .launcher:
                LauncherView(model: launcher, preferences: preferences, onActivate: onHide)
            case .clipboard:
                ClipboardHistoryView(manager: clipboard, preferences: preferences, onActivate: onClipboardActivate)
            }
        }
        .id(state.mode)
        .tint(preferences.accentColor.color)
    }
}
