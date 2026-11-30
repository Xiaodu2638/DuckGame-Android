#if ANDROID
using System;
using AndroidHost = DuckGame.Android.AndroidHost;

namespace DuckGame
{
    /// <summary>
    /// The in-game replacement for the native Android launcher. Everything the
    /// removed LauncherActivity used to own lives here instead, so the app can
    /// boot straight into the desktop-style title screen and still expose the
    /// platform switches: touch controls, OTG auto-hide, storage location,
    /// mods and the APK update check.
    ///
    /// Reached from any pause menu or the title screen via OPTIONS -> ANDROID.
    ///
    /// UIMenuItemToggle writes the value itself and then runs the action, so
    /// the toggles below deliberately pass no action: a second toggle in the
    /// action would undo the first.
    /// </summary>
    public static class AndroidOptionsMenu
    {
        public static UIMenu Create(UIMenu pPrev)
        {
            // 260 sits at the wide end of what the desktop menus use (190-260).
            // The authored 2D canvas is 320 wide, so anything near or above 320
            // is off-canvas: an earlier revision used 340, which is wider than
            // the whole HUD and made the menu fill the screen.
            UIMenu menu = new UIMenu("@LWING@ANDROID@RWING@",
                Layer.HUD.camera.width / 2f, Layer.HUD.camera.height / 2f, 260f,
                conString: "@CANCEL@BACK @SELECT@SELECT");

            menu.Add(new UIText("TOUCH CONTROLS", Colors.DGGreen, UIAlign.Left));

            menu.Add(new UIMenuItemToggle("On-screen Controls",
                field: new BoolBinding(
                    () => AndroidHost.TouchControls,
                    value => AndroidHost.TouchControls = value)));

            menu.Add(new UIMenuItemToggle("Hide With Gamepad / Keyboard",
                field: new BoolBinding(
                    () => AndroidHost.OtgAutoHide,
                    value => AndroidHost.OtgAutoHide = value))
            {
                dgrDescription = "Hides the touch buttons when a keyboard or gamepad is connected"
            });

            menu.Add(new UIMenuItem("EDIT TOUCH LAYOUT",
                new UIMenuActionCallFunction(new UIMenuActionCallFunction.Function(
                    AndroidHost.BeginEditLayout))));

            menu.Add(new UIMenuItem("RESET TOUCH LAYOUT",
                new UIMenuActionCallFunction(new UIMenuActionCallFunction.Function(
                    AndroidHost.ResetTouchLayout))));

            menu.Add(new UIText(" ", Color.White));
            menu.Add(new UIText("DISPLAY", Colors.DGGreen, UIAlign.Left));

            menu.Add(new UIMenuItemToggle("Widescreen World",
                field: new BoolBinding(
                    () => AndroidHost.WidescreenWorld,
                    value => AndroidHost.WidescreenWorld = value))
            {
                dgrDescription = "Level fills the screen; menus stay 16:9 (RESTART)"
            });

            menu.Add(new UIText(" ", Color.White));
            menu.Add(new UIText("STORAGE", Colors.DGGreen, UIAlign.Left));

            menu.Add(new UIMenuItemToggle("Save To /DuckGameRebuilt",
                field: new BoolBinding(
                    () => AndroidHost.SaveToSharedStorage,
                    value => AndroidHost.SaveToSharedStorage = value))
            {
                dgrDescription = "Keep Levels/ and Mods/ in shared storage (RESTART)"
            });

            menu.Add(new UIText(() => "  " + AndroidHost.SaveLocationText,
                Colors.DGBlue, UIAlign.Left));

            menu.Add(new UIMenuItem("GRANT STORAGE ACCESS",
                new UIMenuActionCallFunction(new UIMenuActionCallFunction.Function(
                    AndroidHost.RequestStorageAccess)))
            {
                dgrDescription = "Opens the Android 'all files access' page for this app"
            });

            menu.Add(new UIText(" ", Color.White));
            menu.Add(new UIText("CONTENT", Colors.DGGreen, UIAlign.Left));

            menu.Add(new UIMenuItemToggle("Load Mods",
                field: new BoolBinding(
                    () => AndroidHost.ModsEnabled,
                    value => AndroidHost.ModsEnabled = value))
            {
                dgrDescription = "Loads the Mods/ folder on the next start (REQUIRES RESTART)"
            });

            // No "CHECK FOR UPDATES" entry. CI signs every build with a fresh
            // debug keystore, so an APK downloaded over the air cannot install
            // over the one already on the device (INSTALL_FAILED_UPDATE_
            // INCOMPATIBLE) -- the check could only ever announce an update that
            // then fails to install. Releasing still works by installing the APK
            // by hand; UpdateChecker.cs is kept so the feature can come back once
            // releases share one keystore.

            menu.Add(new UIText(" ", Color.White));
            menu.Add(new UIMenuItem("BACK", new UIMenuActionOpenMenu(menu, pPrev), backButton: true));
            return menu;
        }

        /// <summary>
        /// FieldBinding reads a real field or property through reflection. The
        /// Android switches live in SharedPreferences behind static properties
        /// on the host type, so this adapter lets UIMenuItemToggle drive them
        /// without changing the shared menu code.
        ///
        /// The base constructor runs Construct(), which reads <c>value</c>
        /// before the delegates below are assigned, so the getter has to
        /// tolerate null.
        /// </summary>
        private sealed class BoolBinding : FieldBinding
        {
            private readonly Func<bool> _get;
            private readonly Action<bool> _set;

            public BoolBinding(Func<bool> get, Action<bool> set)
                : base(typeof(bool), "value")
            {
                _get = get;
                _set = set;
            }

            public override object value
            {
                get => _get != null && _get();
                set => _set?.Invoke(Convert.ToBoolean(value));
            }
        }
    }
}
#endif

