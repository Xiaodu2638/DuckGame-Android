using System;
using System.Collections.Generic;
using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Sdl = SDL3.SDL;

namespace DuckGame.Android
{
    internal static class VirtualInput
    {
        private static readonly HashSet<Sdl.SDL_Scancode> Held = new HashSet<Sdl.SDL_Scancode>();
        private static readonly Handler Handler = new Handler(Looper.MainLooper);

        public static void SetKey(Sdl.SDL_Scancode scancode, bool down)
        {
            lock (Held)
            {
                if (down == Held.Contains(scancode))
                {
                    return;
                }
                if (down)
                {
                    Held.Add(scancode);
                }
                else
                {
                    Held.Remove(scancode);
                }
            }

            var evt = new Sdl.SDL_Event();
            evt.key.type = down
                ? Sdl.SDL_EventType.SDL_EVENT_KEY_DOWN
                : Sdl.SDL_EventType.SDL_EVENT_KEY_UP;
            evt.key.scancode = scancode;
            evt.key.key = 0;
            evt.key.mod = Sdl.SDL_Keymod.SDL_KMOD_NONE;
            evt.key.down = down;
            evt.key.repeat = false;
            evt.key.windowID = 0;
            evt.key.which = 0;
            Sdl.SDL_PushEvent(ref evt);
        }

        public static void ReleaseDelayed(Sdl.SDL_Scancode scancode)
        {
            Handler.PostDelayed(() => SetKey(scancode, false), 90);
        }

        public static void ReleaseAll()
        {
            List<Sdl.SDL_Scancode> copy;
            lock (Held)
            {
                copy = new List<Sdl.SDL_Scancode>(Held);
                Held.Clear();
            }
            foreach (Sdl.SDL_Scancode scancode in copy)
            {
                var evt = new Sdl.SDL_Event();
                evt.key.type = Sdl.SDL_EventType.SDL_EVENT_KEY_UP;
                evt.key.scancode = scancode;
                evt.key.down = false;
                Sdl.SDL_PushEvent(ref evt);
            }
        }

        public static void SetStick(float x, float y)
        {
            float magnitude = (float)Math.Sqrt(x * x + y * y);
            bool left = false;
            bool right = false;
            bool up = false;
            bool down = false;

            // Radial dead zone. The old per-axis 0.30 threshold made a
            // shallow diagonal drop one axis (for example, only D instead of
            // W+D). Quantize to eight directions so both axes are always
            // emitted for diagonal octants.
            if (magnitude >= 0.15f)
            {
                double angle = Math.Atan2(y, x);
                int octant = (int)Math.Round(angle / (Math.PI / 4.0));
                if (octant > 4)
                {
                    octant -= 8;
                }
                else if (octant < -4)
                {
                    octant += 8;
                }

                switch (octant)
                {
                    case 0: right = true; break;
                    case 1: right = true; down = true; break;
                    case 2: down = true; break;
                    case 3: left = true; down = true; break;
                    case 4:
                    case -4: left = true; break;
                    case -3: left = true; up = true; break;
                    case -2: up = true; break;
                    case -1: right = true; up = true; break;
                }
            }

            SetKey(Sdl.SDL_Scancode.SDL_SCANCODE_A, left);
            SetKey(Sdl.SDL_Scancode.SDL_SCANCODE_D, right);
            SetKey(Sdl.SDL_Scancode.SDL_SCANCODE_W, up);
            SetKey(Sdl.SDL_Scancode.SDL_SCANCODE_S, down);
        }
    }

    /// <summary>
    /// Transparent touch overlay laid out the way mobile action games do it:
    /// a thumb stick in the bottom-left, a circular icon cluster in the
    /// bottom-right with a size hierarchy (the most-used action is the largest
    /// and sits closest to the thumb), and pressed-state feedback.
    ///
    /// Every key is drawn as a vector glyph rather than a text label, so the
    /// overlay stays readable at small sizes and in any locale. EDIT mode still
    /// shows the action name under each control.
    /// </summary>
    internal sealed class VirtualControlsOverlay : View
    {
        private const string PrefsName = "duckgame_controls";

        // Versioned so positions saved by the flat text-button layout are
        // ignored rather than applied to this circular one. v4 added the
        // ONLINE key, so older v3 layouts no longer describe the layout.
        private const string KeyPrefix = "control_v4_";

