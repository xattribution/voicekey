import AppKit

if let i = CommandLine.arguments.firstIndex(of: "--selftest"), CommandLine.arguments.count > i + 1 {
    Core.shared.open()
    let r = vk_selftest(CommandLine.arguments[i + 1]); fflush(stdout); _exit(r)
}
if let i = CommandLine.arguments.firstIndex(of: "--picture"), CommandLine.arguments.count > i + 1 {
    MainActor.assumeIsolated { Pictures.save(to: CommandLine.arguments[i + 1]) }
    exit(0)
}
let app = NSApplication.shared
let delegate = MainActor.assumeIsolated { AppDelegate() }
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
