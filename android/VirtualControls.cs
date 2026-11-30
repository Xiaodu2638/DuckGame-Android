using System;
using System.Collections.Generic;
using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.Views;
using DuckGame;

namespace DuckGame.Android
{
    /// <summary>
    /// The on-screen controls, laid out as an Xbox controller and injected as a
    /// real gamepad through <see cref="TouchGamepad"/> rather than as synthetic
    /// keyboard events.
    ///
    /// Why a pad and not keys: Duck Game is gamepad-first. The same
    /// <see cref="PadState"/> drives movement, jumping, shooting, every menu's
    /// up/down/confirm/cancel, the lobby's "press Start to join", the button
    /// glyphs the game draws, and the DEVICE DEFAULTS screen. Emulating the pad
    /// therefore gets all of that for free, where the old keyboard emulation had
    /// to fake each one separately and could not reach the menus at all.
    ///
    /// The left stick also drives menu navigation without any extra wiring:
    /// InputProfile.UpdateStickPress turns stick deflection past 0.6 into
    /// DPad presses, and MenuUp/MenuDown already fall back to Up/Down.
    /// </summary>
    internal sealed class VirtualControlsOverlay : View
    {
        private const string PrefsName = "duckgame_controls";

        // Versioned so a layout saved by the old stick-and-keys arrangement is
        // ignored instead of scattering its controls over this one. v5 is the
        // Xbox pad, and it is the only layout there is.
        private const string KeyPrefix = "control_v5_";

        // Dead zone for the analog stick, matching the threshold the game uses
        // when it converts stick deflection into DPad presses
        // (InputProfile.UpdateStickPress uses 0.6). Keeping them equal means the
        // menu highlight and the stick agree about when a direction is held.
        private const float StickDeadZone = 0.6f;

        // Fraction of the window kept clear at each edge when the world fills the
        // screen. Small enough that controls still feel edge-anchored, large
        // enough to stay out of the system gesture strip.
        private const float EdgeInset = 0.012f;

        private sealed class Control
        {
            public string Id;
            public string Label;
            public bool Stick;
            public bool Round;
            public float BaseWidth;
            public float BaseHeight;
            public float CX;
            public float CY;
            public float Scale = 1f;

            public RectF Bounds
            {
                get
                {
                    float w = BaseWidth * Scale;
                    float h = BaseHeight * Scale;
                    return new RectF(CX - w / 2f, CY - h / 2f, CX + w / 2f, CY + h / 2f);
                }
            }

            public float Radius => Math.Min(BaseWidth, BaseHeight) * Scale / 2f;
        }

        private readonly List<Control> _controls = new List<Control>();
        private readonly Dictionary<int, Control> _buttonPointers = new Dictionary<int, Control>();
        private readonly HashSet<string> _pressed = new HashSet<string>();
        private readonly ISharedPreferences _prefs;
        private readonly float _dp;

        private readonly Paint _stickRing;
        private readonly Paint _stickKnob;
        private readonly Paint _stickBase;
        private readonly Paint _buttonFill;
        private readonly Paint _buttonFillPressed;
        private readonly Paint _buttonStroke;
        private readonly Paint _buttonStrokePressed;
        private readonly Paint _caption;
        private readonly Paint _captionPressed;
        private readonly Paint _glyphStroke;
        private readonly Paint _editLabel;
        // Xbox face-button colours, so the cluster reads the same as the glyphs
        // the game itself draws for those buttons.
        private readonly Paint _faceA;
        private readonly Paint _faceB;
        private readonly Paint _faceX;
        private readonly Paint _faceY;
        private readonly Paint _faceShoulder;
        private readonly Paint _faceDpad;
        private readonly Paint _faceMenu;
        private readonly Paint _selectedPaint;
        private readonly Paint _hintPaint;
        private readonly Paint _toolbarPaint;

        private RectF _editRect;
        private RectF _minusRect;
        private RectF _plusRect;
        private RectF _resetRect;

        private bool _layoutLoaded;
        private bool _editMode;
        private Control _selected;
        private Control _dragging;
        private int _dragPointer = -1;
        private float _dragDX;
        private float _dragDY;

        // Single analogue stick, so one pointer owns it.
        private int _leftStickPointer = -1;
        private float _leftKnobX;
        private float _leftKnobY;

        private bool _controlsEnabled = true;

        /// <summary>
        /// Master switch owned by the in-game OPTIONS -> ANDROID menu. When off
        /// the overlay disappears, stops consuming touches and stops feeding the
        /// pad, so an external controller can claim the whole screen.
        ///
        /// Deliberately not called <c>Enabled</c>: View already has that
        /// property, and hiding it would leave the base view enabled while this
        /// flag said otherwise.
        /// </summary>
        public bool ControlsEnabled
        {
            get => _controlsEnabled;
            set
            {
                if (_controlsEnabled == value)
                {
                    return;
                }
                _controlsEnabled = value;
                if (!value)
                {
                    ReleaseAll();
                    _editMode = false;
                }
                // The pad stops feeding input immediately, and stops advertising
                // itself when the option is off, so the game does not offer a
                // player slot nothing can drive. While an external pad merely
                // hides the overlay this stays enabled.
                TouchGamepad.Active = value;
                TouchGamepad.TouchControlsAllowed = value;
                Visibility = value ? ViewStates.Visible : ViewStates.Gone;
                Invalidate();
            }
        }

