#!/usr/bin/env bash
# Import Store identities into a temporary keychain, then create the Transporter package.
set +x
set -euo pipefail
[[ $(uname -s) == Darwin && $# == 2 ]] || {
  echo 'Usage on macOS: build-mac-app-store-signed.sh STORE_INPUT.zip OUTPUT.pkg' >&2; exit 2;
}
ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
for name in MAC_APP_STORE_APPLICATION_P12_BASE64 MAC_APP_STORE_INSTALLER_P12_BASE64 MAC_APP_STORE_CERTIFICATE_PASSWORD MAC_APP_STORE_PROFILE_BASE64 RUNNER_TEMP; do
  [[ -n ${!name:-} ]] || { echo "Missing Store signing setting: $name" >&2; exit 1; }
done
umask 077
ORIGINAL_KEYCHAINS=()
while IFS= read -r keychain; do
  keychain=${keychain#*\"}
  keychain=${keychain%\"*}
  [[ -z "$keychain" ]] || ORIGINAL_KEYCHAINS+=("$keychain")
done < <(security list-keychains -d user)
WORK=$(mktemp -d "$RUNNER_TEMP/videoscrap-store-signing.XXXXXX")
KEYCHAIN="$WORK/store.keychain-db"
cleanup() {
  security list-keychains -d user -s "${ORIGINAL_KEYCHAINS[@]}" >/dev/null 2>&1 || true
  security delete-keychain "$KEYCHAIN" >/dev/null 2>&1 || true
  rm -rf -- "$WORK"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
printf '%s' "$MAC_APP_STORE_APPLICATION_P12_BASE64" | base64 --decode > "$WORK/application.p12"
printf '%s' "$MAC_APP_STORE_INSTALLER_P12_BASE64" | base64 --decode > "$WORK/installer.p12"
printf '%s' "$MAC_APP_STORE_PROFILE_BASE64" | base64 --decode > "$WORK/store.provisionprofile"
KEYCHAIN_PASSWORD=$(openssl rand -hex 32)
security create-keychain -p "$KEYCHAIN_PASSWORD" "$KEYCHAIN"
security set-keychain-settings -lut 21600 "$KEYCHAIN"
security unlock-keychain -p "$KEYCHAIN_PASSWORD" "$KEYCHAIN"
security list-keychains -d user -s "$KEYCHAIN" "${ORIGINAL_KEYCHAINS[@]}"
for certificate in application installer; do
  security import "$WORK/$certificate.p12" -P "$MAC_APP_STORE_CERTIFICATE_PASSWORD" \
    -t cert -f pkcs12 -k "$KEYCHAIN" -T /usr/bin/codesign -T /usr/bin/productbuild
done
security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$KEYCHAIN_PASSWORD" "$KEYCHAIN" >/dev/null
MAC_APP_STORE_APPLICATION_IDENTITY=$(security find-identity -v -p codesigning "$KEYCHAIN" |
  awk '/"(Apple Distribution|3rd Party Mac Developer Application|Mac App Distribution):/{print $2}')
MAC_APP_STORE_INSTALLER_IDENTITY=$(security find-identity -v -p basic "$KEYCHAIN" |
  awk '/"(3rd Party Mac Developer Installer|Mac Installer Distribution):/{print $2}')
[[ "$MAC_APP_STORE_APPLICATION_IDENTITY" =~ ^[[:xdigit:]]{40}$ && "$MAC_APP_STORE_INSTALLER_IDENTITY" =~ ^[[:xdigit:]]{40}$ ]] || {
  echo 'Expected one valid Store application identity and one Store installer identity, including private keys.' >&2; exit 1;
}
export MAC_APP_STORE_APPLICATION_IDENTITY MAC_APP_STORE_INSTALLER_IDENTITY
unset MAC_APP_STORE_APPLICATION_P12_BASE64 MAC_APP_STORE_INSTALLER_P12_BASE64 MAC_APP_STORE_CERTIFICATE_PASSWORD MAC_APP_STORE_PROFILE_BASE64 KEYCHAIN_PASSWORD
bash "$ROOT/scripts/package-mac-app-store.sh" "$1" "$WORK/store.provisionprofile" "$2"
shasum -a 256 "$2" > "$2.sha256"
