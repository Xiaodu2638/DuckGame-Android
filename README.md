# Duck Game Rebuilt — Android

把 [Duck Game Rebuilt](https://github.com/TheFlyingFoool/DuckGameRebuilt) 跑在 Android 上的独立移植工程。

- 目标平台：arm64-v8a 手机/平板，另带 x86_64 供模拟器
- 渲染：SDL3 + FNA3D / OpenGL ES 3.0，16:9 letterbox
- 输入：单手触屏虚拟控件、外接键鼠、手柄
- 联机：局域网直连或组网 IP，端口 UDP 1337
- 分发：debug 签名 APK，侧载安装

## 现状

移植细节、已实机验证的功能、Mods/地图目录、联机拓扑和已知问题都在
[android/README.md](android/README.md)，那里是权威文档。

## 安装

```powershell
adb install -r android\bin\Android\Release\net10.0-android\com.duckgame.rebuilt-Signed.apk
```

要求 Android 7.0+（minSdk 24），arm64；APK 约 228 MB。

## 构建

见 [BUILDING.md](BUILDING.md)。没有本地工具链时，推到 `main` 会让
[.github/workflows/android-build.yml](.github/workflows/android-build.yml) 在 CI 上出包。

## 仓库范围

本仓库只保留 Android 需要的东西。上游的 PC 构建体系——`DuckGame.sln`、
`DuckGame.csproj`、`CrashWindow`、`Rebuilder`、`shaders_source`、
`libFNA-alt-libs` 以及 Windows/Linux 原生库——已经移除，不要加回来。

保留的部分：`android/`（宿主）、`DuckGame/`（游戏源码与资源）、`Steam/`（联机胶水）、
`deps/`（内容与引用 DLL）、`build/`（预编译 Android 原生库与 shim）、`patches/`、`scripts/`。

## 版权

游戏代码与素材版权归 Duck Game 原作者及 Duck Game Rebuilt 贡献者。本仓库是
非官方移植，公开分发前请自行确认授权。
