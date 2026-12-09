# Mac App Store submission

VideoScrap 2000 1.5 includes a separate App Store packaging script. The signed and notarized DMGs on GitHub provide direct installation. App Store Connect uses a Store-signed installer package.

## Prepare your Apple account

1. Sign in to Xcode on your Mac with your Apple Developer Program account.
2. In Certificates, Identifiers & Profiles, register the explicit macOS bundle ID **de.gruetze-software.VideoScrap2000**.
3. Create an **Apple Distribution** or **Mac App Distribution** application certificate, plus a **Mac Installer Distribution** certificate. Generate the certificate requests on that Mac so their private keys remain in its keychain.
4. Create a **Mac App Store Connect** distribution profile for that bundle ID and application certificate, and download the .provisionprofile file.
5. In App Store Connect, use the macOS app record with that bundle ID and version **1.5.6**.

See Apple's instructions for [certificates](https://developer.apple.com/help/account/certificates/certificates-overview), [profiles](https://developer.apple.com/help/account/provisioning-profiles/create-an-app-store-provisioning-profile) and [Store packaging](https://developer.apple.com/documentation/xcode/packaging-mac-software-for-distribution).

## Build the upload package

### GitHub Actions (recommended)

One-time setup on the Mac that holds your Store certificates:

1. Open **Keychain Access → login → My Certificates**. Export the **Apple Distribution** certificate used by your provisioning profile, including its private key, as `application.p12`. If there are several certificates, use the one matching your profile. Export **3rd Party Mac Developer Installer** (Mac Installer Distribution), including its private key, as `installer.p12`. Use the same non-empty export password for both files. Do not use the Developer ID certificate used for DMGs.
2. Open [repository Actions secrets](https://github.com/gruetze-software/VideoScrap2000/settings/secrets/actions) and add these four **repository secrets**. Keep the P12 files, password and profile out of commits and workflow artifacts.

| Secret | Value |
| --- | --- |
| `MAC_APP_STORE_APPLICATION_P12_BASE64` | Base64-encoded `application.p12` |
| `MAC_APP_STORE_INSTALLER_P12_BASE64` | Base64-encoded `installer.p12` |
| `MAC_APP_STORE_CERTIFICATE_PASSWORD` | The export password shared by both P12 files |
| `MAC_APP_STORE_PROFILE_BASE64` | Base64-encoded `VideoScrap2000_App_Store.provisionprofile` |

On your Mac, copy each file's Base64 value to the clipboard and paste it into its corresponding secret:

```sh
base64 -i "$HOME/Downloads/application.p12" | pbcopy
base64 -i "$HOME/Downloads/installer.p12" | pbcopy
base64 -i "$HOME/Downloads/VideoScrap2000_App_Store.provisionprofile" | pbcopy
```

Run each command separately and save its secret before running the next command. Enter the P12 password directly as the password secret. This follows [GitHub's certificate setup guidance](https://docs.github.com/en/actions/how-tos/deploy/deploy-to-third-party-platforms/sign-xcode-applications).

3. Open [Build Mac App Store package](https://github.com/gruetze-software/VideoScrap2000/actions/workflows/mac-app-store.yml), select **Run workflow → main**, and leave **Require Store signing secrets and produce a Transporter PKG** enabled. The build number comes from `VideoScrapBuildNumber` in the repository's `Directory.Build.props`, shared by Windows, Linux and macOS. It uses `YYMM.day.counter`, for example `2612.7.1` for the first source build on 7 December 2026. Increment the counter for a changed source revision on the same day. Rebuilding the same revision keeps the same number; uploading another build to Apple requires a new number committed with the source changes.
4. After the workflow succeeds, download **Mac-App-Store-PKG-universal**, extract it, and upload **VideoScrap2000-1.5.6-universal-store.pkg** using Transporter. The artifact also includes a SHA-256 checksum. This creates the signed package; it does not upload it to Apple automatically.

Release builds also create the signed PKG once all four secrets are configured. Until then, they continue to build only the Store input with an explicit warning. Partially configured secrets fail the Store job rather than silently omitting the package. Store PKGs and input ZIPs remain separate Actions artifacts and are excluded from public release downloads.

The runner imports certificates into a temporary keychain, selects Store identities with private keys, and removes the keychain and decoded credentials after success or failure. The existing packaging checks verify the application signing certificate against the provisioning profile, sandbox entitlements, readable permissions, quarantine attributes and the final package's signatures.

### Sign locally on your Mac

The workflow also provides **Mac-App-Store-input-universal** for local signing. Download and extract it, verify the ZIP against the included SHA-256 checksum, and obtain the same source revision on your Mac. This universal input includes native ARM64 and x86_64 code in the executable and all native libraries. The workflow builds both single-file inputs, merges their Mach-O binaries, verifies matching resources and versions, and starts both architectures before Store signing. Intel startup is checked under Rosetta on the Apple Silicon runner; native Intel and TestFlight testing remain necessary. The public release ZIP uses a multi-file runtime and must not be used for Store signing: it can abort during sandboxed AppKit initialization ([upstream report](https://github.com/AvaloniaUI/Avalonia/issues/6529)).

Confirm the exact application identity with **security find-identity -v -p codesigning**, and the installer identity in Keychain Access. Substitute the real names and profile path below.

    export MAC_APP_STORE_APPLICATION_IDENTITY='Apple Distribution: YOUR NAME (TEAMID)'
    export MAC_APP_STORE_INSTALLER_IDENTITY='3rd Party Mac Developer Installer: YOUR NAME (TEAMID)'
    bash scripts/package-mac-app-store.sh \
      "$HOME/Downloads/VideoScrap2000-1.5.6-osx-universal-store-input.zip" \
      "$HOME/Downloads/VideoScrap2000_App_Store.provisionprofile" \
      "$HOME/Downloads/VideoScrap2000-1.5.6-universal-store.pkg"

The release workflow also builds this Store input automatically, using the same build number as the other platforms. It remains an Actions artifact, separate from the public downloads. The Store signing script preserves the input's build number, checks the profile's bundle ID and expiry, embeds the profile, enables App Sandbox, signs native code and the app, and generates the signed .pkg. It preserves the helper entitlements, readable file permissions, certificate checks and quarantine removal required by the previous TestFlight fixes. Signing identities must have their private keys in your Mac's keychain.

The Store variant enables outgoing network access and read/write access to folders chosen through the system picker. Security-scoped bookmarks preserve access to configured library folders after restart. GitHub update checks are hidden.

## Test and submit

1. Use Apple's **Transporter** app to upload the generated .pkg to App Store Connect.
2. Wait for processing, resolve any validation messages, then distribute through **TestFlight**.
3. Select movie and TV folders in Settings. Test reading and saving NFOs, artwork, actor portraits, technical media data and access to network shares. Restart the app and verify access to the same folders. Test opening artwork and videos in another app.
4. Complete screenshots, description, support URL, privacy policy, App Privacy, content rights and age ratings using actual app behaviour.
5. Explain in review notes that users select their own media folders and that the app writes metadata and images beside those media files. Settings includes a bundled demo.
6. Select the tested build and submit it for review.

Store signing, App Store validation and macOS sandbox behaviour still require testing with your new certificates. The existing DMG tests cover direct distribution. Keep the Store package for submission.

For another upload of the same marketing version, increment `VideoScrapBuildNumber` in `Directory.Build.props` and rebuild the Store input from that source revision. Do not edit the number during signing: the app, Windows Store package and macOS bundle must identify the same source build. The marketing version, such as 1.5.6, remains separate. The build number is displayed in About and diagnostic log exports; portable packages include it in `build-info.json` and their manifests. Windows Store package identities use the shared number followed by `.0`, as required by the Store.
