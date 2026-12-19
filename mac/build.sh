#!/bin/bash
# Builds Pdfmark.app: first the engine (../core, Rust), then the Swift package.
#
#   ./build.sh              test, then build into ./build/Pdfmark.app
#   ./build.sh --run        build, then open the app
#   ./build.sh --install    build, copy to /Applications, then open it
#   ./build.sh --zip        build, then make ../dist/Pdfmark-<version>-mac.zip for a release
#
#   PDFMARK_UNIVERSAL=1    one app for both Apple silicon and Intel Macs (used for releases)
#   PDFMARK_VERSION=1.2.0  the version shown in the app (default: the one in Resources/Info.plist)
#   SKIP_TESTS=1            don't run the tests first
#
# Needs Rust (rustup.rs) and Xcode's command line tools. An Intel or universal build also needs
# nasm (brew install nasm) for the JPEG encoder's fast paths.
#
# The app is signed ad-hoc ("-"). It isn't notarised, so the first open needs right-click > Open
# (or System Settings > Privacy & Security > Open Anyway). See the README.

set -euo pipefail
cd "$(dirname "$0")"

APP_NAME="Pdfmark"
BUILD_DIR="build"
APP="$BUILD_DIR/$APP_NAME.app"
export MACOSX_DEPLOYMENT_TARGET=14.0

echo "→ Building the engine (Rust)…"
mkdir -p .rust
if [[ "${PDFMARK_UNIVERSAL:-}" == "1" ]]; then
    rustup target add aarch64-apple-darwin x86_64-apple-darwin >/dev/null
    for target in aarch64-apple-darwin x86_64-apple-darwin; do
        cargo build --manifest-path ../Cargo.toml -p pdfmark-core --release --target "$target"
    done
    lipo -create -output .rust/libpdfmark_core.a \
        ../target/aarch64-apple-darwin/release/libpdfmark_core.a \
        ../target/x86_64-apple-darwin/release/libpdfmark_core.a
    ARCH_FLAGS=(--arch arm64 --arch x86_64)
else
    cargo build --manifest-path ../Cargo.toml -p pdfmark-core --release
    cp ../target/release/libpdfmark_core.a .rust/libpdfmark_core.a
    ARCH_FLAGS=()
fi

if [[ "${SKIP_TESTS:-}" != "1" ]]; then
    echo "→ Testing (the cases in shared/tests, and the engine)…"
    swift test
fi

echo "→ Compiling (release)…"
swift build -c release --product "$APP_NAME" ${ARCH_FLAGS[@]+"${ARCH_FLAGS[@]}"}
BIN_DIR="$(swift build -c release ${ARCH_FLAGS[@]+"${ARCH_FLAGS[@]}"} --show-bin-path)"

echo "→ Assembling $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN_DIR/$APP_NAME" "$APP/Contents/MacOS/$APP_NAME"
cp -X Resources/Info.plist "$APP/Contents/Info.plist"
if [[ -n "${PDFMARK_VERSION:-}" ]]; then
    /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $PDFMARK_VERSION" "$APP/Contents/Info.plist"
fi

# The tools and strings shared with the Windows app.
mkdir -p "$APP/Contents/Resources/shared/strings"
cp ../shared/*.json "$APP/Contents/Resources/shared/"
cp ../shared/strings/*.json "$APP/Contents/Resources/shared/strings/"
cp ../LICENSE "$APP/Contents/Resources/LICENSE.txt"
cp ../THIRD_PARTY_NOTICES.md "$APP/Contents/Resources/THIRD_PARTY_NOTICES.md"

echo "→ Making the app icon"
ICONSET="$BUILD_DIR/AppIcon.iconset"
rm -rf "$ICONSET"
mkdir -p "$ICONSET"
for size in 16 32 128 256 512; do
    sips -z $size $size Resources/AppIcon.png --out "$ICONSET/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z $double $double Resources/AppIcon.png --out "$ICONSET/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"
rm -rf "$ICONSET"

xattr -cr "$APP"
echo "→ Signing ad-hoc"
codesign --force --deep --sign "${SIGN_IDENTITY:--}" "$APP"

echo "✓ Built $APP"

case "${1:-}" in
    --run)
        open "$APP"
        ;;
    --install)
        osascript -e "quit app \"$APP_NAME\"" >/dev/null 2>&1 || true
        rm -rf "/Applications/$APP_NAME.app"
        ditto --noextattr "$APP" "/Applications/$APP_NAME.app"
        open "/Applications/$APP_NAME.app"
        echo "✓ Installed /Applications/$APP_NAME.app"
        ;;
    --zip)
        VERSION="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$APP/Contents/Info.plist")"
        mkdir -p ../dist
        ZIP="../dist/$APP_NAME-$VERSION-mac.zip"
        rm -f "$ZIP"
        ditto -c -k --keepParent "$APP" "$ZIP"
        echo "✓ Packaged $ZIP"
        ;;
esac
