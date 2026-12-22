# Agent notes

Fix Errors AI for Android: Kotlin, Jetpack Compose, one `app` module. It lives in `android-app/` of the shared repository; run the commands below from this folder. Android releases use plain `vX.Y.Z` tags, because installed versions up to 1.7.0 only understand those. Releases of the other apps must use their own prefix (`windows-v…`, `extension-v…`) and `gh release create --latest=false`. The user installs it from this repository's GitHub Releases, and the app updates itself from them (Settings → Updates, `app/src/main/java/com/sanekxarcs/fixerrors/update/Updater.kt`).

## Build and test

```sh
./gradlew testDebugUnitTest assembleDebug
```

On the owner's Windows machine `java` is not on PATH. Use Android Studio's JDK:

```sh
export JAVA_HOME="/c/Program Files/Android/Android Studio/jbr"
```

## Making a release

Do this whenever the user asks for a release ("make a release", "зроби реліз", "publish a new version", "bump the version"). Their request is the permission to commit, tag and push to `main`. Don't release on your own initiative.

1. **Pick the version.** Find the latest one with `git tag -l 'v*' --sort=-v:refname | head -1`, then raise it:
   - new feature: minor (`v1.2.0` → `v1.3.0`)
   - fixes only: patch (`v1.2.0` → `v1.2.1`)
   - use the exact version if the user named one.

   The tag must look like `vX.Y.Z` (three numbers). `app/build.gradle.kts` turns it into versionName `X.Y.Z` and versionCode `X*10000 + Y*100 + Z`. A tag in any other format falls back to the default version and Android will refuse the update.
2. **Update the defaults** for local builds in `app/build.gradle.kts`: the `?: <code>` and `?: "<name>"` fallbacks on `versionCode` / `versionName`, to the same version.
3. **Check:** run the tests and the debug build (above). Don't release if they fail; report the error instead.
4. **Commit** any uncommitted work the user wants in the release, plus the version bump, on `main`. Write the commit message in English, in plain language.
5. **Tag and push:**
   ```sh
   git tag vX.Y.Z
   git push origin main vX.Y.Z
   ```
6. **Wait for CI** (`.github/workflows/android.yml` in the repository root, "Android"). Find the run started by the tag with `gh run list -L 3` and wait for it with `gh run watch <id> --exit-status`.
7. **Verify** the release has the APK:
   ```sh
   gh release view vX.Y.Z --json assets --jq '.assets[].name'   # fix-errors-ai.apk
   curl -s 'https://api.github.com/repos/SanekxArcs/fix-errors-ai/releases?per_page=100' | grep tag_name
   ```
   The second command makes the same request without logging in that the app makes. The new tag must be in the list.
8. **Report** to the user: the version, the release link, and what changed. Tell them to update from Settings → Updates → Check for updates.

### If something goes wrong

- **CI passed but no release appeared:** the signing secrets (`KEYSTORE_BASE64`, `KEYSTORE_PASSWORD`, `KEY_ALIAS`) are missing. The workflow skips publishing a debug-signed APK on purpose. Tell the user; don't work around it.
- **CI failed:** read the log with `gh run view <id> --log-failed`, fix the problem, then move the tag to the fixed commit (`git tag -f vX.Y.Z && git push -f origin vX.Y.Z`). Only do this when no release was published for that tag. Otherwise use the next patch version.
- **The `curl` check returns 404:** the repository is private again. The app can't see releases then. Tell the user; making it public is their decision.

## Don't

- Don't touch, regenerate or commit `release.p12` or `keystore.properties`. Every release must be signed with this same key, or installed apps can never be updated again.
- Don't reuse or lower a version number, and don't delete published releases unless the user asks.
- Don't publish an APK built locally. Releases come only from CI.
