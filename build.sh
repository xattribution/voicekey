#!/bin/sh
# Builds dist/Voicekey.exe. Run in Git Bash on Windows with the .NET 10 SDK.
#   ./build.sh          build and sign
#   ./build.sh nosign   build only
set -eu
cd "$(dirname "$0")"
wheel=transcribe_cpp_native-0.6.0-py3-none-win_amd64.whl
sum=962831b15077339d2b2fbf3a70d8ade163e67941577f5ffbee3797e5a7d20d4f
if [ ! -f native/transcribe.dll ]; then
	mkdir -p native
	curl -fsSL -o "native/$wheel" "https://files.pythonhosted.org/packages/c1/f5/ec28c26e2b922bf108620beff7526b222820f6ed9608ab3216de38f7cb8f/$wheel"
	[ "$(sha256sum "native/$wheel" | cut -d' ' -f1)" = "$sum" ] || { echo "The speech engine download does not match its SHA-256" >&2; rm -rf native; exit 1; }
	# Windows' own tar reads zip files, and unlike unzip it is on every PC.
	"$(cygpath "$SYSTEMROOT")/System32/tar.exe" -xf "native/$wheel" -C native --strip-components 2 'transcribe_cpp_native/_native/*.dll'
	rm "native/$wheel"
	[ "${1:-}" = nosign ] || tools/sign.sh native/*.dll
fi
rm -rf dist
dotnet publish App/App.csproj -c Release -o dist --nologo -v q
[ "${1:-}" = nosign ] || tools/sign.sh dist/Voicekey.exe
# Signing in place on a network share drops the right to run the file. Take the folder's rights again.
MSYS_NO_PATHCONV=1 icacls 'dist\Voicekey.exe' /reset >/dev/null
ls -l dist/Voicekey.exe
