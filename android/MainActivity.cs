using System;
using System.IO;
using System.IO.Compression;
using Android.App;
using Android.Content.PM;
using Android.Content.Res;
using Android.Hardware.Input;
using Android.Net.Wifi;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using Sdl = SDL3.SDL;
using SysEnv = System.Environment;
using Org.Libsdl.App;

namespace DuckGame.Android
{
    [Activity(
        Label = "Duck Game Rebuilt",
        MainLauncher = true,
        Exported = true,
        Icon = "@drawable/icon",
        HardwareAccelerated = true,
        ScreenOrientation = ScreenOrientation.Landscape,
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.Keyboard |
                               ConfigChanges.KeyboardHidden | ConfigChanges.Navigation | ConfigChanges.UiMode,
        Theme = "@android:style/Theme.NoTitleBar.Fullscreen")]
    public class MainActivity : SDLActivity
    {
        private const string Tag = "DuckGameAndroid";
        private const string ContentVersion = "1.4.8.5-a2";
        private static bool _started;

        // Optional debug entry points, still reachable with adb:
        //   --es duckgame_mode join --es duckgame_ip 192.168.1.6:1337
        // The app no longer shows a menu, so with no extras it boots into the
        // normal title screen like the desktop build.
        private string _launchMode;
        private string _joinAddress;

        private WifiManager.MulticastLock _multicastLock;
        private VirtualControlsOverlay _virtualControls;
        private InputManager _inputManager;
        private InputDeviceListener _inputDeviceListener;
        private bool _otgConnected;

        protected override void OnCreate(Bundle savedInstanceState)
        {
            // No native launcher any more: the app boots straight into Duck
            // Game's own title screen and every switch that used to live in
            // the launcher is in OPTIONS -> ANDROID inside the game.
            AndroidHost.Attach(this);

            string mode = Intent?.GetStringExtra("duckgame_mode");
            if (!string.IsNullOrEmpty(mode))
            {
                _launchMode = mode;
                _joinAddress = Intent.GetStringExtra("duckgame_ip");
            }

            base.OnCreate(savedInstanceState);
            Window.AddFlags(global::Android.Views.WindowManagerFlags.KeepScreenOn);
            HideSystemUi();

            // The insets controller can silently drop the request before the
            // decor view is attached, so repeat it once the first layout pass
            // has happened. Cheap and idempotent.
            Window.DecorView.Post(() => HideSystemUi());

            // First run after the launcher was removed: make sure the shared
            // save folder exists so mods/levels keep landing where they did.
            PrepareStorageFolders();

            CreateVirtualControls();
            SetupInputDeviceWatcher();
        }

        protected override void OnResume()
        {
            base.OnResume();
            // OnPause turns the pad off so a held button cannot survive the
            // background; turn it back on for whichever state the touch option
            // and OTG detection settle on in RefreshOtgState.
            TouchGamepad.Connected = true;
            TouchGamepad.TouchControlsAllowed = AndroidHost.TouchControls;
            RefreshOtgState();
            try
            {
                var wifi = (WifiManager)GetSystemService(global::Android.Content.Context.WifiService);
                _multicastLock = wifi?.CreateMulticastLock("DuckGameLAN");
                if (_multicastLock != null)
                {
                    _multicastLock.SetReferenceCounted(false);
                    _multicastLock.Acquire();
                }
            }
            catch (System.Exception e)
            {
                Log.Warn(Tag, "Could not acquire multicast lock: " + e.Message);
            }
        }

        protected override void OnPause()
        {
            try
            {
                _multicastLock?.Release();
            }
            catch
            {
            }
            _multicastLock = null;
            _virtualControls?.SaveLayout();
            // Drop every held button and axis before the game stops looking at
            // the pad, so nothing is still down when the activity resumes. This
            // also stops the pad from claiming input while in the background.
            TouchGamepad.ReleaseAll();
            TouchGamepad.Active = false;
            base.OnPause();
        }

        protected override void OnDestroy()
        {
            if (_inputManager != null && _inputDeviceListener != null)
            {
                _inputManager.UnregisterInputDeviceListener(_inputDeviceListener);
            }
            AndroidHost.Detach(this);
            base.OnDestroy();
        }