        /// <summary>Opens the drag/resize layout editor, as the EDIT chip does.</summary>
        public void BeginEditMode()
        {
            if (!_controlsEnabled || _editMode)
            {
                return;
            }
            ToggleEdit();
        }

        /// <summary>
        /// Drops every pointer, highlight and pad button without changing any
        /// setting. Used when the overlay is hidden (OTG auto-hide) but still
        /// enabled: hiding stops pointer events, so the "up" that would release a
        /// held button never arrives and it would come back looking held.
        /// </summary>
        internal void ReleaseHeldInput()
        {
            ReleaseAll();
        }

        public VirtualControlsOverlay(Context context) : base(context)
        {
            _dp = Resources.DisplayMetrics.Density;
            _prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);

            _stickBase = new Paint(PaintFlags.AntiAlias);
            _stickBase.Color = global::Android.Graphics.Color.Argb(46, 255, 255, 255);

            _stickRing = new Paint(PaintFlags.AntiAlias);
            _stickRing.Color = global::Android.Graphics.Color.Argb(90, 255, 255, 255);
            _stickRing.SetStyle(Paint.Style.Stroke);
            _stickRing.StrokeWidth = 4f;

            _stickKnob = new Paint(PaintFlags.AntiAlias);
            _stickKnob.Color = global::Android.Graphics.Color.Argb(120, 255, 255, 255);

            _buttonFill = new Paint(PaintFlags.AntiAlias);
            _buttonFill.Color = global::Android.Graphics.Color.Argb(84, 0, 0, 0);

            _buttonFillPressed = new Paint(PaintFlags.AntiAlias);
            _buttonFillPressed.Color = global::Android.Graphics.Color.Argb(150, 255, 255, 255);

            _buttonStroke = new Paint(PaintFlags.AntiAlias);
            _buttonStroke.Color = global::Android.Graphics.Color.Argb(125, 255, 255, 255);
            _buttonStroke.SetStyle(Paint.Style.Stroke);
            _buttonStroke.StrokeWidth = 3.5f;

            _buttonStrokePressed = new Paint(PaintFlags.AntiAlias);
            _buttonStrokePressed.Color = global::Android.Graphics.Color.Argb(235, 255, 255, 255);
            _buttonStrokePressed.SetStyle(Paint.Style.Stroke);
            _buttonStrokePressed.StrokeWidth = 4.5f;

            // Button captions get their own paints: they set TextSize per button,
            // and that must not leak into any other text drawn on the overlay.
            _caption = new Paint(PaintFlags.AntiAlias);
            _caption.Color = global::Android.Graphics.Color.Argb(240, 255, 255, 255);
            _caption.TextAlign = Paint.Align.Center;

            _captionPressed = new Paint(PaintFlags.AntiAlias);
            _captionPressed.Color = global::Android.Graphics.Color.Argb(255, 255, 255, 255);
            _captionPressed.TextAlign = Paint.Align.Center;

            // Shared stroke paint for the vector glyphs (EDIT, START, BACK). One
            // instance is enough because each glyph sets its own width per draw.
            _glyphStroke = new Paint(PaintFlags.AntiAlias);
            _glyphStroke.SetStyle(Paint.Style.Stroke);
            _glyphStroke.StrokeCap = Paint.Cap.Round;
            _glyphStroke.StrokeJoin = Paint.Join.Round;

            // Filled, colour-coded buttons for the face cluster, shoulders, D-pad
            // and menu keys. Opaque enough to read over any scene, and drawn
            // lighter when pressed so the feedback survives the fill.
            _faceA = FacePaint(110, 220, 90);
            _faceB = FacePaint(230, 70, 70);
            _faceX = FacePaint(70, 110, 235);
            _faceY = FacePaint(245, 165, 40);
            _faceShoulder = FacePaint(150, 60, 170);
            _faceDpad = FacePaint(165, 165, 165);
            _faceMenu = FacePaint(95, 95, 95);

            _editLabel = new Paint(PaintFlags.AntiAlias);
            _editLabel.Color = global::Android.Graphics.Color.Argb(235, 255, 230, 120);
            _editLabel.TextAlign = Paint.Align.Center;
            _editLabel.TextSize = 22f;

            _selectedPaint = new Paint(PaintFlags.AntiAlias);
            _selectedPaint.Color = global::Android.Graphics.Color.Argb(230, 255, 220, 80);
            _selectedPaint.SetStyle(Paint.Style.Stroke);
            _selectedPaint.StrokeWidth = 4f;

            _hintPaint = new Paint(PaintFlags.AntiAlias);
            _hintPaint.Color = global::Android.Graphics.Color.Argb(210, 255, 255, 255);
            _hintPaint.TextAlign = Paint.Align.Center;
            _hintPaint.TextSize = 24f;

            _toolbarPaint = new Paint(PaintFlags.AntiAlias);
            _toolbarPaint.Color = global::Android.Graphics.Color.Argb(235, 255, 230, 120);
            _toolbarPaint.TextAlign = Paint.Align.Center;
            _toolbarPaint.TextSize = 24f;

