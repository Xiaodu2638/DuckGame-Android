# Building the Android port

This repository contains the Android host, the vendored game sources, the Java
SDL glue, and prebuilt Android native libraries for arm64-v8a and x86_64.

Two things are deliberately not committed because they are large or generated:
the FNA source checkout and `assets/content.zip`.

## Requirements

- .NET 10 SDK with the `net10.0-android` workload
- JDK 17
- Android SDK with platform 36, build-tools 35, NDK 27.2.12479018
- CMake 3.22.1 and Ninja (only needed when rebuilding native libraries)
- PowerShell for the helper scripts

## Environment

The project reads the SDK locations from the environment; there are no
hardcoded paths in the csproj:

```powershell
$env:ANDROID_HOME     = 'C:\Android\Sdk'
$env:ANDROID_NDK_HOME = "$env:ANDROID_HOME\ndk\27.2.12479018"
$env:JAVA_HOME        = 'C:\Android\jdk-17'
```

## Fetch FNA

The Android build references `FNA-src/FNA.NetStandard.csproj`, which is not
committed. From the repository root:

```powershell
git clone https://github.com/TheFlyingFoool/DGR-FNA.git FNA-src
git -C FNA-src checkout --detach 098019291af321e2b14fdf1729bd9892e3e9947b
git -C FNA-src submodule update --init --recursive
git -C FNA-src apply ..\patches\fna-android.patch
```

The submodule step is required: FNA keeps SDL3-CS, SDL2-CS and FAudio in nested
submodules, and without them the build fails with `CS2001` on
`lib/SDL3-CS/SDL3/SDL3.Legacy.cs`.

The patch is required too: Android's `SDL_GetBasePath()` returns `assets:`, so
FNA must fall back to the extracted game root.

## Content

The game content ships inside the APK as `assets/content.zip`, generated from
`deps/Content` (about 155 MB, not committed):

```powershell
.\scripts\package-content.ps1
```

## Native libraries

Prebuilt SDL3, FNA3D and FAudio for both ABIs are committed under
`build/sdl3-*`, `build/fna3d-*` and `build/faudio-*`, and
`build/sdl3-java.jar` is committed as well. Only rebuild them if you changed a
native dependency:

```powershell
.\scripts\build-android-native.ps1 -Abi arm64-v8a
.\scripts\build-android-native.ps1 -Abi x86_64
```

## Build APK

```powershell
dotnet build android\DuckGame.Android.csproj -c Release
```

The debug-signed APK is written to:

```text
android\bin\Android\Release\net10.0-android\com.duckgame.rebuilt-Signed.apk
```

## CI

`.github/workflows/android-build.yml` runs the same build on `ubuntu-latest`
for every push to `main`, installs the SDK/NDK/JDK itself, fetches FNA, packs
the content, and uploads the APK as the `duckgame-android-apk` artifact.

## Release

Bump `<ApplicationVersion>` in `android/DuckGame.Android.csproj` and tag the
release `android-v<same number>`; the in-app updater parses the number out of
the tag and compares it with the installed versionCode.

Use the same keystore for every release — changing it prevents in-app updates
from installing over the previous APK. The current build is debug-signed.
