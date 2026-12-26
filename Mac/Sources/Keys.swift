import AppKit
import Carbon.HIToolbox

/// Watches for the dictation key, and for anything else the user does meanwhile.
final class Hooks: @unchecked Sendable {
    static let shared = Hooks()
    static let mark: Int64 = 0x564B4559     // tags our own keystrokes
    private var tap: CFMachPort?
    private var down = false
    var capture: ((Int) -> Void)?           // set while choosing a new key

    /// Needs the Accessibility permission. Returns whether it is running.
    @discardableResult func start() -> Bool {
        if tap != nil { return true }
        let kinds: [CGEventType] = [.keyDown, .keyUp, .flagsChanged, .leftMouseDown, .rightMouseDown, .otherMouseDown]
        let mask = kinds.reduce(CGEventMask(0)) { $0 | (1 << $1.rawValue) }
        guard let t = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap, eventsOfInterest: mask, callback: { _, type, event, _ in
            Hooks.shared.handle(type, event) ? nil : Unmanaged.passUnretained(event)
        }, userInfo: nil) else { return false }
        tap = t
        // Its own thread, so a busy window can never slow the whole keyboard down.
        let thread = Thread {
            CFRunLoopAddSource(CFRunLoopGetCurrent(), CFMachPortCreateRunLoopSource(nil, t, 0), .commonModes)
            CGEvent.tapEnable(tap: t, enable: true); CFRunLoopRun()
        }
        thread.qualityOfService = .userInteractive; thread.start()
        return true
    }

    /// Whether a modifier key is down, by its own bit, so left and right are told apart.
    static func modifier(_ key: Int, _ flags: CGEventFlags) -> Bool? {
        let bits: [Int: UInt64] = [59: 0x1, 56: 0x2, 60: 0x4, 55: 0x8, 54: 0x10, 58: 0x20, 61: 0x40, 62: 0x2000, 63: 0x800000]
        return bits[key].map { flags.rawValue & $0 != 0 }
    }

    /// True when the event is ours to keep.
    private func handle(_ type: CGEventType, _ event: CGEvent) -> Bool {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput { if let tap { CGEvent.tapEnable(tap: tap, enable: true) }; return false }
        if event.getIntegerValueField(.eventSourceUserData) == Hooks.mark { return false }
        if type != .keyDown && type != .keyUp && type != .flagsChanged { vk_touched(); return false }
        let key = Int(event.getIntegerValueField(.keyboardEventKeycode))
        let pressed = type == .keyDown || type == .flagsChanged && Hooks.modifier(key, event.flags) == true
        if let c = capture { if !pressed { capture = nil; DispatchQueue.main.async { c(key) } }; return true }
        if key == Settings.key && key != 57 {
            if pressed != down { down = pressed; vk_key(pressed ? 1 : 0) }
            return true
        }
        if type == .keyDown { vk_touched() }
        return false
    }

    static func name(_ key: Int) -> String {
        let names = [61: "Right Option", 58: "Left Option", 54: "Right Command", 55: "Left Command", 62: "Right Control", 59: "Left Control", 60: "Right Shift", 56: "Left Shift", 63: "Fn", 36: "Return", 48: "Tab", 49: "Space", 53: "Escape", 51: "Delete", 117: "Forward Delete", 115: "Home", 119: "End", 116: "Page Up", 121: "Page Down",
                     122: "F1", 120: "F2", 99: "F3", 118: "F4", 96: "F5", 97: "F6", 98: "F7", 100: "F8", 101: "F9", 109: "F10", 103: "F11", 111: "F12", 105: "F13", 107: "F14", 113: "F15", 106: "F16", 64: "F17", 79: "F18", 80: "F19"]
        if let n = names[key] { return n }
        guard let source = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(), let p = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData) else { return "Key \(key)" }
        let data = Unmanaged<CFData>.fromOpaque(p).takeUnretainedValue() as Data
        var dead: UInt32 = 0, chars = [UniChar](repeating: 0, count: 4), n = 0
        let ok = data.withUnsafeBytes { UCKeyTranslate($0.bindMemory(to: UCKeyboardLayout.self).baseAddress!, UInt16(key), UInt16(kUCKeyActionDisplay), 0, UInt32(LMGetKbdType()), OptionBits(kUCKeyTranslateNoDeadKeysBit), &dead, 4, &n, &chars) }
        return ok == noErr && n > 0 ? String(utf16CodeUnits: chars, count: n).uppercased() : "Key \(key)"
    }
}

/// Types into the app in front, and stops the moment another one is.
enum Typer {
    private static let source: CGEventSource? = { let s = CGEventSource(stateID: .privateState); s?.localEventsSuppressionInterval = 0; return s }()

    static func target() -> Int64 { Int64(NSWorkspace.shared.frontmostApplication?.processIdentifier ?? 0) }

    /// In a spreadsheet an arrow key leaves the cell, so there corrections go the long way round.
    static func arrows() -> Bool {
        guard let app = NSWorkspace.shared.frontmostApplication else { return true }
        if ["com.apple.iWork.Numbers", "com.apple.Numbers", "com.microsoft.Excel", "org.libreoffice.script"].contains(app.bundleIdentifier ?? "") { return false }
        var window: CFTypeRef?, title: CFTypeRef?
        let ax = AXUIElementCreateApplication(app.processIdentifier)
        if AXUIElementCopyAttributeValue(ax, kAXFocusedWindowAttribute as CFString, &window) == .success, let w = window, AXUIElementCopyAttributeValue(w as! AXUIElement, kAXTitleAttribute as CFString, &title) == .success, let t = title as? String { return !t.contains("Google Sheets") && !t.contains("Excel") }
        return true
    }

    static func step(_ window: Int64, _ move: Int, _ count: Int, _ text: String) -> Bool {
        if move == 4 { usleep(UInt32(count) * 1000); return target() == window }
        // A held Command would turn letters into shortcuts, so wait for it to come up.
        for _ in 0..<100 { let f = CGEventSource.flagsState(.hidSystemState); if f.intersection([.maskCommand, .maskControl, .maskShift, .maskAlternate]).isEmpty || Hooks.modifier(Settings.key, CGEventFlags(rawValue: ~0)) != nil { break }; usleep(10_000) }
        guard target() == window else { return false }
        if move == 3 {
            var part: [UniChar] = []
            for c in text { let u = Array(String(c).utf16); if part.count + u.count > 18 { type(part); part = []; if target() != window { return false } }; part += u }
            if !part.isEmpty { type(part) }
            return true
        }
        let key = CGKeyCode([123, 124, 51][move])
        for i in 0..<count { press(key) ; if i % 32 == 31 { usleep(1000); if target() != window { return false } } }
        return true
    }

    private static func post(_ key: CGKeyCode, _ down: Bool, _ chars: [UniChar]?) {
        guard let e = CGEvent(keyboardEventSource: source, virtualKey: key, keyDown: down) else { return }
        e.flags = []; e.setIntegerValueField(.eventSourceUserData, value: Hooks.mark)
        if let chars { e.keyboardSetUnicodeString(stringLength: chars.count, unicodeString: chars) }
        e.post(tap: .cgSessionEventTap)
    }
    private static func press(_ key: CGKeyCode) { post(key, true, nil); post(key, false, nil) }
    private static func type(_ chars: [UniChar]) { post(0, true, chars); post(0, false, chars); usleep(1500) }
}