            // The pad exists from the moment the overlay does, so the game sees a
            // connected controller at boot instead of after the first touch. The
            // gamepad flags are seeded from the constructor's _controlsEnabled so
            // the short-circuit in the property setter cannot leave them stale
            // when the host assigns the stored option right after construction.
            TouchGamepad.Connected = true;
            TouchGamepad.Active = _controlsEnabled;
            TouchGamepad.TouchControlsAllowed = _controlsEnabled;

            SetWillNotDraw(false);
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            if (!_layoutLoaded)
            {
                BuildDefaultLayout();
                LoadLayout();
                _layoutLoaded = true;
            }
            else if (oldw != w || oldh != h)
            {
                // Safe band and UiScale are derived from Width/Height, so a
                // window resize (split screen, foldable, freeform, display size
                // change) has to rebuild the layout. Clamping alone would leave
                // stale absolute coordinates projected against the old band.
                BuildDefaultLayout();
                LoadLayout();
            }
            ClampAll();
            UpdateToolbarLayout();
        }

        /// <summary>
        /// The rect controls are laid out against.
        ///
        /// The world fills the whole surface when widescreen is on, so the band
        /// is the window with a small inset rather than a hard-coded 16:9 box:
        /// pinning controls to a 16:9 rect while the picture reaches the screen
        /// edges is what left an unreachable strip along the sides. The inset
        /// keeps them off the very edge, where gestures compete with the system.
        ///
        /// When widescreen is off the picture IS the centred 16:9 rect, so the
        /// band falls back to matching it and controls stay on the visible area.
        /// </summary>
        private float SafeLeft
        {
            get
            {
                if (!AndroidHost.WidescreenWorld)
                {
                    float wide = Height * (16f / 9f);
                    return wide >= Width ? 0f : (Width - wide) / 2f;
                }
                return Width * EdgeInset;
            }
        }

        private float SafeTop
        {
            get
            {
                if (!AndroidHost.WidescreenWorld)
                {
                    float tall = Width * (9f / 16f);
                    return tall >= Height ? 0f : (Height - tall) / 2f;
                }
                return Height * EdgeInset;
            }
        }

        private float SafeRight => Width - SafeLeft;

        private float SafeBottom => Height - SafeTop;

        private float SafeWidth => SafeRight - SafeLeft;

        private float SafeHeight => SafeBottom - SafeTop;

        /// <summary>
        /// Scales control sizing from the short edge so a small phone does not
        /// end up with overlapping hit targets while a tablet does not end up
        /// with a tiny strip of buttons. Sizes are expressed in dp, so the raw
        /// pixel short edge is converted to dp before comparing against the
        /// 420dp-ish reference.
        /// </summary>
        private float UiScale
        {
            get
            {
                float shortEdgeDp = Math.Min(Width, Height) / Math.Max(_dp, 0.01f);
                return Math.Max(0.72f, Math.Min(1.45f, shortEdgeDp / 420f));
            }
        }

        /// <summary>
        /// A gamepad mirrored onto glass, laid out like a physical controller:
        /// a D-pad in the upper left, the coloured ABXY cluster in the upper
        /// right, LB/RB outboard of the sticks, and the two analogue sticks
        /// across the bottom.
        ///
        /// The D-pad exists because it is its own set of controls on the real
        /// pad (MenuUp/MenuDown/MenuLeft/MenuRight map to it), and the sticks
        /// sit at the bottom where the thumbs rest.
        ///
        /// ORDER MATTERS BELOW: the sticks are added first so the D-pad and the
        /// face cluster, which reach into the upper half, win any ambiguous touch
        /// against them.
        /// </summary>
        private void BuildDefaultLayout()
        {
            _controls.Clear();

            float u = _dp * UiScale;
            float pad = Math.Max(10f * u, SafeWidth * 0.022f);

            float stick = Math.Min(Math.Min(SafeHeight * 0.34f, 140f * u), SafeWidth * 0.22f);
            float buttonD = Math.Min(Math.Min(SafeHeight * 0.145f, 60f * u), SafeWidth * 0.10f);
            float stickR = stick / 2f;

            // --- left stick, bottom left ------------------------------------
            float stickCY = SafeBottom - pad - stickR;
            AddStick("lstick", "L STICK",
                SafeLeft + pad + stickR,
                stickCY,
                stick);

            // --- D-pad, upper left ------------------------------------------
            // Four square buttons in a cross, below the EDIT chip (which lives in
            // the top-left corner).
            float dpadCX = SafeLeft + pad + buttonD * 1.55f;
            float dpadCY = SafeTop + pad + buttonD * 2.75f;
            float dpadStep = buttonD * 1.12f;
            AddButton("dup", "\u2191", dpadCX, dpadCY - dpadStep, buttonD, buttonD);
            AddButton("ddown", "\u2193", dpadCX, dpadCY + dpadStep, buttonD, buttonD);
            AddButton("dleft", "\u2190", dpadCX - dpadStep, dpadCY, buttonD, buttonD);
            AddButton("dright", "\u2192", dpadCX + dpadStep, dpadCY, buttonD, buttonD);

            // --- ABXY, lower right ------------------------------------------
            // Where the right stick used to be: under the resting thumb, which is
            // what made the old upper-right placement awkward to reach. The
            // diamond is anchored to the bottom-right corner with A (jump, the
            // most-pressed) nearest the thumb. Colours follow Xbox convention so
            // the cluster matches the glyphs the game draws.
            float step = buttonD * 1.12f;
            float diamondCX = SafeRight - pad - buttonD * 0.5f - step;
            float diamondCY = SafeBottom - pad - buttonD * 0.5f - step;
            AddButton("a", "A", diamondCX, diamondCY + step, buttonD, buttonD);
            AddButton("b", "B", diamondCX + step, diamondCY, buttonD, buttonD);
            AddButton("x", "X", diamondCX - step, diamondCY, buttonD, buttonD);
            AddButton("y", "Y", diamondCX, diamondCY - step, buttonD, buttonD);

            // --- LB / RB, above the diamond ---------------------------------
            // The index-finger buttons, stacked above Y and B so they clear the
            // face cluster entirely.
            float shoulderW = buttonD * 1.30f;
            float shoulderH = buttonD * 0.82f;
            float shoulderY = diamondCY - step - buttonD * 0.5f - pad * 0.45f - shoulderH / 2f;
            AddButton("lb", "LB", diamondCX - step * 0.5f, shoulderY, shoulderW, shoulderH);
            AddButton("rb", "RB", diamondCX + step * 0.5f, shoulderY, shoulderW, shoulderH);

            // --- START / BACK, upper right corner ---------------------------
            // Laid out from the right edge with a real gap between them: the
            // previous pair overlapped because their centres were closer together
            // than one button was wide. START opens the pause menu and joins a
            // lobby slot; BACK opens the second menu.
            float menuW = buttonD * 1.05f;
            float menuH = buttonD * 0.72f;
            float menuY = SafeTop + pad + menuH / 2f;
            // A full button-width gap, not a few pixels: these two are a few
            // millimetres apart on glass and START is destructive (it opens the
            // pause menu mid-match), so mis-taps are expensive.
            float menuGap = menuW * 0.42f;
            float backCX = SafeRight - pad - menuW / 2f;
            float startCX = backCX - menuW - menuGap;
            AddButton("start", "START", startCX, menuY, menuW, menuH);
            AddButton("back", "BACK", backCX, menuY, menuW, menuH);
        }