        private sealed class Control
        {
            public string Id;
            public string Label;
            public bool Stick;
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
        private readonly Paint _iconStroke;
        private readonly Paint _iconStrokePressed;
        private readonly Paint _iconFill;
        private readonly Paint _editLabel;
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

        private int _p1Pointer = -1;
        private float _p1KnobX;
        private float _p1KnobY;

        private bool _controlsEnabled = true;

        /// <summary>
        /// Master switch owned by the in-game OPTIONS -> ANDROID menu. When off
        /// the overlay disappears and stops consuming touches, so an external
        /// keyboard or a fully button-driven setup can claim every pixel.
        /// The OTG auto-hide is a separate concern and lives in MainActivity.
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

            _iconStroke = new Paint(PaintFlags.AntiAlias);
            _iconStroke.Color = global::Android.Graphics.Color.Argb(240, 255, 255, 255);
            _iconStroke.SetStyle(Paint.Style.Stroke);
            _iconStroke.StrokeCap = Paint.Cap.Round;
            _iconStroke.StrokeJoin = Paint.Join.Round;
            _iconStroke.StrokeWidth = 4f;

            // Pressed icons must stay strokes: switching to a filled paint would
            // make the line art vanish, since Fill draws nothing for an open path.
            _iconStrokePressed = new Paint(PaintFlags.AntiAlias);
            _iconStrokePressed.Color = global::Android.Graphics.Color.Argb(255, 255, 255, 255);
            _iconStrokePressed.SetStyle(Paint.Style.Stroke);
            _iconStrokePressed.StrokeCap = Paint.Cap.Round;
            _iconStrokePressed.StrokeJoin = Paint.Join.Round;
            _iconStrokePressed.StrokeWidth = 4f;

            _iconFill = new Paint(PaintFlags.AntiAlias);
            _iconFill.Color = global::Android.Graphics.Color.Argb(240, 255, 255, 255);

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
        /// The centered 16:9 play band. The renderer letterboxes in <em>both</em>
        /// axes (see Graphics.cs: it fits the 16:9 viewport inside the window),
        /// so a 16:10 tablet gets top/bottom bars and a wider-than-16:9 screen
        /// gets side bars. Controls are laid out inside this rect, never the raw
        /// window, otherwise they drift into the bars and feel detached.
        /// </summary>
        private float SafeLeft
        {
            get
            {
                float wide = Height * (16f / 9f);
                return wide >= Width ? 0f : (Width - wide) / 2f;
            }
        }

