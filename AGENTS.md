# AGENTS.md

This file provides guidance to coding agents (DSH, Claude Code, Cursor, Codex, …) when working with code in this repository.

## What this repo is

An Android-only port of [Duck Game Rebuilt](https://github.com/TheFlyingFoool/DuckGameRebuilt). The C# game, mods and Steam glue are vendored from upstream; the Android host lives in `android/`. The PC build system (`DuckGame.sln`, `DuckGame.csproj`, `CrashWindow`, `Rebuilder`, `shaders_source`, `libFNA-alt-libs`, Windows/Linux natives) was removed on purpose — do not reintroduce it. `BUILDING.md` covers the from-source rebuild, `android/README.md` is the detailed port documentation and the best description of port behavior.

## Communication

- Reply in 简体中文. Reasoning/thinking may use any language; this concerns visible answers, not internal reasoning.

## Verification

- There is no test project. The gate is that the Android build compiles: `dotnet build android\DuckGame.Android.csproj -c Release`.
- When the local toolchain is missing, push and let CI build: `.github/workflows/android-build.yml` runs on every push to `main`. That push also publishes a release (see Repo etiquette), so keep the version bump and the change in one commit.
- Build a device install only when the change touches UI, input, OTG detection, LAN, or the update checker. Verify on-device with `adb install -r <apk>` and `adb logcat -s DuckGameAndroid`.
- `Release` produces a debug-signed APK at `android\bin\Android\Release\net10.0-android\com.duckgame.rebuilt-Signed.apk`.
- Known build warnings are pre-existing and deliberately suppressed via `NoWarn`; do not chase them.

## Build setup that is not obvious

- Required: .NET 10 SDK with the `net10.0-android` workload, JDK 17, Android SDK platform 36 / build-tools 35 / NDK 27.2.12479018, CMake 3.22.1 + Ninja, and PowerShell for the helper scripts.
- SDK locations come from `ANDROID_HOME`, `ANDROID_NDK_HOME` and `JAVA_HOME`. There are no hardcoded fallbacks in the csproj; a build with these unset fails instead of picking up a stray SDK.
- `android\DuckGame.Android.csproj` references `..\FNA-src\FNA.NetStandard.csproj`, but `FNA-src/` is gitignored and not committed. A clone is not buildable until you fetch it — and FNA's own nested submodules (SDL3-CS, SDL2-CS, FAudio) must be initialised too, or the build fails with `CS2001`.
- `assets\content.zip` (~155 MB) is gitignored and must be generated with `.\scripts\package-content.ps1` before the APK will contain game content.
- `assets\lang.txt` and `assets\gamecontrollerdb.txt` are committed but are copies of `deps\lang.txt` / `deps\gamecontrollerdb.txt`, refreshed with `-Force` by `package-content.ps1`. Edit the `deps\` original; an edit to the `assets\` copy is overwritten on the next packaging run.
- Native libs are prebuilt under `build\{sdl3,fna3d,faudio}-<abi>\`; regenerate with `.\scripts\build-android-native.ps1 -Abi arm64-v8a` (or `x86_64`) only if you touched native deps.
- The FNA patch in `patches\fna-android.patch` is mandatory for Android: `SDL_GetBasePath()` returns `assets:`, so FNA must fall back to `Environment.CurrentDirectory`.
- `DuckGame/Resources/version.txt` is gitignored; the csproj generates it with `git describe` when missing, so a fresh clone builds without a manual step.

## Android port architecture

- Entry point is `MainActivity` (SDL3 activity, asset extraction, multicast lock). There is no native launcher: the app boots into Duck Game's own title screen and reaches the lobby via START, the same route as a desktop build with no arguments. Platform switches (touch controls, OTG auto-hide, storage location, mods, update check) live in the in-game `OPTIONS → ANDROID` menu, which is `DuckGame/src/MonoTime/UI/AndroidOptionsMenu.cs` talking to `android/AndroidHost.cs`. `VirtualControls.cs` drives the game as a real Xbox pad — it writes `build/Stubs/TouchGamepad.cs`, which `XInputPad.GetState(0)` ORs into the physical pad state — not by injecting synthetic SDL key events. `UpdateChecker.cs` talks to the GitHub Releases API.
- Android-only settings live behind `SharedPreferences` in `AndroidHost` (`touch_enabled`, `otg_auto_hide`, `mods_enabled`, `save_shared`, `wide_world`), so they can be read before the game thread starts. Anything touching a View or an Activity from game code must go through `AndroidHost`, which marshals to the UI thread.
- Two viewports, not one. `Graphics._screenViewport` is the centered 16:9 rect and drives `Graphics.width/height` plus every 2D UI coordinate; the device viewport is the full surface. `Layer.Begin` binds one or the other per layer (`allowTallAspect` → full, else → letterbox) and `Layer.End` always restores, so the world fills a 20:9 phone while menus/HUD stay undistorted. `AndroidRuntime.WidescreenWorld` (set by the host before `Graphics.Initialize`) switches back to full letterboxing. Anything that derives scale from `device.Viewport` instead of `_screenViewport` is a bug in this arrangement — see `SetScissorRectangle`.
- `PLAY ONLINE → JOIN BY IP` is the on-device direct-join path; it opens a native `AlertDialog` because the game's own text-entry menu relies on `imm32`/`user32` P/Invokes and cannot raise a soft keyboard. The level switch is handed to `Tasker.Task` so `JoinServer` is created on the game thread, and it deliberately does not touch `AndroidRuntime.JoinAddress`, which is a boot-time-only hint.
- The Android csproj compiles upstream sources directly via globs (`..\DuckGame\src\**`, `..\DuckGame\AddedContent\**`, `..\DuckGame\Recorderator\**`, `..\Steam\src\**`), plus `build\Stubs\*.cs`. Adding a new source folder means adding a `<Compile Include>` — `EnableDefaultCompileItems` is `false`.
- `build\Stubs\` is not only shims: it holds Android replacements for desktop-only APIs (WinForms font context, speech, XnaToFna) plus `TouchGamepad.cs` and `AndroidRuntime.cs`, which are live Android state shared with the game thread. When upstream code fails to compile on Android, stub it there rather than deleting the upstream feature.
- Port-specific behavior in shared code is guarded by `#if ANDROID`. 13 files under `DuckGame\src\` already carry such guards (`MonoMain.cs`, `Resolution.cs`, `Graphics.cs`, `Layer.cs`, `Options.cs`, `TitleScreen.cs`, `TeamSelect2.cs`, `FollowCam.cs`, `DuckFile.cs`, `ModLoader.cs`, `AndroidOptionsMenu.cs`, `Main.cs`, `Program.cs`). Keep new Android changes inside guards so the shared sources stay close to upstream rather than forking them outright.
- Host port is **UDP 1337**, not TCP. `DuckGame.Android.csproj` sets `<DefineConstants>…;ANDROID</DefineConstants>`, `Nullable` disabled, `AllowUnsafeBlocks` on.

## Code style

- `.editorconfig` at the repo root is authoritative: 4-space indent, CRLF, explicit types rather than `var`, braces required, block-scoped namespaces.
- The vendored `DuckGame/src/` code predates that file and does not follow it everywhere (dozens of `var` declarations predate it). Match the surrounding file rather than reformatting vendored code; apply the rules strictly to new files under `android/` and `build/Stubs/`.

## Repo etiquette

- Branch names: `fix/<topic>`, `feat/<topic>`, `docs/<topic>`.
- Commit subjects use a `Fix:` / `Feat:` / `Docs:` / `Chore:` prefix.
- Releasing is automated: bump `<ApplicationVersion>` in `android\DuckGame.Android.csproj` and push to `main`; CI creates the `android-v<same number>` tag and the GitHub Release. Do not tag or publish by hand — the in-app updater parses that tag number and compares it to the installed `versionCode`.
- Every release must reuse the same keystore, otherwise in-app updates cannot install over the previous APK.

## Known gaps

`android/README.md` keeps the authoritative list. Ported features are disabled rather than deleted when they cannot work on Android (Steam lobby, Workshop, Discord RPC, TTS). OTG detection and multiplayer gamepad support have never been regression-tested with real hardware.