        /// <summary>A filled button colour that stays readable over the scene.</summary>
        private static Paint FacePaint(int r, int g, int b)
        {
            Paint paint = new Paint(PaintFlags.AntiAlias);
            paint.Color = global::Android.Graphics.Color.Argb(215, r, g, b);
            paint.SetStyle(Paint.Style.Fill);
            return paint;
        }

        /// <summary>The filled colour for a control, or null to use the outline style.</summary>
        private Paint FacePaintFor(string id)
        {
            switch (id)
            {
                case "a": return _faceA;
                case "b": return _faceB;
                case "x": return _faceX;
                case "y": return _faceY;
                case "lb":
                case "rb": return _faceShoulder;
                case "dup":
                case "ddown":
                case "dleft":
                case "dright": return _faceDpad;
                case "start":
                case "back": return _faceMenu;
                default: return null;
            }
        }

        private void AddStick(string id, string label, float cx, float cy, float size)
        {
            _controls.Add(new Control
            {
                Id = id,
                Label = label,
                Stick = true,
                Round = true,
                BaseWidth = size,
                BaseHeight = size,
                CX = cx,
                CY = cy
            });
        }

        private void AddButton(string id, string label, float cx, float cy, float width, float height)
        {
            _controls.Add(new Control
            {
                Id = id,
                Label = label,
                Round = false,
                BaseWidth = width,
                BaseHeight = height,
                CX = cx,
                CY = cy
            });
        }

        private string PrefsKeyFor(Control control)
        {
            return KeyPrefix + control.Id;
        }

