using System;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;

namespace DuckGame.Android
{
    /// <summary>
    /// The only bridge between the game (shared DuckGame code) and the Android
    /// host. The native launcher used to own these switches; now that the app
    /// boots straight into Duck Game's own title screen, the switches live in
    /// the in-game OPTIONS -> ANDROID menu and reach the activity through here.
    ///
    /// Everything is backed by SharedPreferences so a value survives the
    /// activity being recreated and can be read before the game thread starts.
    ///
    /// All members are safe to call from the game thread: anything that touches
    /// a View or starts an Activity is marshalled to the UI thread.
    /// </summary>
    public static class AndroidHost
    {
        public const string Prefs = "duckgame_launcher";
        private const string Tag = "DuckGameAndroid";

        private const string KeyTouchControls = "touch_enabled";
        private const string KeyOtgAutoHide = "otg_auto_hide";
        private const string KeyModsEnabled = "mods_enabled";
        private const string KeySaveToShared = "save_shared";
        private const string KeyWidescreen = "wide_world";
        private const string KeyLastJoinIp = "last_join_ip";

        /// <summary>Set by MainActivity once it exists; null before that.</summary>
        internal static Activity Current;

        /// <summary>Set by MainActivity; lets the options menu drive the overlay.</summary>
        internal static VirtualControlsOverlay Overlay;

        private static ISharedPreferences Prefs_ =>
            Current?.GetSharedPreferences(Prefs, FileCreationMode.Private);

        private static void OnUi(Action action)
        {
            Activity activity = Current;
            if (activity == null)
            {
                return;
            }
            activity.RunOnUiThread(() => action());
        }

        private static bool GetBool(string key, bool fallback)
        {
            try
            {
                return Prefs_?.GetBoolean(key, fallback) ?? fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private static void SetBool(string key, bool value)
        {
            try
            {
                Prefs_?.Edit().PutBoolean(key, value).Apply();
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "Could not store " + key + ": " + e.Message);
            }
        }

        // ---------------------------------------------------------------- toggles

        /// <summary>Draw the on-screen touch controls at all.</summary>
        public static bool TouchControls
        {
            get => GetBool(KeyTouchControls, true);
            set
            {
                SetBool(KeyTouchControls, value);
                OnUi(ApplyTouchVisibility);
            }
        }

        /// <summary>Hide the touch controls while a keyboard/gamepad is plugged in.</summary>
        public static bool OtgAutoHide
        {
            get => GetBool(KeyOtgAutoHide, true);
            set
            {
                SetBool(KeyOtgAutoHide, value);
                OnUi(() => (Current as MainActivity)?.RefreshOtgState());
            }
        }

        /// <summary>Load Mods/ on the next start. Takes effect after a restart.</summary>
        public static bool ModsEnabled
        {
            get => GetBool(KeyModsEnabled, true);
            set => SetBool(KeyModsEnabled, value);
        }

        /// <summary>Prefer /storage/emulated/0/DuckGameRebuilt over private storage.</summary>
        public static bool SaveToSharedStorage
        {
            get => GetBool(KeySaveToShared, true);
            set
            {
                SetBool(KeySaveToShared, value);
                if (value && !HasStorageAccess())
                {
                    RequestStorageAccess();
                }
            }
        }

        /// <summary>
        /// Let the 3D world fill the whole screen on non-16:9 displays. Menu and
        /// HUD keep their authored 16:9 proportions either way. Takes effect
        /// after a restart: the renderer reads it once during initialisation.
        /// </summary>
        public static bool WidescreenWorld
        {
            get => GetBool(KeyWidescreen, true);
            set
            {
                SetBool(KeyWidescreen, value);
                DuckGame.AndroidRuntime.WidescreenWorld = value;
            }
        }

        // --------------------------------------------------------------- storage

        public static string ExternalRoot =>
            System.IO.Path.Combine(
                global::Android.OS.Environment.ExternalStorageDirectory.AbsolutePath,
                "DuckGameRebuilt");

        public static bool HasStorageAccess()
        {
            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                {
                    return global::Android.OS.Environment.IsExternalStorageManager;
                }
                Activity activity = Current;
                return activity != null && activity.CheckSelfPermission(
                           global::Android.Manifest.Permission.WriteExternalStorage) ==
                       global::Android.Content.PM.Permission.Granted;
            }
            catch
            {
                return false;
            }
        }

