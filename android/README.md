# Duck Game Rebuilt — Android 移植（v0.13 实机版）

把 [TheFlyingFoool/DuckGameRebuilt](https://github.com/TheFlyingFoool/DuckGameRebuilt)
运行到 Android 的移植工程。目标是 **arm64 手机/平板 + 触屏/外接键鼠/手柄 + 局域网/组网联机**。

源码仓库：

```text
https://github.com/Xiaodu2638/DuckGame-Android
```

## v0.13 已实机验证

测试机：Redmi Note 12 Turbo（`23049RAD8C`，Android 14，arm64-v8a，已 root）

- APK 安装、启动成功；SDL3 + FNA3D OpenGL ES 3.0 正常
- 16:9 居中 viewport + 黑边，异形屏不裁切大厅
- SDL3 Android 焦点输入修复；MonoMod/XnaToFna 崩溃修复
- **原生启动菜单**
  - `HOST LAN`：开 LAN 主机
  - `JOIN IP`：输入 `IP:PORT` 直接加入（自动补 `:1337`）
  - `OFFLINE / LOCAL`：不开网络，本地大厅
  - 显示本机 Wi-Fi IP，方便别人加入
- **手机单手虚拟控件**
  - 左下摇杆 + 右下菱形动作键，全部是圆形图标键（跳 / 射 / 抓 / 叫 / 布娃娃）
  - 按使用频率分层：`SHOOT` 最大且离拇指最近，其次 `JUMP` / `GRAB`，`QUACK` 更小，`RAG` 最小
  - 按下有反馈：圆盘填充、图标提亮
  - 摇杆带底盘、四方刻度和摇杆头，行程边界一眼可见
  - `MENU` 汉堡图标居中置顶
  - 只做单人操作；P2 用外接手柄或键盘加入
- **按键编辑模式**
  - `EDIT` 进入，拖动位置，`+/-` 改大小
  - 编辑时每个控件下方显示动作名（`SHOOT` / `JUMP` / ...）
  - `DONE` 保存，重启后保留；`RESET` 恢复默认
- **OTG 自动隐藏**
  - 插入外接键盘/手柄/摇杆/鼠标后虚拟控件自动隐藏
  - 拔掉后恢复，Toast + `logcat` 可查
- LAN 主机/加入链路可用；模拟器客户端曾成功连接
- **外部 Mods / 地图目录**
  - 授权后创建 `/storage/emulated/0/DuckGameRebuilt/`
  - `Levels/` 放 `.lev` 地图，`Mods/` 放 mod 文件夹
  - 未授权时自动回退到应用私有目录（启动日志会写明路径）
- **Mods 开关和加载状态**
  - 启动菜单 `MODS: ON/OFF` 一键切换
  - `VIEW MOD LIST` 查看每个 mod 是 LOADED / ERROR / DISABLED / 未加载
  - 游戏把结果写到 `mod_status.txt`，错误原因直接显示
- **应用内更新检查**
  - 启动菜单自动检查 GitHub Releases（6 小时一次）
  - `CHECK FOR UPDATES` 可手动检查
  - 发现新版本后显示版本说明、`下载`、`跳过此版本`、`以后`
  - 下载走系统浏览器；Android 侧载必须由用户确认安装

![原生启动菜单](../build/redmi-launcher3.png)

虚拟控件默认布局（按 1080×2400 的 16:9 安全区渲染，实际以实机为准）：

![虚拟控件布局](../build/layout-preview.png)

## 原生启动菜单

启动 App 先进入这个菜单，不再自动进游戏。

- `HOST LAN`：创建主机，监听 UDP `1337`，大厅 Player 1 带皇冠
- `JOIN IP`：在输入框填主机地址，例如 `192.168.1.6:1337`；不写端口自动补 `1337`
- `OFFLINE / LOCAL`：不开网络，只玩本地大厅
- 菜单上方显示 `HOST IP  x.x.x.x:1337`，就是当前手机 Wi-Fi 地址

输入框会保存上次地址；中文输入法打出的全角 `。：` 会自动转成 `. :`。

`JOIN IP` 也可以用于 ZeroTier / Tailscale 等组网 IP。

## 外部 Mods / 地图目录

授权“所有文件访问”后，启动器会创建：

```text
/storage/emulated/0/DuckGameRebuilt/
├── Levels/    ← 放 .lev 地图
├── Mods/      ← 放 mod 文件夹
├── Options/
├── Profiles/
└── README.txt
```

![外部 Mods/地图目录已启用](../build/redmi-storagelauncher.png)

在同一目录下的文件管理器里把地图/模组拖进去即可。游戏启动时会用这个目录作为
`DuckFile.saveRoot`，所以 `Levels`、`Mods` 以及存档、配置都会直接落在这里。

### 授权

启动菜单里点橙色的：

```text
STORAGE  tap to allow Mods / Levels
```

会跳到 Android 的“所有文件访问权限”页面，允许后返回启动器，状态会变成：

```text
MODS/MAPS  /storage/emulated/0/DuckGameRebuilt
```

Android 11+ 必须给 `MANAGE_EXTERNAL_STORAGE`；Android 10 及以下用
`WRITE_EXTERNAL_STORAGE`。未授权时游戏不会崩，只是回退到应用私有目录，
具体路径可以在 `adb logcat -s DuckGameAndroid` 里看到：

```text
User save folder: /storage/emulated/0/DuckGameRebuilt
Mods folder: .../Mods (present=False)
```

测试时也可以临时用 adb 授权：

```powershell
adb shell appops set com.duckgame.rebuilt MANAGE_EXTERNAL_STORAGE allow
```

### 地图

把 `.lev` 文件直接放进 `Levels/`。游戏通过
`DuckFile.levelDirectory` 扫描，地图不需要改包。

### Mods

把 mod 文件夹整个放进 `Mods/`，例如：

```text
/storage/emulated/0/DuckGameRebuilt/Mods/MyMod/mod.conf
```

游戏启动时会检测 `Mods/` 里是否有 **子文件夹**（自动生成的 `mods.conf` 不算）；
有才启用 mod 加载，没有则继续用 `-nomods` 启动，避免空目录影响启动。

### Mods 开关 / 查看状态

启动菜单里：

- 点 `MODS: ON` / `MODS: OFF` 直接切换
- 点 `VIEW MOD LIST` 查看每个 mod 的状态

状态由游戏在加载完 mod 后写到：

```text
/storage/emulated/0/DuckGameRebuilt/mod_status.txt
```

状态含义：

- `LOADED`：已加载
- `ERROR`：加载报错，括号后会带原因
- `DISABLED`：被 `mods.conf` 禁用
- `NOT LOADED / NO STATUS`：还没用 MODS ON 启动过，或扫描到了但游戏没记录


> Android 上代码类 mod 的兼容性还在验证：.NET Framework 的 DLL、Harmony/MonoMod
> 补丁不一定能在 .NET 10 + Android 上加载。地图和纯数据/贴图类 mod 优先，
> 代码 mod 如果导致启动失败，先把对应文件夹移出 `Mods/`。

### 当前 10 个 mod 的实测结果

Android 加载器已经处理了这些兼容问题：

- PC mod 引用的 `DuckGame` 程序集名/版本不同：加载时改写到 Android 的 `DuckGame` 程序集
- `Microsoft.Xna.Framework.*` 引用改写到 FNA
- Mono.Cecil 解析失败时回退到直接加载
- 程序集版本提升到 `1.1.8175.33388`，兼容这批 mod 的引用

实测结果：

```text
LOADED   GCNItemsMod / IconicWeapons / MezzesStuff / TF2 weapon pack
LOADED   ThomasGrenadePack / UFFMod / Weaponized / Dord's Weapons / Duckfu
DISABLED RealisticPets
```

`RealisticPets` 使用了 `System.Windows.Forms` 和 `MonoMain.instance.Window.Handle`，
这是 Windows 桌面专属代码，Android 没有 WinForms，所以它会在 `OnPostInitialize`
阶段失败并被游戏禁用。这是 **mod 本身只支持 Windows**，不是加载器错误；需要改这个
mod 的源码才能上 Android。

## 应用内更新

更新检查通过 GitHub Releases API 完成，代码在
[android/UpdateChecker.cs](UpdateChecker.cs)。

### 已启用

更新仓库已经配置为：

```csharp
public const string Repository = "Xiaodu2638/DuckGame-Android";
```

对应 GitHub：

```text
https://github.com/Xiaodu2638/DuckGame-Android
```

Release 页：

```text
https://github.com/Xiaodu2638/DuckGame-Android/releases
```

以后换仓库时改 `android/UpdateChecker.cs` 里的 `Repository` 并重新构建。

### 发布 tag 约定

Release tag 必须是：

```text
android-v7
android-v8
android-v9
```

数字就是 Android 的 `versionCode`。安装包 asset 文件名带 `arm64` 会被优先选择。

当前版本：

```xml
<ApplicationVersion>13</ApplicationVersion>
<ApplicationDisplayVersion>1.4.8.5-android.13</ApplicationDisplayVersion>
```

以后每次发布递增 `ApplicationVersion`，tag 也同步递增。

### 更新流程

1. App 启动时检查（6 小时一次），或点 `CHECK FOR UPDATES`
2. 发现 `tag 数字 > 本机 versionCode`，弹出更新对话框
3. 点 `下载` 用系统浏览器打开 APK 地址
4. 系统安装器让用户确认安装
5. `跳过此版本` 会记住该版本，不再重复提示

Android 不允许侧载应用静默安装，所以最后一步必须由用户点确认。

### 签名

自动更新要求新旧 APK 使用同一签名。正式发布前必须换成固定的 release keystore；
现在还是 debug 证书。换签名会让旧版本无法直接覆盖安装。

## 虚拟按键

| 控件 | 映射 | 用途 |
|---|---|---|
| 摇杆 | `WASD` | Player 1 移动；菜单选光标 |
| JUMP | `Space` | 跳；菜单确认 |
| SHOOT / GRAB / QUACK | `H` / `G` / `E` | 射击 / 抓取 / 叫 |
| RAG | `F` | 布娃娃模式 |
| MENU | `Esc` | 打开/关闭多人菜单 |
| EDIT | — | 编辑布局 |

摇杆用 **八方向量化 + 径向死区**：斜着推时同时发送两个轴（例如 `W+D`），
不会因为某个分量略小就只剩一个方向。死区 0.15。

布局按单手操作排：摇杆在左下，动作键在右下菱形，拇指不用跨屏。
控件尺寸随屏幕短边缩放（0.72~1.45 倍），异形屏下按安全区避让。

### 编辑布局

1. 点左上 `EDIT`
2. 点控件选中（黄色描边）
3. 拖动改位置
4. `+` / `-` 改大小（0.55x ~ 2.2x）
5. `RESET` 恢复默认
6. `DONE` 保存

布局存在 `SharedPreferences`（`duckgame_controls`），重启保留。

## OTG 自动隐藏 / 本地多人

通过 `InputManager.InputDeviceListener` 监听：

- USB / 蓝牙键盘
- USB / 蓝牙手柄、摇杆、D-pad
- 鼠标单独连接不会隐藏（鼠标不能独立操作游戏）
- 排除内置触摸屏、`gpio-keys`、电源/音量/耳机键、`uinput`、指纹、
  `goodix`、`pmic`、`qcom`、`mtk`、触摸/传感器/虚拟设备
- 启动菜单有 `OTG AUTO: ON/OFF` 开关；某些机型误报时直接关掉即可

检测到外接设备：

```text
OTG 已连接（2 个手柄），虚拟按键已隐藏
```

拔掉后恢复。查看日志：

```powershell
adb logcat -s DuckGameAndroid
```

日志会逐个列出设备名、source、`external`、`virtual`，真我/一加等机型误报时
可以直接看到是哪个内置设备被误判。

手柄本地合作：

1. 用 USB-C 扩展坞 / OTG 分线器接 1~8 个手柄
2. 进入大厅后每个手柄按 `Start` 加入 `OPEN SLOT`
3. 虚拟按键自动隐藏，不抢输入

> OTG 检测/多人手柄代码已经接好，但这台测试机手头没有 OTG 扩展坞和实体手柄，
> **尚未做真实插拔回归**。如果 Toast 不出现或手柄没反应，发我
> `adb logcat -s DuckGameAndroid` 的输出。

## 安装

```powershell
adb install -r android\bin\Android\Release\net10.0-android\com.duckgame.rebuilt-Signed.apk
```

要求 Android 7.0+（minSdk 24），arm64；APK 约 228 MB，debug 签名。

GitHub Release：

```text
https://github.com/Xiaodu2638/DuckGame-Android/releases/tag/android-v13
```

## 联机

### 主机

启动菜单点 `HOST LAN`，或直接：

```powershell
adb shell am start -n com.duckgame.rebuilt/crc644bce61bee332762a.MainActivity `
  --es duckgame_mode host
```

查看 IP：

```powershell
adb shell ip -f inet addr show wlan0
```

### 电脑开主机时怎么看端口

Duck Game 主机端口固定是 **UDP 1337**，不是 TCP。Windows 上：

```powershell
ipconfig
# 找 Wi-Fi / Ethernet 的 IPv4 地址，例如 192.168.1.20

netstat -ano -p UDP | findstr :1337
# 有这行说明游戏已经在监听 1337
# UDP    0.0.0.0:1337    *:*     <PID>
```

然后用 `192.168.1.20:1337` 从手机加入。如果手机连不上：

1. Windows 防火墙放行 Duck Game / UDP 1337 入站
2. 确认电脑和手机在同一 Wi-Fi/网段
3. 检查 1337 是否被其他程序占用：

```powershell
Get-NetUDPEndpoint -LocalPort 1337 | Select-Object LocalAddress,LocalPort,OwningProcess
Get-Process -Id <PID>
```

### 加入

启动菜单 `JOIN IP` 填入主机 IP，或：

```powershell
adb shell am start -n com.duckgame.rebuilt/crc644bce61bee332762a.MainActivity `
  --es duckgame_mode join `
  --es duckgame_ip 192.168.1.6:1337
```

游戏内控制台也可：

```text
~ 打开控制台
lanjoin 192.168.1.6:1337
```

### 已验证测试拓扑

- Redmi Note 12 Turbo：LAN 主机
- Android 模拟器：`duckgame_mode=join`，经 PC UDP 中转连接
- 客户端日志：`connection to ... succeeded!`

## 已修改的关键点

- [android/LauncherActivity.cs](LauncherActivity.cs)
  - 原生启动菜单：Host / Join IP / Offline
  - 本机 Wi-Fi IP 显示、上次 IP 保存
- [android/MainActivity.cs](MainActivity.cs)
  - SDL3 Activity、资源解包、多播锁
  - 启动模式路由；OTG 设备监听与自动隐藏
- [android/VirtualControls.cs](VirtualControls.cs)
  - 单手摇杆 + 菱形动作键；编辑模式、布局持久化、SDL 键盘事件注入
- [DuckGame/src/MonoTime/Render/Graphics.cs](../DuckGame/src/MonoTime/Render/Graphics.cs)
  - Android 16:9 letterbox viewport
- [DuckGame/src/MonoTime/MonoMain.cs](../DuckGame/src/MonoTime/MonoMain.cs)
  - Android 强制前台焦点
- [DuckGame/src/DuckGame/Network/NCBasic.cs](../DuckGame/src/DuckGame/Network/NCBasic.cs)
  - UDP 广播 + Android 多播锁

## 已知问题 / 下一步

- OTG 检测/多人手柄尚未用真实扩展坞/手柄回归
- 触控只覆盖单人；P2 需外接手柄或键盘加入，触控没有 P2 控件
- 标题菜单仍被跳过（默认直接进大厅）；标题电视 RenderTarget 黑屏
- Steam 大厅、创意工坊、Mod、Discord RPC、TTS 已禁用
- 未做 32 位 ARM；未按 Android 16 的 16 KB page size 重新链接
- debug 证书，公开分发前需要 release 签名和版权确认

下一步：

1. 用真实 OTG 扩展坞 + 2~4 个手柄做本地合作回归
2. 修标题 RenderTarget，恢复完整主菜单
3. release 签名 + 16 KB page size

> 素材与代码版权归 Duck Game 原作者及 DGR 贡献者；公开分发前请确认授权。
