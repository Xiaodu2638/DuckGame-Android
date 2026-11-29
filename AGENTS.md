# AGENTS.md

This file provides guidance to coding agents (DSH, Claude Code, Cursor, Codex, …) when working with code in this repository.

## What this repo is

An Android port of [Duck Game Rebuilt](https://github.com/TheFlyingFoool/DuckGameRebuilt). The C# game, patches and Steam glue are vendored from upstream; the Android host lives in `android/`. `BUILDING.md` covers the from-source rebuild, `android/README.md` is the detailed port documentation (launcher menu, virtual controls, mods, LAN) and is the best description of port behavior. Current branch is `android-port`; release tags are `android-v<versionCode>`.

## Communication

- Reply in 简体中文. Reasoning/thinking may use any language; this concerns visible answers, not internal reasoning.

## Verification

- There is no test project. The gate is that the Android build compiles: `dotnet build android\DuckGame.Android.csproj -c Release`.
- Build a device install only when the change touches UI, input, OTG detection, LAN, or the update checker. Verify on-device with `adb install -r <apk>` and `adb logcat -s DuckGameAndroid`.
- `Release` produces a debug-signed APK at `android\bin\Android\Release\net10.0-android\com.duckgame.rebuilt-Signed.apk`.
- Known build warnings are pre-existing and deliberately suppressed via `NoWarn`; do not chase them.

## Build setup that is not obvious

- Required: .NET 10 SDK with the `net10.0-android` workload, JDK 17, Android SDK platform 36 / build-tools 35 / NDK 27.2.12479018, CMake 3.22.1 + Ninja, and PowerShell for the helper scripts.
- `android\DuckGame.Android.csproj` references `..\FNA-src\FNA.NetStandard.csproj`, but `FNA-src/` is gitignored and not committed. A clone is not buildable until you fetch it. Note the root `FNA/` submodule is a *different* checkout used by the PC `DuckGame.sln` — the Android build does not use it.
- `assets\content.zip` (~155 MB) is gitignored and must be generated with `.\scripts\package-content.ps1` before the APK will contain game content.
- Native libs are prebuilt under `build\{sdl3,fna3d,faudio}-<abi>\`; regenerate with `.\scripts\build-android-native.ps1 -Abi arm64-v8a` (or `x86_64`) only if you touched native deps.
- The FNA patch in `patches\fna-android.patch` is mandatory for Android: `SDL_GetBasePath()` returns `assets:`, so FNA must fall back to `Environment.CurrentDirectory`.
- Known tech debt: `android\DuckGame.Android.csproj` still carries `D:\…` defaults for `AndroidSdkDirectory`, `AndroidNdkDirectory` and `JavaSdkDirectory`. These are `Condition`-guarded, so `ANDROID_HOME` / `ANDROID_NDK_HOME` / `JAVA_HOME` (or `-p:`) override them — use the env vars rather than editing the file. Newtonsoft.Json and the three SixLabors DLLs are proper `PackageReference`s pinned to the versions in `DuckGame\packages.config`; do not reintroduce external `HintPath`s for them.

## Android port architecture

- Entry point is `LauncherActivity` (native menu: HOST LAN / JOIN IP / OFFLINE / MODS / OTG / update check), which hands off to `MainActivity` (SDL3 activity, asset extraction, multicast lock, mode routing). `VirtualControls.cs` injects synthetic SDL key events; `UpdateChecker.cs` talks to the GitHub Releases API.
- The Android csproj compiles upstream sources directly via globs (`..\DuckGame\src\**`, `..\DuckGame\AddedContent\**`, `..\DuckGame\Recorderator\**`, `..\Steam\src\**`) with explicit `Exclude` entries, plus `build\Stubs\*.cs`. Adding a new source folder means adding a `<Compile Include>` — `EnableDefaultCompileItems` is `false`.
- `build\Stubs\` holds Android shims for desktop-only APIs (WinForms font context, speech, XnaToFna). When upstream code fails to compile on Android, stub it there rather than deleting the upstream feature.
- Port-specific behavior in shared code is guarded by `#if ANDROID` (currently `DuckGame\src\MonoTime\MonoMain.cs` and `Resolution.cs`). Keep Android changes inside these guards so the PC build keeps working.
- Host port is **UDP 1337**, not TCP. `DuckGame.Android.csproj` sets `<DefineConstants>…;ANDROID</DefineConstants>`, `Nullable` disabled, `AllowUnsafeBlocks` on.

## Code style

- The upstream PC project pins `LangVersion 9.0`; the Android project uses `latest`. Prefer C# 9-compatible syntax in `DuckGame/src/` so the PC build does not break.

## Repo etiquette

- Branch names: `fix/<topic>`, `feat/<topic>`, `docs/<topic>`.
- Commit subjects use a `Fix:` / `Feat:` / `Docs:` prefix. Commit directly to `android-port` for port work, as the recent history does.
- Releasing: bump `<ApplicationVersion>` in `DuckGame.Android.csproj` and tag the release `android-v<same number>` — the in-app updater parses the number out of the tag and compares it to the installed `versionCode`.
- Every release must reuse the same keystore, otherwise in-app updates cannot install over the previous APK.

## Known gaps

`android/README.md` keeps the authoritative list. Ported features are disabled rather than deleted when they cannot work on Android (Steam lobby, Workshop, Discord RPC, TTS). OTG detection and multiplayer gamepad support have never been regression-tested with real hardware.