        private void LoadLayout()
        {
            foreach (Control control in _controls)
            {
                string raw = _prefs.GetString(PrefsKeyFor(control), null);
                if (string.IsNullOrEmpty(raw))
                {
                    continue;
                }
                string[] parts = raw.Split(',');
                if (parts.Length != 3 ||
                    !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float cx) ||
                    !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float cy) ||
                    !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float scale))
                {
                    continue;
                }
                control.CX = cx;
                control.CY = cy;
                control.Scale = Math.Max(0.55f, Math.Min(2.2f, scale));
            }
        }

        public void SaveLayout()
        {
            ISharedPreferencesEditor editor = _prefs.Edit();

            foreach (Control control in _controls)
            {
                editor.PutString(PrefsKeyFor(control),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##},{2:0.###}",
                        control.CX, control.CY, control.Scale));
            }
            editor.Apply();
        }

        internal void ResetLayout()
        {
            _prefs.Edit().Clear().Apply();
            BuildDefaultLayout();
            _selected = null;
            _dragging = null;
            _dragPointer = -1;
            SaveLayout();
            Invalidate();
        }

        private void UpdateToolbarLayout()
        {
            // The EDIT chip is back in the top-left corner. The D-pad moved down
            // to make room for it, which is why the up arrow starts well below
            // this strip.
            float margin = 12f * _dp;
            float top = margin + 12f * _dp;
            float cx = (SafeLeft + SafeRight) / 2f;
            _editRect = new RectF(SafeLeft + margin, top, SafeLeft + margin + 64f * _dp, top + 32f * _dp);
            _minusRect = new RectF(cx - 136f * _dp, top, cx - 96f * _dp, top + 32f * _dp);
            _plusRect = new RectF(cx - 88f * _dp, top, cx - 48f * _dp, top + 32f * _dp);
            _resetRect = new RectF(cx - 40f * _dp, top, cx + 40f * _dp, top + 32f * _dp);
        }

        private void ClampControl(Control control)
        {
            float halfW = control.BaseWidth * control.Scale / 2f;
            float halfH = control.BaseHeight * control.Scale / 2f;

            // Clamp into the 16:9 play band, not the raw window, so a saved
            // drag position cannot park a control inside the letterbox bars.
            // Fall back to the window when the band is narrower than the
            // control itself (tiny landscape windows).
            float minX = SafeLeft + halfW + 4f;
            float maxX = SafeRight - halfW - 4f;
            if (minX > maxX)
            {
                minX = halfW + 4f;
                maxX = Width - halfW - 4f;
            }

            float minY = SafeTop + halfH + 4f;
            float maxY = SafeBottom - halfH - 4f;
            if (minY > maxY)
            {
                minY = halfH + 4f;
                maxY = Height - halfH - 4f;
            }

            control.CX = Math.Max(minX, Math.Min(maxX, control.CX));
            control.CY = Math.Max(minY, Math.Min(maxY, control.CY));
        }

        private void ClampAll()
        {
            foreach (Control control in _controls)
            {
                ClampControl(control);
            }
            _leftKnobX = ControlById("lstick")?.CX ?? 0f;
            _leftKnobY = ControlById("lstick")?.CY ?? 0f;
        }

        private Control ControlById(string id)
        {
            foreach (Control control in _controls)
            {
                if (control.Id == id)
                {
                    return control;
                }
            }
            return null;
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);

            if (_editMode)
            {
                canvas.DrawColor(global::Android.Graphics.Color.Argb(35, 0, 0, 0));
            }

            foreach (Control control in _controls)
            {
                if (control.Stick)
                {
                    DrawStick(canvas, control);
                }
                else
                {
                    DrawButton(canvas, control);
                }

                if (_editMode && _selected == control)
                {
                    RectF outline = control.Bounds;
                    outline.Inset(-9f, -9f);
                    canvas.DrawRoundRect(outline, 12f, 12f, _selectedPaint);
                }
            }

            // EDIT is a glyph, not a word: it is a mode switch, and the word
            // needed a wide chip that ate into the corner the D-pad wants.
            DrawToolbar(canvas, _editRect, _editMode ? "check" : "edit", _toolbarPaint);
            if (_editMode)
            {
                DrawToolbar(canvas, _minusRect, "-", _toolbarPaint);
                DrawToolbar(canvas, _plusRect, "+", _toolbarPaint);
                DrawToolbar(canvas, _resetRect, "RESET", _toolbarPaint);
                canvas.DrawText("TAP TO SELECT  /  DRAG TO MOVE  /  +/- SIZE",
                    Width / 2f, Height - 10f * _dp, _hintPaint);
            }
        }

        private void DrawStick(Canvas canvas, Control control)
        {
            float radius = control.Radius;

            // Concentric base + rim + knob: the same read as a physical
            // analogue stick, and the rim makes the travel limit obvious.
            canvas.DrawCircle(control.CX, control.CY, radius, _stickBase);
            canvas.DrawCircle(control.CX, control.CY, radius, _stickRing);

            // Direction ticks at the four cardinals.
            float tick = radius * 0.16f;
            float inner = radius * 0.70f;
            for (int i = 0; i < 4; i++)
            {
                double a = i * Math.PI / 2.0;
                float dx = (float)Math.Cos(a);
                float dy = (float)Math.Sin(a);
                canvas.DrawLine(
                    control.CX + dx * inner, control.CY + dy * inner,
                    control.CX + dx * (inner + tick), control.CY + dy * (inner + tick),
                    _stickRing);
            }

            // One stick only, so the knob tracks the single pointer that can own it.
            float knobX = control.CX;
            float knobY = control.CY;
            if (!_editMode && _leftStickPointer >= 0)
            {
                knobX = _leftKnobX;
                knobY = _leftKnobY;
            }
            canvas.DrawCircle(knobX, knobY, radius * 0.40f, _stickKnob);

            if (_editMode)
            {
                _editLabel.TextSize = Math.Max(16f, 22f * control.Scale);
                canvas.DrawText(control.Label, control.CX,
                    control.CY + radius + _editLabel.TextSize + 4f * _dp, _editLabel);
            }
        }

        private void DrawButton(Canvas canvas, Control control)
        {
            bool down = _pressed.Contains(control.Id) && !_editMode;
            RectF bounds = control.Bounds;
            Paint face = FacePaintFor(control.Id);

            // Round controls (the face cluster, shoulders) are circles; the D-pad
            // and menu keys are rounded squares, as in the reference layout.
            bool roundShape = control.Round || control.Id == "a" || control.Id == "b" ||
                              control.Id == "x" || control.Id == "y" ||
                              control.Id == "lb" || control.Id == "rb";

            if (face != null)
            {
                // Colour-coded fill. Pressed lightens the same hue rather than
                // replacing it, so the button never loses its identity mid-press.
                Paint fill = down ? _buttonFillPressed : face;
                if (roundShape)
                {
                    canvas.DrawCircle(control.CX, control.CY, control.Radius, fill);
                }
                else
                {
                    float round = Math.Min(bounds.Width(), bounds.Height()) * 0.28f;
                    canvas.DrawRoundRect(bounds, round, round, fill);
                }
                if (down)
                {
                    // A second, brighter pass keeps the press visible on top of an
                    // already-opaque colour.
                    if (roundShape)
                    {
                        canvas.DrawCircle(control.CX, control.CY, control.Radius, _buttonStrokePressed);
                    }
                    else
                    {
                        float round = Math.Min(bounds.Width(), bounds.Height()) * 0.28f;
                        canvas.DrawRoundRect(bounds, round, round, _buttonStrokePressed);
                    }
                }
            }
            else if (control.Round)
            {
                canvas.DrawCircle(control.CX, control.CY, control.Radius,
                    down ? _buttonFillPressed : _buttonFill);
                canvas.DrawCircle(control.CX, control.CY, control.Radius,
                    down ? _buttonStrokePressed : _buttonStroke);
            }
            else
            {
                float round = Math.Min(bounds.Width(), bounds.Height()) * 0.28f;
                canvas.DrawRoundRect(bounds, round, round,
                    down ? _buttonFillPressed : _buttonFill);
                canvas.DrawRoundRect(bounds, round, round,
                    down ? _buttonStrokePressed : _buttonStroke);
            }

            DrawButtonFace(canvas, control, down);

            if (_editMode)
            {
                _editLabel.TextSize = Math.Max(16f, 22f * control.Scale);
                canvas.DrawText(control.Label, control.CX,
                    bounds.Bottom + _editLabel.TextSize + 4f * _dp, _editLabel);
            }
        }

        /// <summary>
        /// Face buttons carry their Xbox letter so the label matches the glyph
        /// the game itself draws for that button; shoulders and Start/Back carry
        /// their short name. Text rather than artwork keeps it legible at any
        /// density and needs no assets.
        /// </summary>
        private void DrawButtonFace(Canvas canvas, Control control, bool pressed)
        {
            // START and BACK are icons rather than letters: a play triangle and a
            // return arrow, which is what the game's own prompts show for them.
            if (control.Id == "start" || control.Id == "back")
            {
                RectF iconBounds = control.Bounds;
                DrawGlyph(canvas, control.Id, control.CX, control.CY,
                    Math.Min(iconBounds.Width(), iconBounds.Height()) * 0.66f, pressed);
                return;
            }

            string caption = ButtonCaption(control.Id);
            if (string.IsNullOrEmpty(caption))
            {
                return;
            }

            // Dedicated paints: reusing the icon paints would leak this text
            // size and alignment into the vector glyphs drawn from them.
            Paint text = pressed ? _captionPressed : _caption;
            RectF bounds = control.Bounds;

            // Fit to both axes. START/BACK are wide and short, the face letters
            // are nearly square, so one fixed multiplier overflows one or the
            // other depending on the control.
            float byHeight = bounds.Height() * 0.60f;
            float byWidth = bounds.Width() * 0.82f / Math.Max(1f, caption.Length) * 1.55f;
            text.TextSize = Math.Max(11f, Math.Min(byHeight, byWidth));

            float baseline = control.CY - (text.Descent() + text.Ascent()) / 2f;
            canvas.DrawText(caption, control.CX, baseline, text);
        }

        private static string ButtonCaption(string id)
        {
            switch (id)
            {
                case "a": return "A";
                case "b": return "B";
                case "x": return "X";
                case "y": return "Y";
                case "lb": return "LB";
                case "rb": return "RB";
                // Arrows rather than words: they read at any size and language.
                case "dup": return "\u2191";
                case "ddown": return "\u2193";
                case "dleft": return "\u2190";
                case "dright": return "\u2192";
                // start and back are vector glyphs; see DrawButtonFace.
                default: return string.Empty;
            }
        }

        private void DrawToolbar(Canvas canvas, RectF rect, string text, Paint paint)
        {
            canvas.DrawRoundRect(rect, 16f, 16f, _buttonFill);
            canvas.DrawRoundRect(rect, 16f, 16f, _buttonStroke);

            // Glyph names are drawn as vector art; anything else is a label.
            if (text == "edit" || text == "check")
            {
                DrawGlyph(canvas, text, rect.CenterX(), rect.CenterY(),
                    Math.Min(rect.Width(), rect.Height()) * 0.62f, false);
                return;
            }

            float baseline = rect.CenterY() - (paint.Descent() + paint.Ascent()) / 2f;
            canvas.DrawText(text, rect.CenterX(), baseline, paint);
        }

        /// <summary>
        /// Vector glyphs for the controls whose meaning is not a letter.
        ///
        /// EDIT is a slider pair because that is what it does (drag and resize
        /// the layout); START is a play triangle, matching the pad's Start
        /// glyph; BACK is a left-pointing return arrow, matching the in-game
        /// BACK prompt. Drawn rather than shipped as PNGs so they stay sharp at
        /// every density and follow the button's pressed state for free.
        /// Authored in a -0.5..0.5 unit box, scaled by <paramref name="size"/>.
        /// </summary>
        private void DrawGlyph(Canvas canvas, string kind, float cx, float cy, float size, bool pressed)
        {
            float s = size / 2f;
            // Dedicated paint: the glyphs are strokes with round caps, and mutating
            // the caption paint would turn the button letters into outlines.
            Paint stroke = _glyphStroke;
            stroke.Color = pressed
                ? global::Android.Graphics.Color.Argb(255, 255, 255, 255)
                : global::Android.Graphics.Color.Argb(240, 255, 255, 255);
            stroke.SetStyle(Paint.Style.Stroke);
            stroke.StrokeCap = Paint.Cap.Round;
            stroke.StrokeJoin = Paint.Join.Round;
            stroke.StrokeWidth = Math.Max(2f, size * 0.13f);

            switch (kind)
            {
                case "edit":
                {
                    // Two sliders: a rail each, with the knob offset differently
                    // so it reads as "adjust" rather than "equals".
                    float track = s * 0.78f;
                    float dx = s * 0.34f;
                    canvas.DrawLine(cx - track, cy - dx, cx + track, cy - dx, stroke);
                    canvas.DrawLine(cx - track, cy + dx, cx + track, cy + dx, stroke);
                    canvas.DrawCircle(cx - dx * 0.9f, cy - dx, s * 0.17f, stroke);
                    canvas.DrawCircle(cx + dx * 0.9f, cy + dx, s * 0.17f, stroke);
                    break;
                }

                case "check":
                {
                    // The EDIT chip shows a checkmark while editing, so "done"
                    // reads as an action rather than another label.
                    using (var p = new Path())
                    {
                        p.MoveTo(cx - s * 0.55f, cy + s * 0.02f);
                        p.LineTo(cx - s * 0.12f, cy + s * 0.45f);
                        p.LineTo(cx + s * 0.58f, cy - s * 0.42f);
                        canvas.DrawPath(p, stroke);
                    }
                    break;
                }

                case "start":
                {
                    // Play triangle, the same mark the pad and most players read
                    // as "go".
                    using (var p = new Path())
                    {
                        p.MoveTo(cx - s * 0.30f, cy - s * 0.52f);
                        p.LineTo(cx + s * 0.52f, cy);
                        p.LineTo(cx - s * 0.30f, cy + s * 0.52f);
                        p.Close();
                        canvas.DrawPath(p, stroke);
                    }
                    break;
                }

                case "back":
                {
                    // Left arrow with a shaft: "return", not "previous page".
                    canvas.DrawLine(cx - s * 0.55f, cy, cx + s * 0.55f, cy, stroke);
                    using (var p = new Path())
                    {
                        p.MoveTo(cx - s * 0.12f, cy - s * 0.40f);
                        p.LineTo(cx - s * 0.55f, cy);
                        p.LineTo(cx - s * 0.12f, cy + s * 0.40f);
                        canvas.DrawPath(p, stroke);
                    }
                    break;
                }
            }
        }

        public override bool OnTouchEvent(MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    return HandleDown(e.GetPointerId(0), e.GetX(), e.GetY());
                case MotionEventActions.PointerDown:
                {
                    int index = e.ActionIndex;
                    return HandleDown(e.GetPointerId(index), e.GetX(index), e.GetY(index));
                }
                case MotionEventActions.Move:
                    for (int i = 0; i < e.PointerCount; i++)
                    {
                        HandleMove(e.GetPointerId(i), e.GetX(i), e.GetY(i));
                    }
                    return true;
                case MotionEventActions.Up:
                case MotionEventActions.PointerUp:
                {
                    int index = e.ActionIndex;
                    HandleUp(e.GetPointerId(index));
                    return true;
                }
                case MotionEventActions.Cancel:
                    ReleaseAll();
                    return true;
            }
            return false;
        }

        private bool HandleDown(int pointerId, float x, float y)
        {
            if (_editRect.Contains(x, y))
            {
                ToggleEdit();
                return true;
            }

            if (_editMode)
            {
                return HandleEditDown(pointerId, x, y);
            }

            Control leftStick = ControlById("lstick");
            if (leftStick != null && _leftStickPointer < 0 && Hits(leftStick, x, y))
            {
                _leftStickPointer = pointerId;
                UpdateStick(leftStick, x, y);
                return true;
            }

            foreach (Control control in _controls)
            {
                if (!control.Stick && Hits(control, x, y))
                {
                    // A second finger landing on a button that is already held
                    // must not take it over: releasing either finger would then
                    // clear the button while the other is still down.
                    if (_pressed.Contains(control.Id))
                    {
                        return true;
                    }
                    _buttonPointers[pointerId] = control;
                    _pressed.Add(control.Id);
                    TouchGamepad.SetButton(ButtonFor(control.Id), true);
                    Invalidate();
                    return true;
                }
            }
            return false;
        }

        private bool HandleEditDown(int pointerId, float x, float y)
        {
            if (_minusRect.Contains(x, y))
            {
                ResizeSelected(-0.1f);
                return true;
            }
            if (_plusRect.Contains(x, y))
            {
                ResizeSelected(0.1f);
                return true;
            }
            if (_resetRect.Contains(x, y))
            {
                ResetLayout();
                return true;
            }

            foreach (Control control in _controls)
            {
                if (Hits(control, x, y))
                {
                    _selected = control;
                    _dragging = control;
                    _dragPointer = pointerId;
                    _dragDX = x - control.CX;
                    _dragDY = y - control.CY;
                    Invalidate();
                    return true;
                }
            }
            _selected = null;
            Invalidate();
            return true;
        }

        private void HandleMove(int pointerId, float x, float y)
        {
            if (_editMode)
            {
                if (pointerId == _dragPointer && _dragging != null)
                {
                    _dragging.CX = x - _dragDX;
                    _dragging.CY = y - _dragDY;
                    ClampControl(_dragging);
                    Invalidate();
                }
                return;
            }

            if (pointerId == _leftStickPointer)
            {
                UpdateStick(ControlById("lstick"), x, y);
            }
        }

        private void HandleUp(int pointerId)
        {
            if (_editMode)
            {
                if (pointerId == _dragPointer)
                {
                    _dragging = null;
                    _dragPointer = -1;
                }
                return;
            }

            if (pointerId == _leftStickPointer)
            {
                _leftStickPointer = -1;
                TouchGamepad.SetStick(true, Vec2.Zero);
                Invalidate();
            }
            if (_buttonPointers.TryGetValue(pointerId, out Control control))
            {
                _pressed.Remove(control.Id);
                TouchGamepad.SetButton(ButtonFor(control.Id), false);
                _buttonPointers.Remove(pointerId);
                Invalidate();
            }
        }

        private void ReleaseAll()
        {
            _leftStickPointer = -1;
            _dragging = null;
            _dragPointer = -1;
            _buttonPointers.Clear();
            _pressed.Clear();
            // One call clears every button and axis, so a half-released state
            // cannot survive a pause or a hidden overlay.
            TouchGamepad.ReleaseAll();
            Invalidate();
        }

        private void ToggleEdit()
        {
            _editMode = !_editMode;
            _selected = null;
            _dragging = null;
            _dragPointer = -1;
            if (_editMode)
            {
                // Editing moves controls around; letting the pad keep sending
                // movement would fight the drag, and a button held when EDIT is
                // tapped would otherwise stay held.
                ReleaseAll();
            }
            else
            {
                SaveLayout();
            }
            Invalidate();
        }

        private void ResizeSelected(float delta)
        {
            if (_selected == null)
            {
                return;
            }
            _selected.Scale = Math.Max(0.55f, Math.Min(2.2f, _selected.Scale + delta));
            ClampControl(_selected);
            Invalidate();
        }

        private void UpdateStick(Control control, float x, float y)
        {
            if (control == null)
            {
                return;
            }
            float radius = control.Radius;
            float dx = x - control.CX;
            float dy = y - control.CY;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length > radius && length > 0f)
            {
                dx = dx / length * radius;
                dy = dy / length * radius;
            }

            _leftKnobX = control.CX + dx;
            _leftKnobY = control.CY + dy;
            Invalidate();

            // Normalised to -1..1. The negation is required: touch coordinates
            // grow downwards while the pad convention is up = +Y. Evidence:
            // XInputPad copies FNA's ThumbSticks straight through without
            // flipping, and InputProfile.UpdateStickPress reads +Y as DPadUp, so
            // the game's sticks are up-positive. DInputPad negates the same raw
            // axis for the same reason.
            Vec2 vector = new Vec2(dx / radius, -(dy / radius));
            if (vector.length < StickDeadZone)
            {
                vector = Vec2.Zero;
            }

            TouchGamepad.SetStick(true, vector);
        }

        private bool Hits(Control control, float x, float y)
        {
            float slop = control.Stick ? 0f : Math.Max(6f, control.Radius * 0.10f);
            RectF bounds = control.Bounds;
            if (control.Round)
            {
                return Distance(x, y, control.CX, control.CY) <= control.Radius + slop;
            }
            return x >= bounds.Left - slop && x <= bounds.Right + slop &&
                   y >= bounds.Top - slop && y <= bounds.Bottom + slop;
        }

        /// <summary>
        /// One Xbox button per on-screen control. These are the same values the
        /// game maps for an Xbox pad in Input.cs, so the touch overlay and a real
        /// controller are indistinguishable downstream.
        /// </summary>
        private static PadButton ButtonFor(string id)
        {
            switch (id)
            {
                case "a": return PadButton.A;
                case "b": return PadButton.B;
                case "x": return PadButton.X;
                case "y": return PadButton.Y;
                case "lb": return PadButton.LeftShoulder;
                case "rb": return PadButton.RightShoulder;
                case "start": return PadButton.Start;
                case "back": return PadButton.Back;
                case "dup": return PadButton.DPadUp;
                case "ddown": return PadButton.DPadDown;
                case "dleft": return PadButton.DPadLeft;
                case "dright": return PadButton.DPadRight;
                default: return 0;
            }
        }

        private static float Distance(float x1, float y1, float x2, float y2)
        {
            float dx = x1 - x2;
            float dy = y1 - y2;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
