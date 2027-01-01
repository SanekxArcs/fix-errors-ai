#!/usr/bin/env bash
# Builds libtinyasr_jni.so into out/, where the app's build picks it up if it is there.
# Needs Rust with the two Android targets, and ANDROID_NDK_HOME.
set -euo pipefail
cd "$(dirname "$0")"
: "${ANDROID_NDK_HOME:?Set ANDROID_NDK_HOME to the Android NDK folder}"
case "$(uname -s)" in
  Linux) host=linux-x86_64 ext= ;;
  Darwin) host=darwin-x86_64 ext= ;;
  *) host=windows-x86_64 ext=.cmd ;;
esac
bin="$ANDROID_NDK_HOME/toolchains/llvm/prebuilt/$host/bin"
export CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER="$bin/aarch64-linux-android26-clang$ext"
export CARGO_TARGET_X86_64_LINUX_ANDROID_LINKER="$bin/x86_64-linux-android26-clang$ext"
# Android 15 and newer can use 16 KB memory pages.
export RUSTFLAGS="-C link-arg=-Wl,-z,max-page-size=16384"
for pair in aarch64-linux-android:arm64-v8a x86_64-linux-android:x86_64; do
  cargo build --release --locked --target "${pair%%:*}"
  mkdir -p "out/${pair##*:}"
  cp "${CARGO_TARGET_DIR:-target}/${pair%%:*}/release/libtinyasr_jni.so" "out/${pair##*:}/"
done
