<p align="center"><img src="docs/header.png" alt="Voicekey. Hold a key and talk. Your words appear where you type." width="100%"></p>

Voicekey types what you say into any program, while you are still talking. It runs on your own computer.

<p align="center"><img src="docs/demo.gif" alt="Words appearing in a text box while someone talks" width="760"></p>

## Start here

### Windows

1. Download **Voicekey-Setup.exe** from [Releases](https://github.com/xattribution/voicekey/releases/latest) and run it.
2. Press **Download** once to get the speech model (0.5 GB).
3. Click into any text box, hold **Right Ctrl**, talk, and let go.

### Mac

1. Download **Voicekey.dmg** from [Releases](https://github.com/xattribution/voicekey/releases/latest), open it, and drag Voicekey to Applications.
2. Open Voicekey, allow the two permissions it asks for, and press **Download** once.
3. Click into any text box, hold **Right Option**, talk, and let go.

## The key

<p align="center"><img src="docs/keys.png" alt="Hold: talk, then let go. Double tap: stays on until you tap again. Single tap: does nothing." width="100%"></p>

Any other key, or a mouse click, also stops it and leaves the text as it is.

## Cleaning up

<p align="center"><img src="docs/cleanup.png" alt="Ums, repeats and things you take back are left out" width="100%"></p>

## Settings

Click the Voicekey icon by the clock on Windows, or in the menu bar on a Mac. The icon is red while it listens.

| Setting | What it does |
|---|---|
| Dictation key | Use another key |
| Microphone | Pick which one listens |
| Clean up what I say | Leave out ums, repeats and things you take back |
| My words | Names and terms, one per line, spelled the way you want them typed |
| Start with Windows / Open at login | Have it ready after you sign in |

## Uninstall

- **Windows:** open Settings, then Apps, then Installed apps. Find Voicekey and choose Uninstall. It removes the app, your settings and the speech model. Untick the second box to keep your settings and the model.
- **Mac:** click the Voicekey icon in the menu bar and choose **Uninstall**.

## Needs

| | Windows | Mac |
|---|---|---|
| System | Windows 10 or 11, 64-bit | macOS 14 or newer, Apple silicon |
| Speed | Faster with a graphics card (Vulkan); also runs on the processor | Uses the built-in graphics |
| Language | English | English |

On Windows, run Voicekey as administrator to type into programs that run as administrator.

## Resources it uses

Measured on Windows with an NVIDIA RTX 4090.

| | Graphics memory | Main memory |
|---|---|---|
| Talking | about 1 GB | about 400 MB |
| Three minutes after you stop | 0 | about 120 MB |

The next time you press the key, the model takes about 0.7 seconds to load. It records during that time, so your first words are kept.

## Technical

- **Speech:** NVIDIA Parakeet Unified English 0.6B (Q4_K_M, 477 MB) through [transcribe.cpp](https://github.com/handy-computer/transcribe.cpp), on Vulkan or Metal. On Windows it runs in a helper process that closes when idle.
- **Typing:** a word is shown once two readings agree on it. Corrections change only the letters that differ.
- **Cleanup:** a 14 MB word tagger trained for this app. It marks words to leave out and cannot add any. See [training](training).
- **Files:** settings, the speech model and a log are in `%LOCALAPPDATA%\Voicekey` or `~/Library/Application Support/Voicekey`. The log holds word counts and timings, without what you said.

| Folder | Holds |
|---|---|
| `Core` | Everything both versions share: listening, cleanup, typing decisions |
| `App` | The Windows app (C#, WPF) |
| `Mac` | The Mac app (Swift) |
| `Test` | Logic tests |

### Build it

- **Windows:** in Git Bash with the .NET 10 SDK and NSIS 3, run `./build.sh nosign`.
- **Mac:** with Xcode and the .NET 10 SDK, run `Mac/build.sh`.
- **Tests:** `dotnet run --project Test`
- **Speed test** on a 16 kHz mono WAV: `Voicekey.exe --selftest out.txt file.wav`

Voicekey is open source under the [MIT license](LICENSE). Parts made by others are listed in [NOTICES.md](NOTICES.md).