        public static void RequestStorageAccess()
        {
            OnUi(() =>
            {
                Activity activity = Current;
                if (activity == null)
                {
                    return;
                }
                try
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                    {
                        activity.StartActivity(new Intent(
                            global::Android.Provider.Settings.ActionManageAppAllFilesAccessPermission,
                            global::Android.Net.Uri.Parse("package:" + activity.PackageName)));
                    }
                    else
                    {
                        activity.RequestPermissions(
                            new[] { global::Android.Manifest.Permission.WriteExternalStorage }, 1001);
                    }
                }
                catch (Exception e)
                {
                    Log.Warn(Tag, "Could not open storage settings: " + e.Message);
                    Toast.MakeText(activity, "鎵撳紑瀛樺偍鏉冮檺璁剧疆澶辫触: " + e.Message,
                        ToastLength.Long)?.Show();
                }
            });
        }

        /// <summary>Human readable save location, shown in the options menu.</summary>
        /// <summary>
        /// A short, menu-sized line describing where saves go.
        ///
        /// This used to be the full ExternalRoot path, which is
        /// /storage/emulated/0/DuckGameRebuilt on a phone: far wider than any menu
        /// box, so it printed straight through the border. The full path is still
        /// logged to logcat (see MainActivity) for anyone who needs it.
        /// </summary>
        public static string SaveLocationText
        {
            get
            {
                if (!SaveToSharedStorage)
                {
                    return "APP PRIVATE FOLDER";
                }
                // "NO ACCESS" is the long one: the authored 2D canvas is 320
                // wide and the menu box 260, so at the 8px-per-character menu
                // font anything past ~28 characters runs into the border.
                return HasStorageAccess() ? "IN /DuckGameRebuilt" : "NO ACCESS - APP FOLDER";
            }
        }

        // --------------------------------------------------------------- actions

        // CheckForUpdates() is gone with the menu entry that called it. CI signs
        // each build with a fresh debug keystore, so an APK fetched over the air
        // fails to install over the existing app with INSTALL_FAILED_UPDATE_
        // INCOMPATIBLE -- the button could only offer an update that cannot
        // install. UpdateChecker.cs stays on disk (now unreferenced) so the
        // feature can be reattached once releases share one keystore.

        public static void BeginEditLayout()
        {
            OnUi(() => Overlay?.BeginEditMode());
        }

        public static void ResetTouchLayout()
        {
            OnUi(() => Overlay?.ResetLayout());
        }

        /// <summary>
        /// Direct IP join, reachable from PLAY ONLINE -> JOIN BY IP.
        ///
        /// Uses a native dialog rather than an in-game text menu because the
        /// game's own IME menu is Windows-only (input goes through imm32/user32
        /// P/Invokes), so on Android a native EditText is the only reliable way
        /// to get a working soft keyboard.
        ///
        /// The dialog lives on the UI thread; the actual level switch is handed
        /// to Tasker so the JoinServer level is still created on the game thread.
        /// </summary>
        public static void PromptJoinByIp()
        {
            OnUi(() =>
            {
                Activity activity = Current;
                if (activity == null)
                {
                    return;
                }

                EditText input = new EditText(activity)
                {
                    Hint = "192.168.1.100:1337",
                    InputType = global::Android.Text.InputTypes.ClassText |
                                global::Android.Text.InputTypes.TextFlagNoSuggestions
                };
                input.SetSingleLine(true);
                try
                {
                    string last = Prefs_?.GetString(KeyLastJoinIp, string.Empty) ?? string.Empty;
                    if (!string.IsNullOrEmpty(last))
                    {
                        input.SetText(last, TextView.BufferType.Editable);
                        input.SetSelection(input.Text?.Length ?? 0);
                    }
                }
                catch
                {
                }

                // Padding so the field does not sit flush against the frame.
                int pad = (int)(16 * activity.Resources.DisplayMetrics.Density);
                FrameLayout fieldFrame = new FrameLayout(activity);
                fieldFrame.SetPadding(pad, pad / 2, pad, 0);
                fieldFrame.AddView(input);

                AlertDialog dialog = new AlertDialog.Builder(activity)
                    .SetTitle("JOIN BY IP")
                    .SetView(fieldFrame)
                    .SetPositiveButton("JOIN", (sender, args) => { })
                    .SetNegativeButton("CANCEL", (sender, args) => { })
                    .Create();

                dialog.SetOnShowListener(new ShowListener(() =>
                {
                    // Auto-focus and raise the keyboard explicitly: the dialog
                    // does not focus the EditText on its own, and some IMEs
                    // ignore a bare focus request.
                    input.RequestFocus();
                    try
                    {
                        var imm = (global::Android.Views.InputMethods.InputMethodManager)
                            activity.GetSystemService(Context.InputMethodService);
                        // 0 == InputMethodManager.SHOW_IMPLICIT. Passed as the
                        // raw constant so the call does not depend on the
                        // binding's enum name.
                        imm?.ShowSoftInput(input, 0);
                    }
                    catch (Exception e)
                    {
                        Log.Warn(Tag, "Could not show the keyboard: " + e.Message);
                    }

                    // Replace the button's listener instead of adding to it:
                    // AlertDialog dismisses itself on a positive click by
                    // default, which would close the dialog even when the
                    // address is rejected. -1 is DialogInterface.BUTTON_POSITIVE.
                    dialog.GetButton(-1)
                        .SetOnClickListener(new ClickListener(() =>
                        {
                            string address = NormalizeJoinAddress(input.Text);
                            if (string.IsNullOrEmpty(address))
                            {
                                Toast.MakeText(activity, "Enter an address like 192.168.1.100:1337",
                                    ToastLength.Short)?.Show();
                                return;
                            }
                            if (!IsValidEndPoint(address))
                            {
                                Toast.MakeText(activity, "Not a valid IP:PORT address",
                                    ToastLength.Short)?.Show();
                                return;
                            }

                            HideKeyboard(activity, input);
                            try
                            {
                                Prefs_?.Edit().PutString(KeyLastJoinIp, address).Apply();
                            }
                            catch
                            {
                            }
                            dialog.Dismiss();
                            JoinByAddress(address);
                        }));
                }));
                dialog.Show();
            });
        }

