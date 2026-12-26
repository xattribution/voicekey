#!/bin/sh
# Builds dist-mac/Voicekey.app and dist-mac/Voicekey.dmg. Run on a Mac with Apple silicon, Xcode and the .NET 10 SDK.
#   Mac/build.sh                 build only, signed for this Mac
#   SIGN="Developer ID Application: ..." Mac/build.sh     also sign for other Macs
# With NOTARY_KEY, NOTARY_KEY_ID and NOTARY_ISSUER set, Apple checks (notarizes) it too.
set -eu
cd "$(dirname "$0")"; root=$(cd .. && pwd); out="$root/dist-mac"; app="$out/Voicekey.app"; c="$app/Contents"
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$root/App/App.csproj")
sign=${SIGN:--}; dotnet=${DOTNET:-dotnet}
if [ ! -f native/libtranscribe.dylib ]; then
	mkdir -p native; curl -fsSL -o native/w.zip "https://files.pythonhosted.org/packages/83/61/045b4540cae41707f09c71b584cf2dfcca9662b874f48fe8ce8a082fba6d/transcribe_cpp_native-0.6.0-py3-none-macosx_11_0_arm64.whl"
	[ "$(shasum -a 256 native/w.zip | cut -d' ' -f1)" = cd55e62b8f164acb44d2a097c1b45ae919d37d819f2b6d86150b08bef44595f8 ] || { echo "The speech engine download does not match its SHA-256" >&2; rm -rf native; exit 1; }
	unzip -qo -j native/w.zip 'transcribe_cpp_native/_native/*.dylib' -d native; rm native/w.zip
fi
rm -rf "$out"; mkdir -p "$c/MacOS" "$c/Frameworks" "$c/Resources"
"$dotnet" publish Bridge/Bridge.csproj -c Release -o "$out/bridge" --nologo -v q
cp native/*.dylib "$out"/bridge/*.dylib "$c/Frameworks/"
install_name_tool -id @rpath/VoicekeyCore.dylib "$c/Frameworks/VoicekeyCore.dylib"
xcrun swiftc -O -swift-version 5 -target arm64-apple-macos14.0 -import-objc-header Sources/Core.h Sources/*.swift "$c/Frameworks/VoicekeyCore.dylib" \
	-Xlinker -rpath -Xlinker @executable_path/../Frameworks -o "$c/MacOS/Voicekey"
iconutil -c icns voicekey.iconset -o "$c/Resources/voicekey.icns"
cp MenuIcon*.png ../App/cleanup.onnx ../App/cleanup.txt ../App/warmup.wav "$c/Resources/"
sed "s/VERSION/$version/" Info.plist > "$c/Info.plist"
rm -rf "$out/bridge"
# A build signed only for this Mac has no team, so the hardened runtime would refuse its own libraries.
stamp=$([ "$sign" = - ] && echo --timestamp=none || echo --timestamp --options runtime)
for f in "$c"/Frameworks/*.dylib; do codesign --force $stamp -s "$sign" "$f"; done
codesign --force $stamp --entitlements Voicekey.entitlements -s "$sign" "$app"
codesign --verify --deep --strict "$app"
mkdir "$out/dmg"; cp -R "$app" "$out/dmg/"; ln -s /Applications "$out/dmg/Applications"
hdiutil create -quiet -volname Voicekey -srcfolder "$out/dmg" -format UDZO -ov "$out/Voicekey.dmg"; rm -rf "$out/dmg"
if [ "$sign" != - ]; then codesign --force --timestamp -s "$sign" "$out/Voicekey.dmg"; fi
if [ -n "${NOTARY_KEY:-}" ]; then
	xcrun notarytool submit "$out/Voicekey.dmg" --key "$NOTARY_KEY" --key-id "$NOTARY_KEY_ID" --issuer "$NOTARY_ISSUER" --wait
	xcrun stapler staple "$out/Voicekey.dmg"; xcrun stapler staple "$app"
fi
ls -l "$out/Voicekey.dmg"
