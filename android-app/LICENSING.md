# Licences of the Android app

- **The app's own code** is under the [MIT licence](../LICENSE).
- **The APK in the releases** contains [TinyASR](https://github.com/dkaraush/tinyasr), so the APK as a whole is passed on under the [GNU General Public License, version 3](app/src/main/assets/licenses/GPL-3.0.txt) or later. It comes with no warranty.

If you build the app without `tinyasr-jni/out/`, the APK contains no GPL code.

## Source code

Everything needed to build a release is in this repository at the release's tag: the app, the bridge to TinyASR ([`tinyasr-jni`](tinyasr-jni)) and the [GitHub Actions workflow](../.github/workflows/android.yml) that builds both. The exact TinyASR commit is in [`tinyasr-jni/Cargo.toml`](tinyasr-jni/Cargo.toml), and the exact versions of the Rust libraries are in `Cargo.lock`.

## Other people's work

| Part | Licence | In the APK |
| --- | --- | --- |
| [TinyASR](https://github.com/dkaraush/tinyasr) | GPL-3.0-or-later | Yes |
| TinyASR models | GPL-3.0-or-later, includes [Silero VAD](https://github.com/snakers4/silero-vad) (MIT) | No, downloaded from TinyASR's repository on request |
| [jni](https://github.com/jni-rs/jni-rs) and its Rust dependencies | MIT or Apache-2.0 | Yes |
| [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) | Apache-2.0 | Yes |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | MIT | Yes |
| [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) | CC-BY-4.0 | No, downloaded on request |
| AndroidX, Jetpack Compose, Kotlin | Apache-2.0 | Yes |
