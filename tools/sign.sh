#!/bin/sh
# Signs Windows files with Azure Artifact Signing: tools/sign.sh FILE [FILE ...]
# Same signing account and settings file as Clerk and Quartermaster. Needs Java 17 or newer.
# Settings come from the environment, ~/.config/clerk/sign.env or ~/.config/quartermaster/sign.env.
# Never print that file or put it in a repo.
set -eu
[ "$#" -ge 1 ] || { echo "usage: tools/sign.sh FILE [FILE ...]" >&2; exit 2; }
for env_file in "$HOME/.config/clerk/sign.env" "$HOME/.config/quartermaster/sign.env"; do
	if [ -f "$env_file" ]; then set -a; . "$env_file"; set +a; break; fi
done
for v in AZURE_TENANT_ID AZURE_CLIENT_ID AZURE_CLIENT_SECRET QM_SIGN_ENDPOINT QM_SIGN_ALIAS; do
	eval "val=\${$v:-}"
	[ -n "$val" ] || { echo "sign.sh: $v is not set" >&2; exit 2; }
done
jsign_version=7.6
jsign_sha256=6cf58aa080e7ff82656f320cff8d4a3bff30408df8766806dcba3740dd839fa5
cache="${XDG_CACHE_HOME:-$HOME/.cache}/quartermaster"
jar="$cache/jsign-$jsign_version.jar"
if [ ! -f "$jar" ]; then
	mkdir -p "$cache"
	curl -fsSL -o "$jar.part" "https://github.com/ebourg/jsign/releases/download/$jsign_version/jsign-$jsign_version.jar"
	mv "$jar.part" "$jar"
fi
[ "$(sha256sum "$jar" | cut -d' ' -f1)" = "$jsign_sha256" ] || { echo "sign.sh: $jar does not match its SHA-256" >&2; exit 1; }
java -jar "$jar" --storetype TRUSTEDSIGNING --keystore "$QM_SIGN_ENDPOINT" --alias "$QM_SIGN_ALIAS" \
	--tsaurl http://timestamp.acs.microsoft.com --tsmode RFC3161 --name Voicekey "$@"
