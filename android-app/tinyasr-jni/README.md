# TinyASR for the Android app

A small bridge between the app and [TinyASR](https://github.com/dkaraush/tinyasr), the offline speech recognition used by Telegram.

TinyASR and its models are licensed under GPL-3.0-or-later, while this app is MIT. So the library is **not** part of the app or its releases: an APK that contains it may only be passed on under the terms of the GPL.

To use it in your own build:

```bash
rustup target add aarch64-linux-android x86_64-linux-android
ANDROID_NDK_HOME=/path/to/ndk ./build.sh
```

The libraries go to `out/`, which Git ignores. The app's Gradle build adds them when they are there. Without them everything else works, and TinyASR is shown as not included.
