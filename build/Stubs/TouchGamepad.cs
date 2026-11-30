using System;

namespace DuckGame
{
    /// <summary>
    /// The state of the on-screen touch controls, expressed as a gamepad rather
    /// than as synthetic keyboard events.
    ///
    /// Duck Game's input is gamepad-first: <see cref="XInputPad"/> reads every
    /// pad through <c>GamePad.GetState</c>, and menus, the lobby's "press Start
    /// to join", the button prompts and the device-defaults screen all work off
    /// the resulting <see cref="PadState"/>. Injecting that state instead of
    /// SDL key presses is therefore what makes the touch controls behave like a
    /// real controller: no trigger remapping, no separate menu-navigation path,
    /// and the game draws Xbox glyphs for what it thinks is an Xbox pad.
    ///
    /// The Android overlay writes here from the UI thread while the game thread
    /// reads it every frame, so every member takes the same lock.
    /// </summary>
    public static class TouchGamepad
    {
        private static readonly object Sync = new object();

        private static bool _active;
        private static bool _connected;
        private static bool _touchControlsAllowed = true;
        private static PadButton _buttons;
        private static Vec2 _leftStick;
        private static Vec2 _rightStick;
        private static float _leftTrigger;
        private static float _rightTrigger;

        /// <summary>
        /// True while the overlay is drawn and should drive the pad. The Android
        /// host clears this when touch controls are disabled, when an external
        /// pad hides the overlay, and while the activity is paused, so a key can
        /// never stay stuck down.
        /// </summary>
        public static bool Active
        {
            get
            {
                lock (Sync)
                {
                    return _active;
                }
            }
            set
            {
                lock (Sync)
                {
                    if (_active == value)
                    {
                        return;
                    }
                    _active = value;
                    if (!value)
                    {
                        // Releasing here as well as in the overlay means a state
                        // that was set and never cleared cannot linger.
                        _buttons = 0;
                        _leftStick = Vec2.Zero;
                        _rightStick = Vec2.Zero;
                        _leftTrigger = 0f;
                        _rightTrigger = 0f;
                    }
                }
            }
        }

        /// <summary>
        /// Whether the game should consider this pad connected. Reported
        /// separately from <see cref="Active"/> because
        /// <see cref="InputProfile.HasAnyConnectedDevice"/> and the lobby's slot
        /// list consult <see cref="InputDevice.isConnected"/>, and a touch-only
        /// device has no hardware for FNA to detect.
        ///
        /// Gated on the touch option still being on: with controls switched off
        /// in OPTIONS -> ANDROID the pad must look absent, otherwise the game
        /// would offer a player slot that nothing can drive.
        /// </summary>
        public static bool Connected
        {
            get
            {
                lock (Sync)
                {
                    // Reads the field directly: this is already inside the lock,
                    // and re-entering through the property would just re-take it.
                    return _connected && _touchControlsAllowed;
                }
            }
            set
            {
                lock (Sync)
                {
                    _connected = value;
                }
            }
        }

        /// <summary>
        /// Mirrors the OPTIONS -> ANDROID master switch so Connected can answer
        /// without the Android host having to poke it on every toggle. Guarded by
        /// the same lock as the rest so a reader never sees it change between the
        /// two halves of a decision.
        /// </summary>
        public static bool TouchControlsAllowed
        {
            get
            {
                lock (Sync)
                {
                    return _touchControlsAllowed;
                }
            }
            set
            {
                lock (Sync)
                {
                    _touchControlsAllowed = value;
                }
            }
        }

        /// <summary>True when the overlay is actually pressing something.</summary>
        public static bool HasInput
        {
            get
            {
                lock (Sync)
                {
                    return _buttons != 0 || _leftStick != Vec2.Zero ||
                           _rightStick != Vec2.Zero ||
                           _leftTrigger > 0f || _rightTrigger > 0f;
                }
            }
        }

        /// <summary>
        /// The current state. Safe to copy: the struct is value-typed, so the
        /// game thread never observes a half-updated button mask.
        /// </summary>
        public static PadState State
        {
            get
            {
                lock (Sync)
                {
                    PadState state = new PadState();
                    state.buttons = _buttons;
                    state.sticks.left = _leftStick;
                    state.sticks.right = _rightStick;
                    state.triggers.left = _leftTrigger;
                    state.triggers.right = _rightTrigger;
                    return state;
                }
            }
        }

        public static void SetButton(PadButton button, bool down)
        {
            lock (Sync)
            {
                if (down)
                {
                    _buttons |= button;
                }
                else
                {
                    _buttons &= ~button;
                }
            }
        }

        public static void SetButtons(PadButton mask)
        {
            lock (Sync)
            {
                _buttons = mask;
            }
        }

        public static void SetSticks(Vec2 left, Vec2 right = default(Vec2))
        {
            lock (Sync)
            {
                _leftStick = left;
                _rightStick = right;
            }
        }

        /// <summary>
        /// Sets one stick and leaves the other untouched, in a single critical
        /// section. Reading the other stick and calling SetSticks() would drop
        /// that thumb's update whenever both sticks moved in the same frame.
        /// </summary>
        public static void SetStick(bool isLeft, Vec2 value)
        {
            lock (Sync)
            {
                if (isLeft)
                {
                    _leftStick = value;
                }
                else
                {
                    _rightStick = value;
                }
            }
        }


        public static void SetTriggers(float left, float right)
        {
            lock (Sync)
            {
                _leftTrigger = left < 0f ? 0f : (left > 1f ? 1f : left);
                _rightTrigger = right < 0f ? 0f : (right > 1f ? 1f : right);
            }
        }

        /// <summary>
        /// Clears every button and axis. Called when the overlay is hidden, when
        /// the activity pauses, and from the option that disables touch controls.
        /// </summary>
        public static void ReleaseAll()
        {
            lock (Sync)
            {
                _buttons = 0;
                _leftStick = Vec2.Zero;
                _rightStick = Vec2.Zero;
                _leftTrigger = 0f;
                _rightTrigger = 0f;
            }
        }
    }
}
