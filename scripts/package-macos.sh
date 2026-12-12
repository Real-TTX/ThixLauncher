#!/bin/sh
# Packs a published macOS build into MatLauncher.app, a zip (for the update of installed versions) and a disk image
# (for the first installation: drag MatLauncher into "Programme").
#
#   scripts/package-macos.sh <publish folder> <rid: osx-arm64|osx-x64> <version> <build number> <output folder>
#
# Runs on macOS (iconutil, codesign, ditto, hdiutil). The launcher is a normal app in the Dock with an icon in the menu
# bar; closing its window keeps it running there (Quit in the menu bar or ⌘Q ends it).
# Without an Apple Developer ID the app is signed ad hoc (needed on Apple Silicon); Gatekeeper then asks once
# (right click > Öffnen, or System Settings > Privacy & Security).
set -eu

publish="$1"
rid="$2"
version="$3"
build="$4"
out="$5"

root="$(cd "$(dirname "$0")/.." && pwd)"
arch="${rid#osx-}"
major=$(sed -n 's:.*<MatLauncherMajor>\(.*\)</MatLauncherMajor>.*:\1:p' "$root/Directory.Build.props")
minor=$(sed -n 's:.*<MatLauncherMinor>\(.*\)</MatLauncherMinor>.*:\1:p' "$root/Directory.Build.props")
work="$(mktemp -d)"
app="$work/MatLauncher.app"

mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$out"
cp -R "$publish/." "$app/Contents/MacOS/"
chmod +x "$app/Contents/MacOS/MatLauncher"

# App icon from the rendered branding (tools/render-icons.js): the macOS variant keeps Apple's margin around the tile.
iconset="$work/MatLauncher.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  cp "$root/branding/png/matlauncher-mac-${size}.png" "$iconset/icon_${size}x${size}.png"
  double=$((size * 2))
  cp "$root/branding/png/matlauncher-mac-${double}.png" "$iconset/icon_${size}x${size}@2x.png"
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/MatLauncher.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key>
  <string>info.schmoldt.matlauncher</string>
  <key>CFBundleName</key>
  <string>MatLauncher</string>
  <key>CFBundleDisplayName</key>
  <string>MatLauncher</string>
  <key>CFBundleExecutable</key>
  <string>MatLauncher</string>
  <key>CFBundleIconFile</key>
  <string>MatLauncher</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleShortVersionString</key>
  <string>${major}.${minor}.${build}</string>
  <key>CFBundleVersion</key>
  <string>${build}</string>
  <key>CFBundleGetInfoString</key>
  <string>MatLauncher ${version}</string>
  <key>NSHumanReadableCopyright</key>
  <string>© Matthias Schmoldt</string>
  <key>LSMinimumSystemVersion</key>
  <string>13.0</string>
  <key>LSApplicationCategoryType</key>
  <string>public.app-category.productivity</string>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>CFBundleDevelopmentRegion</key>
  <string>de</string>
  <key>NSAppleEventsUsageDescription</key>
  <string>MatLauncher beendet eine laufende Thix-App, bevor er sie aktualisiert oder entfernt.</string>
</dict>
</plist>
PLIST

# Ad-hoc signature: Apple Silicon runs only signed code. A Developer ID signature + notarization can replace it later.
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"

# Update package (MacAppBundle unpacks it with ditto) and disk image for the first installation.
ditto -c -k --keepParent "$app" "$out/MatLauncher-macOS-${arch}.zip"

dmg_root="$work/dmg"
mkdir -p "$dmg_root"
cp -R "$app" "$dmg_root/"
ln -s /Applications "$dmg_root/Programme"
# hdiutil fails now and then with "Resource busy" on a busy Mac (seen on GitHub's runners): try again a few times
for attempt in 1 2 3 4 5; do
  if hdiutil create -volname "MatLauncher" -srcfolder "$dmg_root" -ov -format UDZO "$out/MatLauncher-macOS-${arch}.dmg" >/dev/null; then
    break
  fi
  if [ "$attempt" -eq 5 ]; then
    echo "hdiutil could not create the dmg" >&2
    exit 1
  fi
  echo "hdiutil failed (attempt $attempt), trying again" >&2
  sleep $((attempt * 5))
done

rm -rf "$work"
ls -l "$out"
