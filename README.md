# Voicekey

Press a key, talk, and the words are typed wherever your cursor is. It runs on your own PC.

## Start here

1. Run `Voicekey.exe`.
2. Press **Download** once. This gets the speech model (0.5 GB).
3. Click into any text box, press **Right Ctrl**, talk, and press **Right Ctrl** again.

## Using it

- Text appears while you talk and corrects itself as it hears more. When you stop, the whole thing gets one last correction.
- Any other key, or a mouse click, ends dictation and leaves the text as it is.
- Click the tray icon for settings: the key, the microphone, your own words, leaving out "um" and "uh", and starting with Windows.
- Under **My words**, add names and terms one per line, spelled the way you want them typed.

## Needs

- Windows 10 or 11, 64-bit.
- Any graphics card with a Vulkan driver makes it faster. It also runs on the processor alone.
- To type into a program that runs as administrator, run Voicekey as administrator too.

## Technical

- Speech model: NVIDIA Parakeet Unified English 0.6B (Q4_K_M, 477 MB), through [transcribe.cpp](https://github.com/handy-computer/transcribe.cpp) 0.6.0.
- Settings, the model and a log are in `%LOCALAPPDATA%\Voicekey`. The log holds word counts and timings, not what you said.
- Build and sign in Git Bash with the .NET 10 SDK and Java 17: `./build.sh`. Without signing: `./build.sh nosign`.
- Logic tests: `dotnet run --project Test`.
- Speed test on real recordings (16 kHz mono WAV): `Voicekey.exe --selftest out.txt file.wav`.