        /// <summary>
        /// IMEs in Chinese mode commonly produce full-width punctuation, and
        /// users paste addresses with stray spaces. Mirrors the normalisation
        /// the removed launcher used.
        /// </summary>
        private static string NormalizeJoinAddress(string raw)
        {
            string address = (raw ?? string.Empty).Trim()
                .Replace('\u3002', '.')
                .Replace('\uFF1A', ':')
                .Replace('\uFF0C', ',')
                .Replace(" ", string.Empty);
            if (string.IsNullOrEmpty(address))
            {
                return string.Empty;
            }
            if (!address.Contains(":"))
            {
                address += ":1337";
            }
            return address;
        }

        /// <summary>
        /// Validates with the same parser the LAN layer uses, so an address that
        /// passes here cannot fail later in NCBasic.
        /// </summary>
        private static bool IsValidEndPoint(string address)
        {
            try
            {
                DuckGame.NCBasic.CreateIPEndPoint(address);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void HideKeyboard(Activity activity, View view)
        {
            try
            {
                var imm = (global::Android.Views.InputMethods.InputMethodManager)
                    activity.GetSystemService(Context.InputMethodService);
                imm?.HideSoftInputFromWindow(view.WindowToken, 0);
            }
            catch
            {
            }
        }
        /// <summary>
        /// Switches to the JoinServer level for the given address. Called from a
        /// dialog callback, i.e. off the game thread, so this goes through Tasker.
        ///
        /// AndroidRuntime.JoinAddress is deliberately not touched here: it is a
        /// boot-time hint consumed by Main.OnStart, and setting it at runtime
        /// would make the NEXT cold start auto-join this host.
        /// </summary>
        private static void JoinByAddress(string address)
        {
            try
            {
                DuckGame.Tasker.Task(() =>
                {
                    DuckGame.MonoMain.pauseMenu = null;
                    DuckGame.Level.current = new DuckGame.JoinServer(address);
                });
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "Could not start joining " + address + ": " + e.Message);
            }
        }

        /// <summary>Bridges IDialogInterfaceOnShowListener without a lambda scope clash.</summary>
        private sealed class ShowListener : Java.Lang.Object,
            global::Android.Content.IDialogInterfaceOnShowListener
        {
            private readonly Action _onShow;

            public ShowListener(Action onShow)
            {
                _onShow = onShow;
            }

            public void OnShow(global::Android.Content.IDialogInterface dialog)
            {
                _onShow();
            }
        }

        /// <summary>
        /// Plain click target. SetOnClickListener replaces AlertDialog's built-in
        /// handler, so the dialog only closes when the address is accepted.
        /// </summary>
        private sealed class ClickListener : Java.Lang.Object, View.IOnClickListener
        {
            private readonly Action _onClick;

            public ClickListener(Action onClick)
            {
                _onClick = onClick;
            }

            public void OnClick(View view)
            {
                _onClick();
            }
        }

        /// <summary>
        /// Applies the touch-control master switch to the live overlay. Runs on
        /// the UI thread; MainActivity.RefreshOtgState is the single place that
        /// decides the final visibility.
        /// </summary>
        private static void ApplyTouchVisibility()
        {
            VirtualControlsOverlay overlay = Overlay;
            if (overlay == null)
            {
                return;
            }
            overlay.ControlsEnabled = TouchControls;
            (Current as MainActivity)?.RefreshOtgState();
        }

        // ----------------------------------------------------------------- init

        internal static void Attach(Activity activity)
        {
            Current = activity;
        }

        internal static void Detach(Activity activity)
        {
            if (ReferenceEquals(Current, activity))
            {
                Current = null;
            }
            Overlay = null;
        }
    }
}

