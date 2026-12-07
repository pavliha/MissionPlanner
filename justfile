set shell := ["bash", "-euo", "pipefail", "-c"]

export PATH := home_directory() / ".dotnet" + ":" + env("PATH")
export DOTNET_CLI_TELEMETRY_OPTOUT := "1"

project := "ExtLibs/Xamarin/Xamarin.MacOS"
app := project / "bin/Release/net10.0-macos/Mission Planner.app"
dmg := "MissionPlanner-macOS.dmg"
identity := env("MACOS_SIGN_IDENTITY", "Developer ID Application")
notary_profile := env("NOTARY_PROFILE", "MissionPlanner")
repo := env("GH_REPO", "pavliha/MissionPlanner")

developer_dir := `ls -d /Applications/Xcode*.app | sort -V | tail -1` / "Contents/Developer"

setup:
    git submodule update --init
    DEVELOPER_DIR="{{developer_dir}}" dotnet workload install macos

build:
    DEVELOPER_DIR="{{developer_dir}}" dotnet build -c Release "{{project}}/Xamarin.MacOS.csproj"

sign: build
    find "{{app}}" -type f -print0 | while IFS= read -r -d '' f; do \
      if file -b "$f" | grep -q Mach-O; then \
        codesign --force --timestamp --options runtime --entitlements "{{project}}/Entitlements.plist" --sign "{{identity}}" "$f"; \
      fi; \
    done
    codesign --force --timestamp --options runtime --entitlements "{{project}}/Entitlements.plist" --sign "{{identity}}" "{{app}}"
    codesign --verify --deep --strict --verbose=2 "{{app}}"

dmg: build
    rm -rf dmg "{{dmg}}"
    mkdir dmg
    ditto "{{app}}" "dmg/Mission Planner.app"
    ln -s /Applications dmg/Applications
    hdiutil create -volname "Mission Planner" -srcfolder dmg -ov -format UDZO "{{dmg}}"
    rm -rf dmg

notarize:
    codesign --force --timestamp --sign "{{identity}}" "{{dmg}}"
    xcrun notarytool submit "{{dmg}}" --keychain-profile "{{notary_profile}}" --wait
    xcrun stapler staple "{{dmg}}"
    spctl --assess --type open --context context:primary-signature --verbose=2 "{{dmg}}"

release tag=("mac-" + datetime("%Y.%m.%d")): sign dmg notarize
    gh release create "{{tag}}" "{{dmg}}" -R "{{repo}}" --target "$(git rev-parse HEAD)" --title "Mission Planner for macOS ({{tag}})" --notes "Unofficial macOS build of Mission Planner, signed and notarized. Runs natively on Apple Silicon and Intel Macs. Open the disk image and drag Mission Planner to Applications."
