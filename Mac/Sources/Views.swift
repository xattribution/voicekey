import SwiftUI
import AppKit
import AVFoundation
import ServiceManagement

/// The small meter at the bottom of the screen while the microphone is on.
struct Meter: View {
    @ObservedObject var state = State.shared
    @SwiftUI.State private var heights = [CGFloat](repeating: 0, count: 9)
    var still: [CGFloat]?
    static let live = Color(red: 0.04, green: 0.52, blue: 1), busy = Color(red: 0.6, green: 0.6, blue: 0.62), plate = Color(red: 0.11, green: 0.11, blue: 0.118)
    var body: some View {
        TimelineView(.animation(minimumInterval: 1 / 30, paused: still != nil)) { t in
            HStack(spacing: 4) {
                ForEach(0..<9, id: \.self) { i in
                    let wave = 0.25 + 0.25 * sin(t.date.timeIntervalSinceReferenceDate * 6.6 - Double(i) * 0.7)
                    let v = still?[i] ?? (state.mode == 3 ? heights[i] : CGFloat(wave))
                    RoundedRectangle(cornerRadius: 2).fill(still != nil || state.mode == 3 ? Self.live : Self.busy).frame(width: 4, height: 4 + 18 * v)
                }
            }
            .onChange(of: t.date) { heights = heights.dropFirst() + [min(1, CGFloat(vk_level()).squareRoot() * 1.6)] }
        }
        .frame(width: 92, height: 36).background(Self.plate, in: Capsule())
    }
}

@MainActor final class MeterPanel: NSPanel {
    init() {
        super.init(contentRect: NSRect(x: 0, y: 0, width: 92, height: 36), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        isOpaque = false; backgroundColor = .clear; level = .statusBar; ignoresMouseEvents = true; hasShadow = false
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
    }
    override var canBecomeKey: Bool { false }
    func follow(_ mode: Int) {
        let on = mode == 3 || mode == 4
        if on == isVisible { return }
        if !on { orderOut(nil); contentView = nil; return }
        contentView = NSHostingView(rootView: Meter())
        let a = (NSScreen.main ?? NSScreen.screens[0]).visibleFrame
        setFrameOrigin(NSPoint(x: a.midX - 46, y: a.minY + 24)); orderFrontRegardless()
    }
}

struct Info: View {
    let text: String; @SwiftUI.State private var open = false
    var body: some View { Button { open.toggle() } label: { Image(systemName: "info.circle").foregroundStyle(.secondary) }.buttonStyle(.plain).help(text).accessibilityLabel(text).popover(isPresented: $open) { Text(text).frame(width: 260).fixedSize(horizontal: false, vertical: true).padding(14) } }
}

struct SettingsView: View {
    @ObservedObject var state = State.shared
    @SwiftUI.State private var key = Hooks.name(Settings.key)
    @SwiftUI.State private var mic = Settings.mic
    @SwiftUI.State private var cleanUp = Settings.cleanUp
    @SwiftUI.State private var words = Settings.words
    @SwiftUI.State private var login = SMAppService.mainApp.status == .enabled
    var devices: [(String, String)] = Mic.all.map { ($0.uniqueID, $0.localizedName) }

    var body: some View {
        Form {
            if !state.micAllowed || !state.typingAllowed || !state.modelHere || !state.problem.isEmpty || state.fetching != nil {
                Section {
                    if !state.micAllowed { need("Microphone access", "Allow") { askMic() } }
                    if !state.typingAllowed { need("Permission to type for you", "Allow") { askTyping() } }
                    if let f = state.fetching { VStack(alignment: .leading) { Text("Downloading \(Int(f * 100))%").monospacedDigit(); ProgressView(value: f) } }
                    else if !state.modelHere { need("Speech model, \(String(format: "%.1f", Double(vk_model_size()) / 1e9)) GB", "Download") { Core.shared.fetch() } }
                    if !state.problem.isEmpty { need(state.problem, "OK") { state.problem = "" } }
                }
            }
            Section {
                LabeledContent { Button(key) { key = "Press a key"; Hooks.shared.capture = { k in if k != 53 && k != 57 { Settings.key = k }; key = Hooks.name(Settings.key) } }.frame(minWidth: 140, alignment: .trailing).disabled(!state.typingAllowed) } label: { label("Dictation key", "Hold it to talk, and let go to stop. Or tap it twice to keep listening until you tap it again. Any other key or a click also stops it.") }
                Picker("Microphone", selection: $mic) { Text("System default").tag(""); ForEach(devices, id: \.0) { Text($0.1).tag($0.0) } }.onChange(of: mic) { Settings.mic = mic }
                Toggle(isOn: $cleanUp) { label("Clean up what I say", "Leaves out ums, repeats and things you take back. \"Thursday, no wait, Friday\" becomes \"Friday\".") }.onChange(of: cleanUp) { Settings.cleanUp = cleanUp; Core.shared.pushSettings() }
                Toggle("Open at login", isOn: $login).onChange(of: login) { do { if login { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() } } catch { state.problem = error.localizedDescription } }
            }
            Section { TextEditor(text: $words).font(.body).frame(height: 120).scrollContentBackground(.hidden).onChange(of: words) { Settings.words = words; Core.shared.pushSettings() }.accessibilityLabel("My words") } header: { label("My words", "Names and terms to listen for, one per line. Spell them the way you want them typed.") }
        }
        .formStyle(.grouped).frame(width: 480).fixedSize(horizontal: false, vertical: true)
    }
    func label(_ t: String, _ help: String) -> some View { HStack(spacing: 6) { Text(t); Info(text: help) } }
    func need(_ t: String, _ b: String, _ go: @escaping () -> Void) -> some View { LabeledContent { Button(b, action: go).buttonStyle(.borderedProminent) } label: { Text(t).fontWeight(.semibold) } }

