# Duck Game Rebuilt — Android 移植

把 [TheFlyingFoool/DuckGameRebuilt](https://github.com/TheFlyingFoool/DuckGameRebuilt)
运行到 Android 的移植工程。目标是 **arm64 手机/平板 + 触屏/外接键鼠/手柄 + 局域网/组网联机**。

源码仓库：

```text
https://github.com/Xiaodu2638/DuckGame-Android
```

## 启动流程：和电脑一样

**没有开屏输入 IP 的原生菜单了。** App 一启动就直接是电脑版的那套流程：

```text
标题画面 → 按 START → 大厅
```

这和桌面版不带任何启动参数时完全一致（桌面的 BIOS 开场要显式加 `-intro`，
默认不播放，Android 这里也一样）。

和电脑唯一的差别是没有 Steam。所以：

- 想开主机：标题画面 → 大厅 → `MENU2`（触屏是右上角 `ONLINE` 键）→
  `CREATE GAME`
- 想加别人的主机：同样的 `PLAY ONLINE` → `BROWSE GAMES`，局域网主机自动出现在列表里
- 搜不到（跨网段 / ZeroTier / Tailscale / 路由器隔离了广播）就用
  `PLAY ONLINE` → `JOIN BY IP`，手输 `192.168.1.6:1337` 直连；不写端口默认 `1337`
- 想单机：大厅里直接 `SELECT` 开局

`JOIN BY IP` 弹的是 Android 原生输入框，软键盘一定能出来（游戏自带的输入菜单走
`imm32`，是 Windows 专用的，Android 上不可用）。地址会记住，下次自动填上。

原生启动器上的那些开关全部搬进了游戏内的 **`OPTIONS → ANDROID`** 菜单。

## OPTIONS → ANDROID

`OPTIONS` 在标题画面的 OPTIONS 光束里、以及大厅/游戏内暂停菜单里都能进。

| 项目 | 作用 |
|---|---|
| `On-screen Controls` | 触屏虚拟按键总开关，关掉后一个像素都不占 |
| `Hide With Gamepad / Keyboard` | 接入外接键鼠/手柄后自动隐藏虚拟按键，拔掉恢复（默认开） |
| `EDIT TOUCH LAYOUT` / `RESET TOUCH LAYOUT` | 进入拖拽改布局 / 恢复默认 |
| `Widescreen World` | 关卡画面铺满整屏，菜单/HUD 保持 16:9（需重启，默认开） |
| `Save To /DuckGameRebuilt` | 用共享存储还是应用私有目录（需重启） |
| `GRANT STORAGE ACCESS` | 跳到系统“所有文件访问”授权页 |
| `Load Mods` | 下次启动是否加载 `Mods/`（需重启） |

> 应用内更新检查已移除。CI 每次构建都会生成一个新的 debug keystore，签出来的
> APK 无法覆盖安装到已装的应用上（`INSTALL_FAILED_UPDATE_INCOMPATIBLE`），
> 所以检查到新版本也没有意义。升级请手动安装新的 APK；若签名对不上需要先卸载
> 旧版（存档在应用私有目录，卸载会一并删除）。`android/UpdateChecker.cs` 保留在
> 仓库里但没有参与编译，等发布改用固定 keystore 后可以重新接回。

首次启动会弹一次存储授权提示；拒绝也能正常玩，只是用私有目录，之后可以在
`OPTIONS → ANDROID` 里再开。

## 分辨率

主流手机是 20:9 左右（比如 2640x1216），而 Duck Game 的镜头和 UI 都是按 16:9
的 320x180 逻辑画布画的。这里把两者拆开处理：

| 层 | 视口 | 结果 |
|---|---|---|
| 关卡世界（GAME / BLOCKS / PARALLAX / 光照 …） | 整个屏幕 | 铺满，没有黑边，横向多看约 22% 场景 |
| 菜单 / HUD / 控制台 | 居中 16:9 | 比例和电脑版一致，圆形不会变椭圆 |

判定依据是层自己的相机宽高比，不是写死层名：过场和菜单的相机是 320x180，
自动落回 16:9；游戏内 `FollowCam` 按真实屏幕比例算尺寸，自动铺满。

**游戏内分辨率不再出现 800x450。** Android 上 SDL 报告的 adapter 模式是一个虚拟
桌面尺寸（常见 800x450），不是真实面板；游戏原先拿它当屏幕尺寸，于是分辨率列表里
列着这个假值、选了也没用，画面还按它留黑边。现在宿主在启动前把真实 surface 尺寸
写进 `AndroidRuntime.SurfaceWidth/Height`，`MonoMain` 用它覆盖 adapter 尺寸，
`Resolution.Initialize` 在 Android 上只注册这一个真实尺寸（三种模式各一份），
所以分辨率菜单只有一项、就是当前屏幕。

**后备缓冲也必须写成面板尺寸。** 上面那两处只改了游戏「以为」的尺寸；真正决定
swap chain 的是 `GraphicsDevice` 创建时的 `PresentationParameters.BackBuffer*`，
而 Android 分支在 `Resolution.Apply()` 里提前 return，从来没写过它。结果设备一直
按 FNA 的默认值 800x480 创建，再由 `SurfaceFlinger` 非等比放大到整块
SurfaceView 上——横向放大 3.3 倍、纵向 2.53 倍，这就是左右拉伸的来源。
现在 `graphics_PreparingDeviceSettings`、`MonoMain` 构造函数和 `Apply()` 三处都会
把它钉在面板尺寸上。

**这套逻辑与机型无关，没有写死任何尺寸。** 面板尺寸由宿主任取其一：
`WindowManager.GetCurrentWindowMetrics()`（API 30+）→ `GetRealMetrics()` →
`DecorView` → `Resources.DisplayMetrics` → 兜底 1920x1080，最后按长边当宽度
归一化。16:9 的设备（1920x1080）letterbox 正好铺满；20:9 的手机左右留黑边；
4:3 的平板上下留黑边。这是 16:9 内容在任何屏幕上的正确行为，不是针对某台机器。

「真实屏幕比例」只有一个来源：`Graphics.worldReferenceWidth/Height`（世界层实际
画进去的矩形）。相机比例、光照/离屏 target 的尺寸、`Resolution.current` 的记账都
从这里取。不要再用 `Graphics.width/height` 算世界尺寸——那两个是 16:9 的 UI
空间，混用会导致画面被横向拉伸（v16 修复的问题）。

副作用要说清楚：**手机横向视野比 16:9 的电脑宽**。和电脑联机时手机会多看到一点
两侧。不想要这个差异就把 `OPTIONS → ANDROID` 里的 `Widescreen World` 关掉，
回到上下左右都留黑边的老行为（需重启）。

## 虚拟控件

触屏不是模拟键盘，而是**模拟一个 Xbox 手柄**。游戏本身就是手柄优先的：移动、动作、
每个菜单的上下/确认/返回、大厅按 `START` 加入、按键图标提示、`DEVICE DEFAULTS`
页面全部走同一条 `PadState` 通路，所以模拟手柄能一次性拿到全部行为，而模拟键盘
只能逐个伪造、而且根本进不了菜单。

布局照着手柄摆：

- 左上：`EDIT`
- 左下：左摇杆，占满左下象限
- 右下：`A` `B` `X` `Y` 菱形（A 绿 / B 红 / X 蓝 / Y 橙），贴着拇指自然落点
- 菱形上方：`LB` / `RB`
- 右上：`START`（暂停菜单、大厅加入）、`BACK`（第二菜单，大厅里开 `PLAY ONLINE`）

**没有右摇杆。** 它只服务西部左轮瞄准和投票选票两处，却占掉了拇指最顺手的
那个角；去掉之后 ABXY 才能落到右下拇指区，比挂在右上角好按得多。

**没有十字键。** 菜单导航不需要它：`InputProfile.UpdateStickPress` 会把左摇杆
超过 0.6 的偏移自动转成 D-pad 按下，菜单也直接接受摇杆的轴向。去掉十字键腾出了
整个左上象限，摇杆因此能做得更大、放得更低。

只做单人操作；P2 用外接手柄加入，两者可以同时工作（按位合并不是互斥替换）。

## 外部 Mods / 地图目录

授权“所有文件访问”后会自动创建：

```text
/storage/emulated/0/DuckGameRebuilt/
├── Levels/    ← 放 .lev 地图
├── Mods/      ← 放 mod 文件夹
├── Options/
├── Profiles/
└── README.txt
```

同一目录下的文件管理器里把地图/模组拖进去即可。游戏启动时会用这个目录作为
`DuckFile.saveRoot`，所以 `Levels`、`Mods` 以及存档、配置都会直接落在这里。

### 授权

首次启动会弹一次提示，点 `去授权` 会跳到 Android 的“所有文件访问权限”页面。
允许后返回，目录就落在共享存储：

```text
/storage/emulated/0/DuckGameRebuilt
```

也可以在游戏内 `OPTIONS → ANDROID → GRANT STORAGE ACCESS` 再打开这个页面。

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

游戏内 `OPTIONS → ANDROID → Load Mods` 控制下次启动是否加载 `Mods/`。
加载结果由游戏自己写到：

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

应用内更新检查已经移除（原因见上文 `CONTENT` 一节）。现在的升级流程是：

1. 从 GitHub Releases 手动下载 `DuckGameRebuilt-Android-<N>-arm64.apk`
2. `adb install -r` 或点开安装；签名与已装版本一致时直接覆盖
3. 签名不一致会报 `INSTALL_FAILED_UPDATE_INCOMPATIBLE`，需先卸载（存档会丢）

### 签名

CI 目前用每次都重新生成的 debug keystore，所以**每个版本的签名都不同**，跨版本
覆盖安装一定会失败。这是应用内更新被移除的直接原因。正式发布前必须换成固定的
release keystore（例如放进仓库 secrets，CI 里解码复用同一个文件）。

## 虚拟按键

| 控件 | 手柄按键 | 游戏触发 | 用途 |
|---|---|---|---|
| 左摇杆 | 模拟轴 | `Left/Right/Up/Down` | 移动；倾斜 > 0.6 自动生成 D-pad，菜单里选光标 |
| `↑` `↓` `←` `→` | `DPadUp/Down/Left/Right` | `MenuUp/Down/Left/Right` | 菜单光标、下蹲、上下梯 |
| `A` | `A` | `Jump` + `Select` | 跳；菜单确认；标题画面开局；大厅加入 |
| `B` | `B` | `Quack` + `Cancel` | 叫；菜单返回 |
| `X` | `X` | `Shoot` + `Menu1` | 射击；菜单 1 |
| `Y` | `Y` | `Grab` + `Menu2` | 抓取；大厅里打开 `PLAY ONLINE` |
| `LB` | `LeftShoulder` | `Strafe` | 平移 |
| `RB` | `RightShoulder` | `Ragdoll` | 布娃娃模式 |
| `START` | `Start` | `Start` | 暂停菜单；大厅占位加入 |
| `BACK` | `Back` | `OptionButton` | 第二菜单 |
| `EDIT` | — | — | 编辑布局 |

映射和真实 Xbox 手柄完全一致（见 `Input.cs` 的 `XBOX GAMEPAD` 预设），所以游戏画的
按键图标、`DEVICE DEFAULTS` 里显示的按钮，和屏幕上点的是同一套。

死区 0.6，和 `InputProfile.UpdateStickPress` 把摇杆转成 D-pad 的阈值取值相同，
这样"摇杆推到了"和"菜单高亮动了"是同一时刻。

布局按手柄摆位：左摇杆在左下，ABXY 菱形在右下拇指落点，`LB`/`RB` 在菱形上方，
`EDIT` 在左上，其余按象限分布。控件尺寸随屏幕短边缩放（0.72~1.45 倍），异形屏下按安全区避让。

### 编辑布局

1. 点左上 `EDIT`（或游戏内 `OPTIONS → ANDROID → EDIT TOUCH LAYOUT`）
2. 点控件选中（黄色描边）
3. 拖动改位置
4. `+` / `-` 改大小（0.55x ~ 2.2x）
5. `RESET` 恢复默认（或 `OPTIONS → ANDROID → RESET TOUCH LAYOUT`）
6. `DONE` 保存

布局存在 `SharedPreferences`（`duckgame_controls`），重启保留。

## OTG 自动隐藏 / 本地多人

通过 `InputManager.InputDeviceListener` 监听：

- USB / 蓝牙键盘
- USB / 蓝牙手柄、摇杆、D-pad
- 鼠标单独连接不会隐藏（鼠标不能独立操作游戏）
- 排除内置触摸屏、`gpio-keys`、电源/音量/耳机键、`uinput`、指纹、
  `goodix`、`pmic`、`qcom`、`mtk`、触摸/传感器/虚拟设备
- 开关在 `OPTIONS → ANDROID → Hide With Gamepad / Keyboard`（默认开）；
  某些机型误报时直接关掉即可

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

对外表现和电脑版一致：进大厅后打开 `PLAY ONLINE`，`CREATE GAME` 开主机、
`BROWSE GAMES` 搜局域网主机。`BROWSE GAMES` 走的是 `NCBasic` 的 UDP 广播，
端口 **UDP 1337**。

### 主机

标题画面 → 进大厅 → `ONLINE`（或键盘 `Q`）→ `CREATE GAME`。

调试时也可以绕过界面直接进大厅：

```powershell
adb shell am start -n com.duckgame.rebuilt/crc644bce61bee332762a.MainActivity `
  --es duckgame_mode lobby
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

然后在手机的大厅里用 `BROWSE GAMES` 搜（同网段会直接出现在列表里）。
如果搜不到：

1. Windows 防火墙放行 Duck Game / UDP 1337 入站
2. 确认电脑和手机在同一 Wi-Fi/网段
3. 检查 1337 是否被其他程序占用：

```powershell
Get-NetUDPEndpoint -LocalPort 1337 | Select-Object LocalAddress,LocalPort,OwningProcess
Get-Process -Id <PID>
```

### 加入

正常路径是在 `BROWSE GAMES` 里选主机。

搜不到时（主机不在同一广播域、路由器挡住广播、ZeroTier / Tailscale），用游戏里的
`PLAY ONLINE` → `JOIN BY IP`：

```text
标题画面 → 大厅 → ONLINE（或键盘 Q）→ JOIN BY IP → 输入 192.168.1.6:1337 → JOIN
```

不写端口默认 `1337`，全角标点会自动转半角，地址会记住。这是普通玩家能点的入口，
不是调试命令。

下面这些是**调试备用**通道，排查问题时才用。

调试 intent 直接进：

```powershell
adb shell am start -n com.duckgame.rebuilt/crc644bce61bee332762a.MainActivity `
  --es duckgame_mode join `
  --es duckgame_ip 192.168.1.6:1337
```

或者在游戏内打开控制台敲命令：

```text
~ 打开控制台
lanjoin 192.168.1.6:1337
```

### 已验证测试拓扑

- Redmi Note 12 Turbo：LAN 主机
- Android 模拟器：`duckgame_mode=join`，经 PC UDP 中转连接
- 客户端日志：`connection to ... succeeded!`

## 已修改的关键点

- [android/AndroidHost.cs](AndroidHost.cs)
  - 游戏内菜单与 Android 宿主之间的唯一桥接：触控/OTG/宽屏/存储/Mods 开关、更新检查、`JOIN BY IP` 原生输入框
  - 全部落到 `SharedPreferences`，UI 操作统一 post 到主线程
- [android/MainActivity.cs](MainActivity.cs)
  - SDL3 Activity、资源解包、多播锁
  - 启动参数与电脑一致（不再强制进大厅）；OTG 设备监听与自动隐藏
  - 启动游戏前把 `WidescreenWorld` 发布给渲染器
- [android/VirtualControls.cs](VirtualControls.cs)
  - Xbox 手柄子集：大左摇杆 + 彩色 ABXY + LB/RB + START/BACK；总开关、编辑模式、布局持久化
  - 不再注入 SDL 键盘事件，改成写 `TouchGamepad`
- [build/Stubs/TouchGamepad.cs](../build/Stubs/TouchGamepad.cs)
  - 触屏手柄的线程安全状态容器（按钮位掩码、双摇杆、扳机）
  - UI 线程写、游戏线程读，全部同一把锁
- [DuckGame/src/MonoTime/Input/XInputPad.cs](../DuckGame/src/MonoTime/Input/XInputPad.cs)
  - `GetState(0)` 按位并入 `TouchGamepad`，并把 `isConnected` 报为已连接（真正的原生手柄通路）
- [DuckGame/src/MonoTime/UI/AndroidOptionsMenu.cs](../DuckGame/src/MonoTime/UI/AndroidOptionsMenu.cs)
  - `OPTIONS → ANDROID` 菜单本体
- [DuckGame/src/MonoTime/Options.cs](../DuckGame/src/MonoTime/Options.cs)
  - 把 `ANDROID` 子菜单挂进暂停菜单
- [DuckGame/src/DuckGame/Levels/TitleScreen/TitleScreen.cs](../DuckGame/src/DuckGame/Levels/TitleScreen/TitleScreen.cs)
  - 把 `ANDROID` 子菜单挂进标题画面的 OPTIONS
- [DuckGame/src/MonoTime/Render/Graphics.cs](../DuckGame/src/MonoTime/Render/Graphics.cs)
  - 分离两个视口：`_screenViewport`（居中 16:9，UI 用）与设备视口（全屏，世界用）
  - `SetFullViewport()` / `SetLetterboxViewport()` 成对使用；`SetScissorRectangle` 锚定 16:9 基准
- [DuckGame/src/MonoTime/Layer.cs](../DuckGame/src/MonoTime/Layer.cs)
  - `Begin` 按 `allowTallAspect` 选视口，`End` 无条件还原
- [DuckGame/src/DuckGame/Levels/TeamSelect2/TeamSelect2.cs](../DuckGame/src/DuckGame/Levels/TeamSelect2/TeamSelect2.cs)
  - `PLAY ONLINE` 里挂 `JOIN BY IP`（仅 Android）
- [DuckGame/src/MonoTime/MonoMain.cs](../DuckGame/src/MonoTime/MonoMain.cs)
  - Android 强制前台焦点
- [DuckGame/src/DuckGame/Network/NCBasic.cs](../DuckGame/src/DuckGame/Network/NCBasic.cs)
  - UDP 广播 + Android 多播锁
- [build/Stubs/AndroidRuntime.cs](../build/Stubs/AndroidRuntime.cs)
  - 宿主在游戏启动前注入的路径与开关（含 `WidescreenWorld`）

## 已知问题 / 下一步

- OTG 检测/多人手柄尚未用真实扩展坞/手柄回归
- 触控只覆盖单人；P2 需外接手柄或键盘加入，触控没有 P2 控件
- **标题画面已恢复**（走电脑版 BIOS → 标题 → START），但标题电视/`wideScreen`
  这类 RenderTarget 在部分机型上仍可能黑屏，需要实机回归
- 宽屏铺满后手机横向视野比 16:9 的电脑宽约 22%，跨平台联机时是视野差异；
  不需要就把 `Widescreen World` 关掉
- 没有 Steam，所以 `PLAY ONLINE` 里的联机入口是 `BROWSE GAMES` + `JOIN BY IP`
- Steam 大厅、创意工坊、Mod、Discord RPC、TTS 已禁用
- 未做 32 位 ARM；未按 Android 16 的 16 KB page size 重新链接
- debug 证书，公开分发前需要 release 签名和版权确认

下一步：

1. 用真实 OTG 扩展坞 + 2~4 个手柄做本地合作回归
2. 实机确认标题画面 + LAN 搜索在真机上的表现
3. 16:9 与 20:9 两种屏幕各回归一遍菜单比例与关卡铺满
4. release 签名 + 16 KB page size

> 素材与代码版权归 Duck Game 原作者及 DGR 贡献者；公开分发前请确认授权。
