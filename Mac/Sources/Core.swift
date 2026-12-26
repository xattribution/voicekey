import AppKit
import SwiftUI

/// The shared dictation core, and what the windows show of it.
@MainActor final class State: ObservableObject {
    static let shared = State()
    @Published var mode = 0            // setup, loading, ready, listening, finishing
    @Published var modelHere = false
    @Published var fetching: Double?
    @Published var problem = ""
    @Published var typingAllowed = AXIsProcessTrusted()
    @Published var micAllowed = Mic.allowed
}

final class Core: @unchecked Sendable {
    static let shared = Core()
    let home = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Voicekey")
    let mic = Mic()
    var openSettings: () -> Void = {}

    func open() {
        try? FileManager.default.createDirectory(at: home, withIntermediateDirectories: true)
        var calls = vk_calls(
            open_mic: { Core.shared.mic.start() ? 1 : 0 },
            close_mic: { Core.shared.mic.stop() },
            target: { Typer.target() },
            arrows: { Typer.arrows() ? 1 : 0 },
            step: { window, move, count, text in Typer.step(window, Int(move), Int(count), text.map { String(cString: $0) } ?? "") ? 1 : 0 },
            changed: { DispatchQueue.main.async { State.shared.mode = Int(vk_mode()) } },
            failed: { text in let s = text.map { String(cString: $0) } ?? ""; DispatchQueue.main.async { State.shared.problem = s; Core.shared.openSettings() } },
            needed: { DispatchQueue.main.async { Core.shared.openSettings() } },
            log: { text in Core.log(text.map { String(cString: $0) } ?? "") })
        vk_init(home.path, Bundle.main.bundleURL.appendingPathComponent("Contents").path, &calls)
    }

    @MainActor func start() {
        pushSettings()
        State.shared.modelHere = vk_model_here() != 0
        vk_start()
    }

    func pushSettings() {
        vk_settings(Settings.cleanUp ? 1 : 0, Settings.words)
    }

    @MainActor func fetch() {
        State.shared.fetching = 0; State.shared.problem = ""
        vk_fetch({ part in DispatchQueue.main.async { State.shared.fetching = part } }, { text in
            let s = text.map { String(cString: $0) } ?? ""
            DispatchQueue.main.async { State.shared.fetching = nil; State.shared.problem = s; if s.isEmpty { Core.shared.start() } }
        })
    }

    static let logQueue = DispatchQueue(label: "log")
    static func log(_ s: String) {
        logQueue.async {
            let f = shared.home.appendingPathComponent("voicekey.log")
            if let n = try? FileManager.default.attributesOfItem(atPath: f.path)[.size] as? Int, n > 500_000 { try? FileManager.default.removeItem(at: f) }
            let line = Data("\(Date().formatted(.iso8601))  \(s)\n".utf8)
            if let h = try? FileHandle(forWritingTo: f) { h.seekToEndOfFile(); h.write(line); try? h.close() } else { try? line.write(to: f) }
        }
    }
}

enum Settings {
    static let d = UserDefaults.standard
    static var key: Int { get { d.object(forKey: "key") as? Int ?? 61 } set { d.set(newValue, forKey: "key") } }   // right Option
    static var mic: String { get { d.string(forKey: "mic") ?? "" } set { d.set(newValue, forKey: "mic") } }
    static var cleanUp: Bool { get { d.object(forKey: "cleanUp") as? Bool ?? true } set { d.set(newValue, forKey: "cleanUp") } }
    static var words: String { get { d.string(forKey: "words") ?? "" } set { d.set(newValue, forKey: "words") } }
}