        private float SafeTop
        {
            get
            {
                float tall = Width * (9f / 16f);
                return tall >= Height ? 0f : (Height - tall) / 2f;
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
        /// Mobile-game layout: stick bottom-left, action keys as a circular
        /// diamond under the right thumb.
        ///
        /// The cluster is anchored to the bottom-right corner and sized by
        /// <em>frequency of use</em>, which is what makes a touch layout feel
        /// right: SHOOT is the largest and closest to the resting thumb,
        /// JUMP and GRAB are one step down, QUACK is smaller because it is a
        /// taunt, and RAGDOLL is the smallest because it is situational. The
        /// sizes give the thumb a size cue for what it is about to press.
        ///
        /// Geometry: SHOOT sits on the corner-facing point, QUACK opposite it,
        /// JUMP above and GRAB below. RAGDOLL rides the free upper-left
        /// diagonal so it never crowds queued presses.
        /// </summary>
        private void BuildDefaultLayout()
        {
            _controls.Clear();

            float u = _dp * UiScale;
            float pad = Math.Max(10f * u, SafeWidth * 0.022f);

            // --- movement stick, bottom-left -------------------------------
            float stick = Math.Min(Math.Min(SafeHeight * 0.42f, 150f * u), SafeWidth * 0.26f);
            float stickR = stick / 2f;
            AddStick("p1", "MOVE",
                SafeLeft + pad + stickR,
                SafeBottom - pad - stickR,
                stick);

            // --- action cluster, bottom-right ------------------------------
            float shootD = Math.Min(Math.Min(SafeHeight * 0.185f, 68f * u), SafeWidth * 0.13f);
            float jumpD = shootD * 0.94f;
            float grabD = shootD * 0.88f;
            float quackD = shootD * 0.78f;
            float ragD = shootD * 0.66f;

            float step = shootD * 1.05f;              // diamond half-diagonal
            float shootR = shootD / 2f;
            float grabR = grabD / 2f;

            // Anchor on the lowest circle (GRAB) so the cluster never pokes
            // below the play band, then stack upwards.
            float grabCY = SafeBottom - pad - grabR;
            float cx = SafeRight - pad - shootR;      // SHOOT x, nearest the corner
            float cy = grabCY - step;                 // SHOOT/QUACK row

            AddButton("shoot", "SHOOT", cx, cy, shootD, shootD);
            AddButton("jump", "JUMP", cx, cy - step, jumpD, jumpD);
            AddButton("grab", "GRAB", cx, cy + step, grabD, grabD);
            AddButton("quack", "QUACK", cx - step, cy, quackD, quackD);
            AddButton("ragdoll", "RAG", cx - step, cy - step, ragD, ragD);

            // --- online: PLAY ONLINE opens with MENU2 (Q on the keyboard
            // profile). Without an external keyboard the LAN browser would be
            // unreachable on touch, so it gets its own key. Parked in the top
            // right: it is only pressed from the lobby, never mid-fight.
            AddButton("lan", "ONLINE", SafeRight - pad - quackD / 2f,
                SafeTop + pad + quackD / 2f, quackD, quackD);

            // --- menu: top centre, clear of both thumbs -------------------
            AddButton("menu", "MENU", (SafeLeft + SafeRight) / 2f,
                SafeTop + pad + 22f * u + shootD * 0.32f, shootD * 0.82f, shootD * 0.82f);
        }

        private void AddStick(string id, string label, float cx, float cy, float size)
        {
            _controls.Add(new Control
            {
                Id = id,
                Label = label,
                Stick = true,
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
            // Toolbar lives inside the play band too, so RESET cannot overlap
            // the MENU button when the window is wider than 16:9.
            float margin = 12f * _dp;
            float top = margin + 35f * _dp;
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
            _p1KnobX = ControlById("p1")?.CX ?? 0f;
            _p1KnobY = ControlById("p1")?.CY ?? 0f;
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
                    canvas.DrawCircle(control.CX, control.CY, control.Radius + 9f, _selectedPaint);
                }
            }

            DrawToolbar(canvas, _editRect, _editMode ? "DONE" : "EDIT", _toolbarPaint);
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

            float knobX = control.CX;
            float knobY = control.CY;
            if (!_editMode && _p1Pointer >= 0)
            {
                knobX = _p1KnobX;
                knobY = _p1KnobY;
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
            float radius = control.Radius;
            bool down = _pressed.Contains(control.Id) && !_editMode;

            canvas.DrawCircle(control.CX, control.CY, radius,
                down ? _buttonFillPressed : _buttonFill);
            canvas.DrawCircle(control.CX, control.CY, radius,
                down ? _buttonStrokePressed : _buttonStroke);

            // Icons run oversized relative to the disc on purpose: on a phone
            // the disc is mostly a hit target, while the glyph is what the
            // player actually aims at.
            DrawIcon(canvas, control.Id, control.CX, control.CY, radius * 1.42f, down);

            if (_editMode)
            {
                _editLabel.TextSize = Math.Max(16f, 22f * control.Scale);
                canvas.DrawText(control.Label, control.CX,
                    control.CY + radius + _editLabel.TextSize + 4f * _dp, _editLabel);
            }
        }

        /// <summary>
        /// Vector glyphs, one per action. Drawing them instead of shipping PNGs
        /// keeps the overlay sharp at every density and makes the pressed state
        /// a cheap repaint.
        ///
        /// <paramref name="size"/> is the glyph box; each icon is authored in a
        /// -0.5..0.5 unit square so the shapes scale together.
        /// </summary>
        private void DrawIcon(Canvas canvas, string id, float cx, float cy, float size,
            bool pressed)
        {
            float s = size / 2f;
            Paint stroke = pressed ? _iconStrokePressed : _iconStroke;
            stroke.StrokeWidth = Math.Max(2f, size * 0.10f);

            switch (id)
            {
                case "jump":
                {
                    // Upward chevron with a shaft: the platformer jump glyph.
                    using (var p = new Path())
                    {
                        p.MoveTo(cx - s * 0.66f, cy + s * 0.06f);
                        p.LineTo(cx, cy - s * 0.58f);
                        p.LineTo(cx + s * 0.66f, cy + s * 0.06f);
                        canvas.DrawPath(p, stroke);
                    }
                    canvas.DrawLine(cx, cy - s * 0.28f, cx, cy + s * 0.66f, stroke);
                    break;
                }

                case "shoot":
                {
                    // Crosshair: ring, four ticks, centre dot.
                    float r = s * 0.58f;
                    canvas.DrawCircle(cx, cy, r, stroke);
                    float t = s * 0.30f;
                    canvas.DrawLine(cx, cy - r, cx, cy - r - t, stroke);
                    canvas.DrawLine(cx, cy + r, cx, cy + r + t, stroke);
                    canvas.DrawLine(cx - r, cy, cx - r - t, cy, stroke);
                    canvas.DrawLine(cx + r, cy, cx + r + t, cy, stroke);
                    canvas.DrawCircle(cx, cy, s * 0.11f, _iconFill);
                    break;
                }

                case "grab":
                {
                    // Arrow dropping into an open scoop: pick up / grab.
                    canvas.DrawArc(new RectF(cx - s * 0.70f, cy + s * 0.06f,
                        cx + s * 0.70f, cy + s * 1.04f), 0f, 180f, false, stroke);
                    canvas.DrawLine(cx, cy - s * 0.80f, cx, cy + s * 0.18f, stroke);
                    using (var head = new Path())
                    {
                        head.MoveTo(cx - s * 0.34f, cy - s * 0.22f);
                        head.LineTo(cx, cy + s * 0.18f);
                        head.LineTo(cx + s * 0.34f, cy - s * 0.22f);
                        canvas.DrawPath(head, stroke);
                    }
                    break;
                }

                case "quack":
                {
                    // Speaker cone plus sound waves: the "make noise" glyph.
                    using (var cone = new Path())
                    {
                        cone.MoveTo(cx - s * 0.78f, cy - s * 0.22f);
                        cone.LineTo(cx - s * 0.34f, cy - s * 0.22f);
                        cone.LineTo(cx + s * 0.02f, cy - s * 0.62f);
                        cone.LineTo(cx + s * 0.02f, cy + s * 0.62f);
                        cone.LineTo(cx - s * 0.34f, cy + s * 0.22f);
                        cone.LineTo(cx - s * 0.78f, cy + s * 0.22f);
                        cone.Close();
                        canvas.DrawPath(cone, stroke);
                    }
                    canvas.DrawArc(new RectF(cx - s * 0.30f, cy - s * 0.50f,
                        cx + s * 0.44f, cy + s * 0.50f), -50f, 100f, false, stroke);
                    canvas.DrawArc(new RectF(cx - s * 0.24f, cy - s * 0.86f,
                        cx + s * 0.92f, cy + s * 0.86f), -46f, 92f, false, stroke);
                    break;
                }

                case "ragdoll":
                {
                    // Rotating arrow: tumble / ragdoll flip.
                    float r = s * 0.62f;
                    canvas.DrawArc(new RectF(cx - r, cy - r, cx + r, cy + r),
                        40f, 265f, false, stroke);
                    // Arrowhead at the open end of the arc (~40 degrees).
                    double a = 40.0 * Math.PI / 180.0;
                    float tipX = cx + (float)Math.Cos(a) * r;
                    float tipY = cy + (float)Math.Sin(a) * r;
                    using (var head = new Path())
                    {
                        head.MoveTo(tipX - s * 0.30f, tipY - s * 0.16f);
                        head.LineTo(tipX, tipY);
                        head.LineTo(tipX - s * 0.06f, tipY + s * 0.34f);
                        canvas.DrawPath(head, stroke);
                    }
                    break;
                }

                case "menu":
                {
                    // Hamburger: opens the in-game menu.
                    for (int i = -1; i <= 1; i++)
                    {
                        float y = cy + i * s * 0.46f;
                        canvas.DrawLine(cx - s * 0.62f, y, cx + s * 0.62f, y, stroke);
                    }
                    break;
                }

                case "lan":
                {
                    // Globe with a meridian: PLAY ONLINE / LAN browser.
                    float r = s * 0.60f;
                    canvas.DrawCircle(cx, cy, r, stroke);
                    canvas.DrawLine(cx - r, cy, cx + r, cy, stroke);
                    using (var meridian = new Path())
                    {
                        meridian.MoveTo(cx, cy - r);
                        meridian.CubicTo(cx + r * 0.62f, cy - r * 0.5f,
                            cx + r * 0.62f, cy + r * 0.5f, cx, cy + r);
                        meridian.CubicTo(cx - r * 0.62f, cy + r * 0.5f,
                            cx - r * 0.62f, cy - r * 0.5f, cx, cy - r);
                        canvas.DrawPath(meridian, stroke);
                    }
                    break;
                }
            }
        }

        private void DrawToolbar(Canvas canvas, RectF rect, string text, Paint paint)
        {
            canvas.DrawRoundRect(rect, 16f, 16f, _buttonFill);
            canvas.DrawRoundRect(rect, 16f, 16f, _buttonStroke);
            float baseline = rect.CenterY() - (paint.Descent() + paint.Ascent()) / 2f;
            canvas.DrawText(text, rect.CenterX(), baseline, paint);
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

            Control stick = ControlById("p1");
            if (stick != null && _p1Pointer < 0 && Hits(stick, x, y))
            {
                _p1Pointer = pointerId;
                UpdateStick(x, y);
                return true;
            }
            foreach (Control control in _controls)
            {
                if (!control.Stick && Hits(control, x, y))
                {
                    _buttonPointers[pointerId] = control;
                    _pressed.Add(control.Id);
                    VirtualInput.SetKey(ScancodeFor(control.Id), true);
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

            if (pointerId == _p1Pointer)
            {
                UpdateStick(x, y);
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

            if (pointerId == _p1Pointer)
            {
                _p1Pointer = -1;
                VirtualInput.SetStick(0f, 0f);
                Invalidate();
            }
            if (_buttonPointers.TryGetValue(pointerId, out Control control))
            {
                _pressed.Remove(control.Id);
                VirtualInput.ReleaseDelayed(ScancodeFor(control.Id));
                _buttonPointers.Remove(pointerId);
                Invalidate();
            }
        }

        private void ReleaseAll()
        {
            _p1Pointer = -1;
            _dragging = null;
            _dragPointer = -1;
            foreach (Control control in _buttonPointers.Values)
            {
                _pressed.Remove(control.Id);
                VirtualInput.SetKey(ScancodeFor(control.Id), false);
            }
            _buttonPointers.Clear();
            _pressed.Clear();
            VirtualInput.SetStick(0f, 0f);
            Invalidate();
        }

        private void ToggleEdit()
        {
            _editMode = !_editMode;
            _selected = null;
            _dragging = null;
            _dragPointer = -1;
            if (!_editMode)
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

        private void UpdateStick(float x, float y)
        {
            Control control = ControlById("p1");
            if (control == null)
            {
                return;
            }
            float radius = control.Bounds.Width() / 2f;
            float dx = x - control.CX;
            float dy = y - control.CY;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length > radius && length > 0f)
            {
                dx = dx / length * radius;
                dy = dy / length * radius;
            }
            _p1KnobX = control.CX + dx;
            _p1KnobY = control.CY + dy;
            Invalidate();
            VirtualInput.SetStick(dx / radius, dy / radius);
        }

        private bool Hits(Control control, float x, float y)
        {
            float radius = control.Radius;
            // Circular hit area with a small slop: a forgiving multiplier would
            // let the stick swallow presses aimed at the keys just above it.
            float slop = control.Stick ? 0f : Math.Max(6f, radius * 0.10f);
            return Distance(x, y, control.CX, control.CY) <= radius + slop;
        }

        private static Sdl.SDL_Scancode ScancodeFor(string id)
        {
            switch (id)
            {
                case "menu": return Sdl.SDL_Scancode.SDL_SCANCODE_ESCAPE;
                case "jump": return Sdl.SDL_Scancode.SDL_SCANCODE_SPACE;
                case "shoot": return Sdl.SDL_Scancode.SDL_SCANCODE_H;
                case "grab": return Sdl.SDL_Scancode.SDL_SCANCODE_G;
                case "quack": return Sdl.SDL_Scancode.SDL_SCANCODE_E;
                case "ragdoll": return Sdl.SDL_Scancode.SDL_SCANCODE_F;
                // Triggers.Menu2 on the "KEYBOARD P1" profile, which is what the
                // lobby listens to for PLAY ONLINE.
                case "lan": return Sdl.SDL_Scancode.SDL_SCANCODE_Q;
                default: return Sdl.SDL_Scancode.SDL_SCANCODE_UNKNOWN;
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