        public override void OnWindowFocusChanged(bool hasFocus)
        {
            base.OnWindowFocusChanged(hasFocus);
            if (hasFocus)
            {
                HideSystemUi();
            }
        }

        /// <summary>
        /// Puts the game into true fullscreen.
        ///
        /// A 2640x1216 screenshot showed the status bar still drawn over the
        /// game: rows 0..52 were black with the clock and battery in them, and
        /// the game surface started at row 53. Setting View.SystemUiVisibility
        /// alone was not doing it, because that path is deprecated and no longer
        /// reliably hides the bar.
        ///
        /// Two mechanisms, because neither covers every API level:
        ///
        ///   WindowInsetsController (API 30+) is the supported way to hide the
        ///   status and navigation bars. Its Beat system UI visibility flags
        ///   make the bars come back only as a translucent swipe-in overlay
        ///   instead of relayouting the game.
        ///
        ///   WindowManagerFlags.Fullscreen plus the legacy system-UI flags are
        ///   the fallback for API 24..29, where WindowInsetsController does not
        ///   exist.
        ///
        /// The manifest also declares android:appCategory="game", which is what
        /// makes the system treat the app as a game (game mode, and OEM shells
        /// hide their notifications for it) rather than a normal app.
        /// </summary>
        private void HideSystemUi()
        {
            if (Window?.DecorView == null)
            {
                return;
            }

            // FLAG_FULLSCREEN hides the status bar and lets the surface own the
            // whole window. The layout flags stop the decor from being inset.
            Window.AddFlags(
                global::Android.Views.WindowManagerFlags.Fullscreen |
                global::Android.Views.WindowManagerFlags.LayoutNoLimits |
                global::Android.Views.WindowManagerFlags.LayoutInScreen);

            if ((int)Build.VERSION.SdkInt >= 30)
            {
                global::Android.Views.IWindowInsetsController controller =
                    Window.InsetsController;
                if (controller != null)
                {
                    // Edge-to-edge: the game draws behind the bars before they
                    // retract, so there is no resize flash. Deprecated on newer
                    // API levels but harmless there -- VANILLA_ICE_CREAM and up
                    // behave as if it were false anyway.
                    Window.SetDecorFitsSystemWindows(false);
                    controller.Hide(
                        global::Android.Views.WindowInsets.Type.StatusBars() |
                        global::Android.Views.WindowInsets.Type.NavigationBars());
                    // SystemBarsBehavior is exposed as int, not as the enum, so
                    // the value has to be cast explicitly.
                    controller.SystemBarsBehavior =
                        (int)global::Android.Views.WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                    return;
                }
            }

            Window.DecorView.SystemUiVisibility = (global::Android.Views.StatusBarVisibility)(
                global::Android.Views.SystemUiFlags.LayoutStable |
                global::Android.Views.SystemUiFlags.LayoutHideNavigation |
                global::Android.Views.SystemUiFlags.LayoutFullscreen |
                global::Android.Views.SystemUiFlags.HideNavigation |
                global::Android.Views.SystemUiFlags.Fullscreen |
                global::Android.Views.SystemUiFlags.ImmersiveSticky);
        }

        private void CreateVirtualControls()
        {
            _virtualControls = new VirtualControlsOverlay(this)
            {
                ControlsEnabled = AndroidHost.TouchControls
            };
            AndroidHost.Overlay = _virtualControls;
            AddContentView(_virtualControls, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));
        }

