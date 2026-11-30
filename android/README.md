# Duck Game Rebuilt — Android 移植

把 [TheFlyingFoool/DuckGameRebuilt](https://github.com/TheFlyingFoool/DuckGameRebuilt)
运行到 Android 的移植工程。目标：**arm64 手机/平板 + 触屏/外接键鼠/手柄 + 局域网联机**。

源码与发布：

```text
https://github.com/Xiaodu2638/DuckGame-Android
https://github.com/Xiaodu2638/DuckGame-Android/releases
```

## 安装

要求 **Android 15+（minSdk 35）**、arm64-v8a。APK 约 228 MB。

> minSdk 从 24 提到了 35。Android 14 及更早的设备装不上，这是刻意的取舍：移植只
> 维护一条现代 API 路径，`SystemUiVisibility`、`GetRealMetrics` 这类为旧系统写的
> 分支已经删掉，代码里不再有按 `Build.VERSION.SdkInt` 判断的死分支。

从 Releases 下载 `DuckGameRebuilt-Android-<N>-arm64.apk` 后：

```powershell
adb install -r DuckGameRebuilt-Android-26-arm64.apk
```

或者直接把 APK 传到手机点开安装。

> **跨版本升级必须先卸载。** CI 每次构建都重新生成 debug keystore，所以每个版本
> 签名都不同，`adb install -r` 会报 `INSTALL_FAILED_UPDATE_INCOMPATIBLE`。
> 卸载会一并删除应用私有目录里的存档。详见[签名](#签名)。

应用内不再有更新检查，原因同上。

## 启动流程：和电脑一样

**没有开屏输入 IP 的原生菜单。** App 一启动就是电脑版那套流程：

```text
标题画面 → 按 START → 大厅
```

这和桌面版不带启动参数时完全一致（桌面的 BIOS 开场要显式加 `-intro`，默认不播放）。

和电脑唯一的差别是没有 Steam，所以：

- 开主机：标题画面 → 大厅 → `PLAY ONLINE` → `CREATE GAME`
- 加别人的主机：同样的 `PLAY ONLINE` → `BROWSE GAMES`，局域网主机自动出现
- 搜不到（跨网段 / ZeroTier / Tailscale / 路由器隔离广播）：用
  `PLAY ONLINE` → `JOIN BY IP`，手输 `192.168.1.6:1337`；不写端口默认 `1337`
- 单机：大厅里直接 `SELECT` 开局

`JOIN BY IP` 弹的是 Android 原生输入框，软键盘一定能出来（游戏自带的输入菜单走
`imm32`，是 Windows 专用 P/Invoke，Android 上无法弹键盘）。地址会记住。

原生启动器上的开关全部搬进了游戏内的 **`OPTIONS → ANDROID`** 菜单。

## 全屏与系统栏

应用被系统识别为**游戏**：`android/Properties/AndroidManifest.xml` 里声明了
`android:appCategory="game"`，系统据此按游戏处理（游戏模式、部分 ROM 对游戏隐藏
自身通知）。

运行时再把状态栏和导航栏收起来，只用一条现代路径：

```csharp
Window.InsetsController.Hide(
    WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
InsetsController.SystemBarsBehavior =
    (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
```

`WindowInsetsController` 是 API 30+ 的正式 API。既然最低版本是 35，就没有旧路径
了：`View.SystemUiVisibility`（API 30 废弃）和为 API 24–29 写的
`WindowManagerFlags.Fullscreen` 回退都已删除；`Window.SetDecorFitsSystemWindows`
在 API 35+ 被平台忽略（行为等同于 `false`，也就是这里想要的 edge-to-edge），所以
也不再调用它。

`SystemBarsBehavior` 设为 `ShowTransientBarsBySwipe`：从边缘滑出时只显示半透明浮层，
不会把游戏压缩。窗口失焦回来（`OnWindowFocusChanged`）会重新收起。

面板尺寸用 `WindowManager.CurrentWindowMetrics.Bounds` 取。注意绑定里它是**属性**
而不是 Java 的 `getCurrentWindowMetrics()` 方法——按 Java 方法名写会编译失败；
另外在 `DuckGame.Android` 命名空间内必须写 `global::Android.Graphics.Rect`，
否则 `Android.Graphics` 会被解析成不存在的嵌套命名空间。

## OPTIONS → ANDROID

`OPTIONS` 在标题画面的 OPTIONS 光束里、以及大厅/游戏内的暂停菜单里都能进。

| 项目 | 作用 |
|---|---|
| `On-screen Controls` | 触屏虚拟按键总开关，关掉后一个像素都不占 |
| `Hide With Gamepad` | 接入外接键鼠/手柄后自动隐藏虚拟按键，拔掉恢复（默认开） |
| `EDIT TOUCH LAYOUT` / `RESET TOUCH LAYOUT` | 进入拖拽改布局 / 恢复默认 |
| `Widescreen World` | 关卡画面铺满整屏，菜单/HUD 保持 16:9（需重启，默认开） |
| `Save To /DuckGameRebuilt` | 用共享存储还是应用私有目录（需重启） |
| `GRANT STORAGE ACCESS` | 跳到系统“所有文件访问”授权页 |
| `Load Mods` | 下次启动是否加载 `Mods/`（需重启） |

菜单宽度固定 260（授权画布 320 宽）。**加菜单项时注意文字长度**：菜单字体是
8px/字符，toggle 行要给右侧 `ON OFF` 留约 48px，所以标签最多约 24 字符、纯文本行
最多约 30 字符，超了就会画到边框外面。

首次启动会弹一次存储授权提示；拒绝也能正常玩，只是用私有目录，之后可以在这里再开。

## 分辨率

Duck Game 的镜头和 UI 是按 16:9 的 320×180 逻辑画布画的，而手机常见 20:9。这里把
两者拆开：

| 层 | 视口 | 结果 |
|---|---|---|
| 关卡世界（GAME / BLOCKS / PARALLAX / 光照 …） | 整个屏幕 | 铺满，左右无黑边，横向多看约 22% 场景 |
| 菜单 / HUD / 控制台 | 居中 16:9 | 比例与电脑版一致，圆形不会变椭圆 |

判定依据是层自己相机的宽高比，不是写死层名：过场和菜单相机是 320×180，自动落回
16:9；游戏内 `FollowCam` 按真实屏幕比例算尺寸，自动铺满。

### 面板尺寸怎么来的

SDL 在 Android 上报告的 adapter 模式是一个**虚拟桌面尺寸**（常见 800×450），不是
真实面板。宿主在游戏启动前取真实尺寸写进 `AndroidRuntime.SurfaceWidth/Height`，
按这个顺序取第一个有效值：

1. `DisplayMetrics` / `GetRealMetrics()`
2. `Window.DecorView` 尺寸
3. `Resources.DisplayMetrics`
4. 兜底 1920×1080

最后按「长边当宽度」归一化，保证横屏。**没有写死任何机型尺寸**：16:9 屏幕
（1920×1080）letterbox 正好铺满；20:9 手机左右留黑边；4:3 平板上下留黑边。这是
16:9 内容在任何屏幕上的正确行为。

### 三处都要写，少一处就会拉伸

分辨率要在三个层次上同时对上，历史 bug 都是漏了其中一层：

| 层次 | 写在哪 | 漏了会怎样 |
|---|---|---|
| 分辨率列表 | `Resolution.Initialize` 只注册这一个真实尺寸 | 菜单里显示 800×450 这种假值 |
| 游戏认为的尺寸 | `MonoMain._adapterW/_adapterH` | 下游 letterbox、变换矩阵全部按错尺寸算 |
| **swap chain** | `graphics_PreparingDeviceSettings`、`MonoMain` 构造函数、`Resolution.Apply` | 后备缓冲仍是 FNA 默认 800×480，被 `SurfaceFlinger` 非等比放大到整块 SurfaceView——横向 3.3 倍、纵向 2.53 倍，**这就是左右拉伸** |

「真实屏幕比例」只有一个来源：`Graphics.worldReferenceWidth/Height`（世界层实际画
进去的矩形）。相机比例、光照/离屏 target 尺寸、`Resolution.current` 记账都从这里取。
**不要**用 `Graphics.width/height` 算世界尺寸——那两个是 16:9 的 UI 空间。

副作用：**手机横向视野比 16:9 的电脑宽约 22%**，跨平台联机时能看到更多两侧。不想要
就把 `OPTIONS → ANDROID` 的 `Widescreen World` 关掉（需重启）。

## 虚拟按键

触屏不是模拟键盘，而是**模拟一个 Xbox 手柄**。游戏本身手柄优先：移动、动作、菜单
上下/确认/返回、大厅按 `START` 加入、按键图标提示、`DEVICE DEFAULTS` 页面全部走
同一条 `PadState` 通路。模拟手柄能一次拿到全部行为；模拟键盘只能逐个伪造，而且根本
进不了菜单。

### 布局

- 左上：`EDIT`
- 左下：左摇杆，占满左下象限
- 右下：`A` `B` `X` `Y` 菱形（A 绿 / B 红 / X 蓝 / Y 橙），贴拇指自然落点
- 菱形上方：`LB` / `RB`
- 右上：`START`（暂停菜单、大厅加入占位）、`BACK`（第二菜单，大厅里开 `PLAY ONLINE`）

**没有右摇杆。** 它只服务西部左轮瞄准和投票两处，却占掉拇指最顺手的那个角；去掉
之后 ABXY 才能落到右下拇指区。

**没有十字键。** 菜单导航不需要：`InputProfile.UpdateStickPress` 会把左摇杆超过 0.6
的偏移自动转成 D-pad 按下，菜单也直接接受摇杆轴向。去掉十字键腾出整个左上象限，
摇杆因此能更大、更低。

### 映射

| 控件 | 手柄按键 | 游戏触发 | 用途 |
|---|---|---|---|
| 左摇杆 | 模拟轴 | `Left/Right/Up/Down` | 移动；偏转 > 0.6 自动生成 D-pad |
| `A` | `A` | `Jump` + `Select` | 跳；菜单确认；开局；大厅加入 |
| `B` | `B` | `Quack` + `Cancel` | 叫；菜单返回 |
| `X` | `X` | `Shoot` + `Menu1` | 射击；菜单 1 |
| `Y` | `Y` | `Grab` + `Menu2` | 抓取；大厅打开 `PLAY ONLINE` |
| `LB` | `LeftShoulder` | `Strafe` | 平移 |
| `RB` | `RightShoulder` | `Ragdoll` | 布娃娃 |
| `START` | `Start` | `Start` | 暂停菜单；大厅占位加入 |
| `BACK` | `Back` | `OptionButton` | 第二菜单 |
| `EDIT` | — | — | 编辑布局 |

映射与真实 Xbox 手柄完全一致（`Input.cs` 的 `XBOX GAMEPAD` 预设），所以游戏画的
按键图标、`DEVICE DEFAULTS` 里显示的按钮，和屏幕上点的是同一套。

死区取 0.6，与 `UpdateStickPress` 的阈值相同，这样“摇杆推到了”和“菜单高亮动了”
是同一时刻。控件尺寸随屏幕短边缩放（0.72~1.45 倍），异形屏按安全区避让。

只做单人操作；P2 用外接手柄加入，两者可同时工作（按位合并，不互斥替换）。

### 编辑布局

1. 点左上 `EDIT`（或 `OPTIONS → ANDROID → EDIT TOUCH LAYOUT`）
2. 点控件选中（黄色描边）
3. 拖动改位置
4. `+` / `-` 改大小（0.55x ~ 2.2x）
5. `RESET` 恢复默认
6. `DONE` 保存

布局存在 `SharedPreferences`（`duckgame_controls`），重启保留。

## OTG 自动隐藏 / 本地多人

`InputManager.InputDeviceListener` 监听：

- USB / 蓝牙键盘
- USB / 蓝牙手柄、摇杆、D-pad
- 鼠标单独连接**不会**隐藏（鼠标不能独立操作游戏）
- 排除：内置触摸屏、`gpio-keys`、电源/音量/耳机键、`uinput`、指纹、
  `goodix`、`pmic`、`qcom`、`mtk`、触摸/传感器/虚拟设备

开关在 `OPTIONS → ANDROID → Hide With Gamepad`（默认开）。误报时直接关掉。

检测到外接设备后虚拟按键隐藏，拔掉恢复。手柄本地合作：接 1~8 个手柄，进入大厅后
每个按 `Start` 加入 `OPEN SLOT`。

日志逐个列出设备名、source、`external`、`virtual`，误判时能直接看出是哪个内置设备：

```powershell
adb logcat -s DuckGameAndroid
```

> OTG 检测和多人手柄代码已接好，但手上没有扩展坞和实体手柄，**未做真实插拔回归**。

## 外部 Mods / 地图目录

授权“所有文件访问”后会自动创建 `DuckGameRebuilt/`。存档位置有两种，由
`Save To /DuckGameRebuilt` 控制：

| 设置 | 路径 |
|---|---|
| 开（默认） | `/storage/emulated/0/DuckGameRebuilt/` |
| 关 | 应用私有目录（卸载即丢） |

## 联机

对外表现和电脑版一致：进大厅打开 `PLAY ONLINE`，`CREATE GAME` 开主机、
`BROWSE GAMES` 搜局域网。广播走 `NCBasic` 的 UDP，端口 **1337**（不是 TCP）。

### 主机

标题画面 → 大厅 → `PLAY ONLINE` → `CREATE GAME`。

调试时绕过界面直接进大厅：

```powershell
adb shell am start -n com.duckgame.rebuilt/crc644bce61bee332762a.MainActivity `
  --es duckgame_mode lobby
```

查看 IP：

```powershell
adb shell ip -f inet addr show wlan0
```

### 电脑开主机时怎么看端口

Windows：

```powershell
ipconfig
# 找 Wi-Fi / Ethernet 的 IPv4 地址，例如 192.168.1.20

netstat -ano -p UDP | findstr :1337
# UDP    0.0.0.0:1337    *:*     <PID>
```

搜不到时依次检查：

1. Windows 防火墙放行 Duck Game / UDP 1337 入站
2. 电脑和手机在同一 Wi-Fi / 网段
3. 1337 是否被别的程序占用：

```powershell
Get-NetUDPEndpoint -LocalPort 1337 | Select-Object LocalAddress,LocalPort,OwningProcess
Get-Process -Id <PID>
```

### 加入

正常路径是在 `BROWSE GAMES` 里选主机。

搜不到时（不在同一广播域、路由器挡广播、ZeroTier / Tailscale）用游戏里的
`PLAY ONLINE` → `JOIN BY IP`：

```text
标题画面 → 大厅 → ONLINE → JOIN BY IP → 输入 192.168.1.6:1337 → JOIN
```

不写端口默认 `1337`，全角标点自动转半角，地址会记住。这是普通玩家入口，不是调试命令。

调试备用通道：

```powershell
adb shell am start -n com.duckgame.rebuilt/crc644bce61bee332762a.MainActivity `
  --es duckgame_mode join `
  --es duckgame_ip 192.168.1.6:1337
```

或游戏内控制台：

```text
~ 打开控制台
lanjoin 192.168.1.6:1337
```

## 发布与签名

发布是自动的：递增 `android/DuckGame.Android.csproj` 的两个版本字段并推到 `main`，
CI 构建、打 `android-v<N>` tag、发布 Release。

```xml
<ApplicationVersion>26</ApplicationVersion>
<ApplicationDisplayVersion>1.4.8.5-android.26</ApplicationDisplayVersion>
```

> **两个字段必须一起改。** 它们是独立的属性，只改 `ApplicationVersion` 会得到
> `versionCode=26` 但 `versionName=...android.23` 的包（v24 就是这么错的）。

### 签名

CI 用**固定的 release keystore** 签名（存于仓库 secrets），所以任何版本都能直接覆盖
安装到旧版上，不需要卸载，也不会丢存档。

> 以前每次构建都新生成 debug keystore，导致每个版本证书都不同。装新版会报
> `INSTALL_FAILED_UPDATE_INCOMPATIBLE`（部分 ROM 显示成「缺少证书」），只能先卸载
> ——而卸载会删掉应用私有目录里的存档。这也是应用内更新被移除的原因。

#### 首次配置

在本地执行一次（密钥不会离开你的机器）：

```powershell
pwsh -File scripts/make-keystore.ps1
```

脚本会生成 `signing/duckgame-release.jks`（已被 `.gitignore` 排除）和它的 base64
副本，然后打印要填的三个 secrets：

| Secret | 值 |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | 脚本输出的 `.b64` 文件全部内容 |
| `ANDROID_KEYSTORE_PASSWORD` | 你输入的 store 密码 |
| `ANDROID_KEY_ALIAS` | 默认 `duckgame` |

填在 GitHub → Settings → Secrets and variables → Actions。

> **secrets 缺失时构建会直接失败**，不会悄悄退回 debug 签名。这是刻意的：静默
> 降级会产出一个新证书的 APK，而这个错误只有装的人才会发现。

#### CI 怎么做签名

`.github/workflows/android-build.yml` 里有两步：

1. `Provide the release keystore` —— 解码 base64 成文件，用 `keytool` 校验密码和
   alias 是否存在，然后写进 `GITHUB_ENV`
2. `Sign the APK with the release keystore` —— `zipalign` 对齐后用 `apksigner` 重签，
   再用 `keytool` 从 keystore 里取出证书指纹、与 APK 实际的证书比对，**不一致就
   失败**

用 `apksigner` 显式重签而不是设 MSBuild 签名属性，是因为那些属性名无法从文档确认；
属性写错会被静默忽略，产出的仍是新 debug 证书的包——正是要修的这个 bug，且只有安装
时才会暴露。直接调 SDK 自己的工具就没有推断空间。

#### 换机器 / 备份

**keystore 一旦丢失，所有已安装的版本就再也无法更新**（只能卸载重装，存档丢失）。
请把 `signing/duckgame-release.jks` 和密码备份到密码管理器或离线介质。

keystore 绝不能提交进仓库：谁拿到它，就能签出被 Android 视为「同一个 App」的更新包。

## 代码结构

| 文件 | 职责 |
|---|---|
| [android/MainActivity.cs](MainActivity.cs) | SDL3 Activity、资源解包、多播锁、全屏/系统栏、OTG 监听、面板尺寸发布 |
| [android/AndroidHost.cs](AndroidHost.cs) | 游戏菜单与 Android 宿主之间的唯一桥接；开关全部落 `SharedPreferences`，UI 操作统一 post 主线程 |
| [android/VirtualControls.cs](VirtualControls.cs) | 触屏手柄覆盖层：绘制、命中测试、编辑模式、布局持久化 |
| [build/Stubs/TouchGamepad.cs](../build/Stubs/TouchGamepad.cs) | 触屏手柄的线程安全状态容器（按钮位掩码、双摇杆、扳机），一把锁 |
| [DuckGame/src/MonoTime/Input/XInputPad.cs](../DuckGame/src/MonoTime/Input/XInputPad.cs) | `GetState(0)` 按位并入 `TouchGamepad`，`isConnected` 报为已连接 |
| [DuckGame/src/MonoTime/UI/AndroidOptionsMenu.cs](../DuckGame/src/MonoTime/UI/AndroidOptionsMenu.cs) | `OPTIONS → ANDROID` 菜单本体 |
| [DuckGame/src/MonoTime/Render/Graphics.cs](../DuckGame/src/MonoTime/Render/Graphics.cs) | 两个视口：`_screenViewport`（居中 16:9，UI 用）与设备视口（全屏，世界用）；`worldReference*` |
| [DuckGame/src/MonoTime/Resolution.cs](../DuckGame/src/MonoTime/Resolution.cs) | 只注册真实面板尺寸；`Apply` 里把 swap chain 钉在面板尺寸 |
| [DuckGame/src/MonoTime/MonoMain.cs](../DuckGame/src/MonoTime/MonoMain.cs) | 用宿主发布的尺寸覆盖 adapter；`PreparingDeviceSettings` 设后备缓冲 |
| [DuckGame/src/MonoTime/Layer.cs](../DuckGame/src/MonoTime/Layer.cs) | `Begin` 按 `allowTallAspect` 选视口，`End` 无条件还原 |
| [DuckGame/src/DuckGame/Levels/TeamSelect2/TeamSelect2.cs](../DuckGame/src/DuckGame/Levels/TeamSelect2/TeamSelect2.cs) | `PLAY ONLINE` 里挂 `JOIN BY IP`（仅 Android） |
| [DuckGame/src/DuckGame/Network/NCBasic.cs](../DuckGame/src/DuckGame/Network/NCBasic.cs) | UDP 广播 + Android 多播锁 |
| [build/Stubs/AndroidRuntime.cs](../build/Stubs/AndroidRuntime.cs) | 宿主在游戏启动前注入的路径与开关 |

移植相关的行为在共享代码里一律用 `#if ANDROID` 包起来，保持上游源码可对比。
新增 Android 改动请继续这么写。

## 编译警告

移植自己的代码（`android/`、`build/Stubs/`）**零警告**，上游 vendored 代码的警告在
`DuckGame.Android.csproj` 的 `NoWarn` 里按码屏蔽。

两类是有意**不**屏蔽的，回归时会立刻暴露：

| 码 | 原因 |
|---|---|
| `CA1422` | 调用了在支持的平台上已废弃的 API。minSdk 还是 24 时它指向 `SetDecorFitsSystemWindows` 和 `GetRealMetrics`；两者都已换成现代等价物，所以这里必须保持 0 |
| `CS8981` | 全小写的类型名。`build/Stubs` 里那一个在声明处用 `#pragma` 局部抑制，而不是项目级屏蔽 |

上游那些属于「2014 年的代码遇上 .NET 10 分析器」：`CS8632`（可空标注）、`IL3000`
（单文件下的 `Assembly.Location`）、`SYSLIB0014`（`WebClient`）、`SYSLIB0006`
（`Thread.Abort`）、`CS0642`（空语句）等。修它们意味着大范围改动 vendored 源码，
与上游 diff 变大却没有任何运行时收益，所以按码屏蔽并在 csproj 里注明每条的来源。

> 这些警告的数量和上游快照是否过旧**没有关系**：`DuckGame/src/` 主体是原版 Duck
> Game 的反编译源码，上游一直原样保留，即使今天同步最新上游，这批警告也一个不少。

## 已知问题 / 下一步

- OTG 检测与多人手柄未用真实扩展坞/手柄回归
- 触控只覆盖单人；P2 需外接手柄或键盘加入
- 标题画面的电视/`wideScreen` RenderTarget 在部分机型上可能黑屏，需实机回归
- 宽屏铺满后手机横向视野比 16:9 电脑宽约 22%，跨平台联机时是视野差异
- 没有 Steam，联机入口是 `BROWSE GAMES` + `JOIN BY IP`
- Steam 大厅、创意工坊、Discord RPC、TTS 已禁用（禁用而非删除，保持与上游可对比）
- 未做 32 位 ARM
- 原生库只按 4 KB 页对齐（`0x1000`），未按 Android 16 的 16 KB page size 重新链接
- debug 证书，公开分发前需要 release 签名和版权确认

下一步：

1. 真实 OTG 扩展坞 + 2~4 个手柄做本地合作回归
2. 16:9 与 20:9 各回归一遍菜单比例与关卡铺满
3. 固定 release keystore，恢复应用内更新
4. 16 KB page size

> 素材与代码版权归 Duck Game 原作者及 DGR 贡献者；公开分发前请确认授权。