    func askMic() {
        if AVCaptureDevice.authorizationStatus(for: .audio) == .notDetermined { AVCaptureDevice.requestAccess(for: .audio) { ok in DispatchQueue.main.async { State.shared.micAllowed = ok } } }
        else { NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone")!) }
    }
    func askTyping() { _ = AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary) }
}

@MainActor final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    var item: NSStatusItem!, window: NSWindow?, panel = MeterPanel(), watch: Any?, timer: Timer?, idle: NSImage?, live: NSImage?

    func applicationDidFinishLaunching(_ n: Notification) {
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let image = NSImage(named: "MenuIcon"); image?.isTemplate = true; image?.size = NSSize(width: 18, height: 18); image?.accessibilityDescription = "Voicekey"; item.button?.image = image; idle = image
        // The same picture in red while it listens.
        if let image { let red = NSImage(size: image.size, flipped: false) { r in image.draw(in: r); NSColor.systemRed.set(); r.fill(using: .sourceAtop); return true }; red.accessibilityDescription = "Voicekey, listening"; live = red }
        let menu = NSMenu(); menu.addItem(withTitle: "Settings", action: #selector(showSettings), keyEquivalent: ","); menu.addItem(withTitle: "Uninstall", action: #selector(uninstall), keyEquivalent: ""); menu.addItem(.separator()); menu.addItem(withTitle: "Quit", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q"); item.menu = menu
        Core.shared.openSettings = { [weak self] in self?.showSettings() }
        Core.shared.open(); Core.shared.start()
        watch = State.shared.$mode.sink { [weak self] m in self?.panel.follow(m); self?.item.button?.image = m == 3 ? self?.live : self?.idle }
        // macOS does not say when permission is given, so look until it is.
        timer = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: true) { t in
            MainActor.assumeIsolated {
                State.shared.typingAllowed = AXIsProcessTrusted(); State.shared.micAllowed = Mic.allowed
                if State.shared.typingAllowed && Hooks.shared.start() && State.shared.micAllowed { self.timer?.invalidate() }
            }
        }
        if !State.shared.typingAllowed || !State.shared.micAllowed || !State.shared.modelHere { showSettings() }
    }
    /// The speech engine trips over itself when the process tidies up with a model loaded, so leave at once.
    func applicationWillTerminate(_ n: Notification) { UserDefaults.standard.synchronize(); _exit(0) }
    func applicationShouldHandleReopen(_ s: NSApplication, hasVisibleWindows: Bool) -> Bool { showSettings(); return false }

    @objc func uninstall() {
        let a = NSAlert(); a.messageText = "Uninstall Voicekey?"; a.informativeText = "This removes the app, its settings, My words and the speech model."
        a.addButton(withTitle: "Uninstall").hasDestructiveAction = true; a.addButton(withTitle: "Cancel"); NSApp.activate()
        guard a.runModal() == .alertFirstButtonReturn else { return }
        do { try FileManager.default.trashItem(at: Bundle.main.bundleURL, resultingItemURL: nil) }
        catch { let e = NSAlert(); e.messageText = "Voicekey could not be moved to the Trash"; e.informativeText = error.localizedDescription; e.runModal(); return }
        try? SMAppService.mainApp.unregister()
        Core.logQueue.sync { try? FileManager.default.removeItem(at: Core.shared.home) }
        let id = Bundle.main.bundleIdentifier!
        for service in ["Microphone", "Accessibility"] { let p = Process(); p.executableURL = URL(fileURLWithPath: "/usr/bin/tccutil"); p.arguments = ["reset", service, id]; try? p.run(); p.waitUntilExit() }
        UserDefaults.standard.removePersistentDomain(forName: id); UserDefaults.standard.synchronize()
        _exit(0)
    }
    @objc func showSettings() {
        if window == nil {
            let w = NSWindow(contentViewController: NSHostingController(rootView: SettingsView()))
            w.title = "Settings"; w.styleMask = [.titled, .closable, .miniaturizable]; w.isReleasedWhenClosed = false; w.delegate = self; w.center(); window = w
        }
        NSApp.activate(); window?.makeKeyAndOrderFront(nil)
    }
    func windowWillClose(_ n: Notification) { Hooks.shared.capture = nil; window = nil }
}

/// Draws the windows to files, for checking a build.
@MainActor enum Pictures {
    static func save(to folder: String) {
        Core.shared.open(); _ = NSApplication.shared; State.shared.modelHere = true; State.shared.typingAllowed = true; State.shared.micAllowed = true
        for (name, dark) in [("settings-light", false), ("settings-dark", true)] {
            let v = NSHostingView(rootView: SettingsView(devices: [])); v.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 480, height: 460), styleMask: [.titled], backing: .buffered, defer: false); w.appearance = v.appearance; w.contentView = v; w.layoutIfNeeded(); v.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(0.5))
            guard let r = v.bitmapImageRepForCachingDisplay(in: v.bounds) else { continue }
            v.cacheDisplay(in: v.bounds, to: r); try? r.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: folder).appendingPathComponent(name + ".png"))
        }
        let m = ImageRenderer(content: Meter(still: [0.2, 0.5, 0.9, 0.4, 0.75, 1, 0.55, 0.3, 0.15])); m.scale = 4
        if let c = m.cgImage { try? NSBitmapImageRep(cgImage: c).representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: folder).appendingPathComponent("meter.png")) }
    }
}