        private void SetupInputDeviceWatcher()
        {
            try
            {
                _inputManager = (InputManager)GetSystemService(
                    global::Android.Content.Context.InputService);
                if (_inputManager != null)
                {
                    _inputDeviceListener = new InputDeviceListener(RefreshOtgState);
                    _inputManager.RegisterInputDeviceListener(
                        _inputDeviceListener, new Handler(Looper.MainLooper));
                }
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "InputManager watcher failed: " + e.Message);
            }
            RefreshOtgState();
        }

        private sealed class InputDeviceListener : Java.Lang.Object, InputManager.IInputDeviceListener
        {
            private readonly Action _changed;

            public InputDeviceListener(Action changed)
            {
                _changed = changed;
            }

            public void OnInputDeviceAdded(int deviceId)
            {
                _changed();
            }

            public void OnInputDeviceChanged(int deviceId)
            {
                _changed();
            }

            public void OnInputDeviceRemoved(int deviceId)
            {
                _changed();
            }
        }

        internal void RefreshOtgState()
        {
            if (_inputManager == null || _virtualControls == null)
            {
                return;
            }

            // Touch controls switched off in OPTIONS -> ANDROID: nothing to
            // hide or restore, and OTG detection is irrelevant.
            if (!AndroidHost.TouchControls)
            {
                _otgConnected = false;
                _virtualControls.ControlsEnabled = false;
                return;
            }
            _virtualControls.ControlsEnabled = true;

            if (!AndroidHost.OtgAutoHide)
            {
                _otgConnected = false;
                _virtualControls.Visibility = ViewStates.Visible;
                return;
            }

            bool external = false;
            int gamepads = 0;
            string names = string.Empty;
            try
            {
                foreach (int id in _inputManager.GetInputDeviceIds())
                {
                    global::Android.Views.InputDevice device = _inputManager.GetInputDevice(id);
                    if (device == null)
                    {
                        continue;
                    }

                    InputSourceType sources = device.Sources;
                    Log.Info(Tag, "Input " + id + ": name='" + device.Name +
                                  "' sources=" + sources + " external=" + device.IsExternal +
                                  " virtual=" + device.IsVirtual);

                    if (device.IsVirtual || IsBuiltInInputDevice(device.Name) ||
                        (sources & InputSourceType.Touchscreen) != 0)
                    {
                        continue;
                    }

                    bool isPad = (sources & (InputSourceType.Gamepad | InputSourceType.Joystick |
                                             InputSourceType.Dpad)) != 0;
                    bool isKeyboard = (sources & InputSourceType.Keyboard) != 0;
                    if (!isPad && !isKeyboard)
                    {
                        continue;
                    }

                    bool isExternal;
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                    {
                        isExternal = device.IsExternal;
                    }
                    else
                    {
                        isExternal = true;
                    }

                    if (isExternal)
                    {
                        external = true;
                        if (isPad)
                        {
                            gamepads++;
                        }
                        names += (names.Length == 0 ? string.Empty : ", ") + device.Name;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "Could not enumerate input devices: " + e.Message);
            }

            if (external != _otgConnected)
            {
                _otgConnected = external;
                Log.Info(Tag, external
                    ? "OTG input connected, hiding virtual controls: " + names
                    : "OTG input disconnected, showing virtual controls");
                Toast.MakeText(this,
                    external
                        ? (gamepads > 0
                            ? "OTG 已连接（" + gamepads + " 个手柄），虚拟按键已隐藏"
                            : "OTG 已连接，虚拟按键已隐藏")
                        : "OTG 已断开，虚拟按键已恢复",
                    ToastLength.Short)?.Show();
            }

            // A hidden view stops receiving pointer events, including the "up"
            // that would release a held button. Clear the overlay's own pressed
            // highlights as well as the pad state, so nothing looks held when the
            // overlay comes back and an external controller never inherits a
            // stuck input from it.
            if (external)
            {
                _virtualControls.ReleaseHeldInput();
            }
            _virtualControls.Visibility = external ? ViewStates.Gone : ViewStates.Visible;
        }

        private static bool IsBuiltInInputDevice(string name)
        {
            string lower = (name ?? string.Empty).ToLowerInvariant();
            return lower.Contains("gpio") ||
                   lower.Contains("keypad") ||
                   lower.Contains("power") ||
                   lower.Contains("volume") ||
                   lower.Contains("headset") ||
                   lower.Contains("jack") ||
                   lower.Contains("uinput") ||
                   lower.Contains("goodix") ||
                   lower.Contains("fpc") ||
                   lower.Contains("pmic") ||
                   lower.Contains("qcom") ||
                   lower.Contains("haptic") ||
                   lower.Contains("sensor") ||
                   lower.Contains("hall") ||
                   lower.Contains("stylus") ||
                   lower.Contains("touchpanel") ||
                   lower.Contains("touch panel") ||
                   lower.Contains("tp_") ||
                   lower.Contains("_tp") ||
                   lower.Contains("button") ||
                   lower.Contains("mtk") ||
                   lower.Contains("virtual");
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            RefreshOtgState();
        }

        protected override string[] GetLibraries()
        {
            // Order matters: SDL3 must be resident before FNA3D/FAudio.
            return new[] { "SDL3", "FAudio", "FNA3D" };
        }

        protected override void Main()
        {
            if (_started)
            {
                return;
            }
            _started = true;

            // SDLActivity calls Main() from a raw Java thread. Run the .NET
            // game on a thread created by the managed runtime so Mono has a
            // fully initialised thread state (otherwise assembly loading can
            // abort while resolving System.Private.CoreLib).
            var gameThread = new System.Threading.Thread(RunGame, 16 * 1024 * 1024)
            {
                Name = "DuckGameMain",
                IsBackground = false
            };
            gameThread.Start();
            gameThread.Join();
        }

        private void RunGame()
        {
            try
            {
                string root = FilesDir.AbsolutePath;
                AndroidRuntime.StorageRoot = root;
                AndroidRuntime.GameRoot = root;
                // Renderer diagnostics (viewport/camera aspect) go to logcat
                // alongside the rest of the port's messages, but only after
                // StorageRoot exists so Trace() has somewhere to write.
                AndroidRuntime.LogSink = message => Log.Info(Tag, message);

                // Declare the touch pad before the game initialises its input, so
                // Input.EnumerateGamepads (which runs once, at startup, and only
                // wraps XInputPads that already report connected) binds a player
                // slot to it. Doing this from the overlay constructor covers the
                // normal path; repeating it here makes the window explicit rather
                // than dependent on that ordering.
                TouchGamepad.Connected = true;
                TouchGamepad.Active = AndroidHost.TouchControls;
                TouchGamepad.TouchControlsAllowed = AndroidHost.TouchControls;

                string externalRoot = PrepareExternalSaveRoot();
                AndroidRuntime.ExternalSaveRoot = externalRoot;
                string modsPath = externalRoot != null
                    ? Path.Combine(externalRoot, "Mods")
                    : Path.Combine(root, "DuckGame", "Mods");
                bool hasMods = false;
                try
                {
                    if (Directory.Exists(modsPath))
                    {
                        foreach (string entry in Directory.GetFileSystemEntries(modsPath))
                        {
                            if (Directory.Exists(entry))
                            {
                                hasMods = true;
                                break;
                            }
                        }
                    }
                }
                catch
                {
                }
                Log.Info(Tag, externalRoot != null
                    ? "User save folder: " + externalRoot
                    : "User save folder: private app storage");
                Log.Info(Tag, "Mods folder: " + modsPath + " (present=" + hasMods + ")");

                SysEnv.SetEnvironmentVariable("FNADROID", "1");
                SysEnv.SetEnvironmentVariable("FNA_PLATFORM_BACKEND", "SDL3");
                SysEnv.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "OpenGL");
                SysEnv.SetEnvironmentVariable("FNA_GRAPHICS_ENABLE_HIGHDPI", "0");
                SysEnv.SetEnvironmentVariable("FNA_GAMEPAD_NUM_GAMEPADS", "8");
                SysEnv.SetEnvironmentVariable("FNA_KEYBOARD_USE_SCANCODES", "1");
                SysEnv.CurrentDirectory = root;

                // The renderer reads this once, during Graphics.Initialize, so it
                // has to be published before Program.Main runs.
                AndroidRuntime.WidescreenWorld = AndroidHost.WidescreenWorld;

                // SDL's adapter mode on Android is a virtual desktop size, not
                // the panel, so the host supplies the real drawable size for
                // MonoMain to size the game with.
                //
                // Order matters: this runs from Main(), which SDLActivity calls
                // before the first layout pass, so DecorView.Width is still 0
                // there. RealDisplayMetrics reflects the current rotation and is
                // available that early, so it is consulted first and the decor
                // view only refines it once it actually has a size.
                int surfaceWidth = 0;
                int surfaceHeight = 0;
                // GetRealMetrics is deprecated from API 30 but still returns the
                // panel for this activity and is what the device report was
                // captured with. WindowMetrics would be the supported call, but
                // this binding exposes it on the concrete WindowManager only and
                // the interface used here (IWindowManager) has no such member,
                // so using it broke the build. The fallbacks below cover the
                // case where it reports nothing.
                try
                {
                    DisplayMetrics real = new DisplayMetrics();
                    WindowManager?.DefaultDisplay?.GetRealMetrics(real);
                    if (real.WidthPixels > 0 && real.HeightPixels > 0)
                    {
                        surfaceWidth = real.WidthPixels;
                        surfaceHeight = real.HeightPixels;
                    }
                }
                catch
                {
                }
                if (surfaceWidth <= 0 || surfaceHeight <= 0)
                {
                    try
                    {
                        if (Window?.DecorView != null && Window.DecorView.Width > 0)
                        {
                            surfaceWidth = Window.DecorView.Width;
                            surfaceHeight = Window.DecorView.Height;
                        }
                    }
                    catch
                    {
                    }
                }
                if (surfaceWidth <= 0 || surfaceHeight <= 0)
                {
                    DisplayMetrics metrics = Resources?.DisplayMetrics;
                    if (metrics != null)
                    {
                        surfaceWidth = metrics.WidthPixels;
                        surfaceHeight = metrics.HeightPixels;
                    }
                }
                // Last resort. If every display query above failed the size is
                // still 0, MonoMain's "SurfaceWidth > 0" guards skip, and the
                // swap chain silently falls back to FNA's 800x480 -- the exact
                // stretched state this path exists to avoid. Fall back to a
                // plain 1080p landscape so a phone is never started at a
                // resolution no phone has.
                if (surfaceWidth <= 0 || surfaceHeight <= 0)
                {
                    surfaceWidth = 1920;
                    surfaceHeight = 1080;
                }
                // Rotation safety: the game is landscape-only, so the long edge is
                // the width. GetRealMetrics already reports post-rotation values,
                // but normalise anyway so a device that reports portrait cannot
                // hand the renderer a portrait surface.
                if (surfaceHeight > surfaceWidth)
                {
                    int swap = surfaceWidth;
                    surfaceWidth = surfaceHeight;
                    surfaceHeight = swap;
                }
                AndroidRuntime.SurfaceWidth = surfaceWidth;
                AndroidRuntime.SurfaceHeight = surfaceHeight;
                Log.Info(Tag, "Surface size: " + surfaceWidth + "x" + surfaceHeight);

                EnsureContent(root);
                Log.Info(Tag, "Starting Duck Game from " + root);

                // Same launch line as the desktop build: no start-in-lobby,
                // no start-in-editor. The game opens on its own title screen
                // and reaches the lobby via START, exactly like a desktop build
                // launched with no arguments.
                //
                // duckgame_mode / duckgame_ip are debug-only overrides used by
                // adb; without extras nothing is added.
                var args = new System.Collections.Generic.List<string>
                {
                    "-nosteam",
                    "-nofullscreen"
                };
                if (!AndroidHost.ModsEnabled || !hasMods)
                {
                    args.Add("-nomods");
                }
                if (_launchMode == "join" && !string.IsNullOrEmpty(_joinAddress))
                {
                    AndroidRuntime.JoinAddress = _joinAddress;
                    args.Add("-startinlobby");
                    Log.Info(Tag, "Debug direct join " + _joinAddress);
                }
                else if (_launchMode == "lobby")
                {
                    args.Add("-startinlobby");
                    Log.Info(Tag, "Debug start in lobby");
                }

                Program.Main(args.ToArray());
            }
            catch (Exception e)
            {
                Log.Error(Tag, "Fatal startup error: " + e);
                throw;
            }
        }

        /// <summary>
        /// Creates the shared save folders when storage access is already
        /// granted, and asks once on a fresh install. Declining is not fatal:
        /// the game falls back to private app storage and the same switch can
        /// be flipped later in OPTIONS -> ANDROID.
        ///
        /// A dialog is used instead of jumping straight into the system
        /// settings page, which would otherwise steal focus from the booting
        /// game.
        /// </summary>
        private void PrepareStorageFolders()
        {
            if (!AndroidHost.SaveToSharedStorage)
            {
                return;
            }
            if (AndroidHost.HasStorageAccess())
            {
                PrepareExternalSaveRoot();
                return;
            }

            global::Android.Content.ISharedPreferences prefs =
                GetSharedPreferences(AndroidHost.Prefs, global::Android.Content.FileCreationMode.Private);
            if (prefs.GetBoolean("storage_prompted", false))
            {
                return;
            }
            prefs.Edit().PutBoolean("storage_prompted", true).Apply();

            try
            {
                new AlertDialog.Builder(this)
                    .SetTitle("存储位置")
                    .SetMessage("允许“所有文件访问”后，地图和 Mods 会放在\n" +
                                "/storage/emulated/0/DuckGameRebuilt/\n\n" +
                                "不允许也能玩，只是改用应用私有目录。\n" +
                                "以后可以在游戏内 OPTIONS -> ANDROID 里再开。")
                    .SetPositiveButton("去授权", (sender, args) => AndroidHost.RequestStorageAccess())
                    .SetNegativeButton("以后", (sender, args) => { })
                    .Show();
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "Could not show the storage prompt: " + e.Message);
            }
        }

        /// <summary>
        /// Content is shipped as one compressed asset and unpacked once into
        /// the app's private directory, because FNA reads it through normal
        /// File/Directory APIs rather than Android's AssetManager.
        /// </summary>
        private string PrepareExternalSaveRoot()
        {
            try
            {
                if (!AndroidHost.SaveToSharedStorage)
                {
                    return null;
                }
                if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                {
                    if (!global::Android.OS.Environment.IsExternalStorageManager)
                    {
                        return null;
                    }
                }
                else if (CheckSelfPermission(
                             global::Android.Manifest.Permission.WriteExternalStorage) !=
                         global::Android.Content.PM.Permission.Granted)
                {
                    return null;
                }

                string root = Path.Combine(
                    global::Android.OS.Environment.ExternalStorageDirectory.AbsolutePath,
                    "DuckGameRebuilt");
                Directory.CreateDirectory(root);
                Directory.CreateDirectory(Path.Combine(root, "Levels"));
                Directory.CreateDirectory(Path.Combine(root, "Mods"));

                string readme = Path.Combine(root, "README.txt");
                if (!File.Exists(readme))
                {
                    File.WriteAllText(readme,
                        "Duck Game Rebuilt\r\n" +
                        "=================\r\n\r\n" +
                        "Levels/ : put .lev map files here\r\n" +
                        "Mods/   : put Duck Game mod folders here\r\n\r\n" +
                        "Both folders are read when the game launches.\r\n");
                }
                return root;
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "External save folder unavailable: " + e.Message);
                return null;
            }
        }

        private void EnsureContent(string root)
        {
            string marker = Path.Combine(root, ".content-version");
            string contentDir = Path.Combine(root, "Content");
            if (File.Exists(marker) && Directory.Exists(contentDir) &&
                File.ReadAllText(marker).Trim() == ContentVersion)
            {
                return;
            }

            Log.Info(Tag, "Unpacking game content (first launch)...");
            using (Stream packed = Assets.Open("content.zip"))
            using (var archive = new ZipArchive(packed, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    // Some zip writers (including .NET on Windows) store
                    // backslashes even though the format requires slashes.
                    string entryName = entry.FullName.Replace('\\', '/');
                    string destination = Path.GetFullPath(Path.Combine(root, entryName));
                    if (!destination.StartsWith(Path.GetFullPath(root), StringComparison.Ordinal))
                    {
                        continue; // defensive: no zip-slip
                    }

                    string directory = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    using (Stream input = entry.Open())
                    using (FileStream output = File.Create(destination))
                    {
                        input.CopyTo(output, 1024 * 128);
                    }
                }
            }

            File.WriteAllText(marker, ContentVersion);
            Log.Info(Tag, "Game content unpacked.");
        }
    }
}

