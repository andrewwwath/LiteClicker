// LiteClicker - lightweight autoclicker for Windows.
// Build: csc /codepage:65001 /target:winexe /optimize+ /win32icon:LiteClicker.ico
//            /resource:LiteClicker-icon.png,logo.png /out:LiteClicker.exe LiteClicker.cs
// Uses SendInput (OS-level input injection) so clicks reach DirectX/OpenGL/Vulkan
// games, fullscreen apps and normal windows alike. Keyboard presses are sent as
// hardware scancodes, which games using DirectInput/raw input require.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("LiteClicker")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace LiteClicker
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public INPUTUNION u; }
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint p);
        [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint p);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static bool IsDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
    }

    public class Config
    {
        public int Hours = 0, Minutes = 0, Seconds = 0, Millis = 100;
        public int Jitter = 0;
        public int Action = 0;        // 0 Left, 1 Right, 2 Middle, 3 Mouse4, 4 Mouse5, 5 Keyboard key
        public int KeyVk = 0x20;      // Space
        public bool DoubleClick = false;
        public int HoldMs = 10;
        public bool Limited = false;
        public int Count = 100;
        public bool FixedPos = false;
        public int X = 0, Y = 0;
        public int HotkeyVk = 0x75;   // F6
        public bool HoldMode = false;
        public bool TopMost = true;

        public int IntervalMs { get { return Math.Max(1, ((Hours * 60 + Minutes) * 60 + Seconds) * 1000 + Millis); } }
        public Config Clone() { return (Config)MemberwiseClone(); }

        static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LiteClicker.ini"); } }

        public void Save()
        {
            try
            {
                using (var w = new StreamWriter(FilePath))
                    foreach (FieldInfo f in typeof(Config).GetFields())
                        w.WriteLine(f.Name + "=" + f.GetValue(this));
            }
            catch { }
        }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (!File.Exists(FilePath)) return c;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    FieldInfo f = typeof(Config).GetField(line.Substring(0, i).Trim());
                    if (f == null) continue;
                    string v = line.Substring(i + 1).Trim();
                    try { f.SetValue(c, Convert.ChangeType(v, f.FieldType)); } catch { }
                }
            }
            catch { }
            return c;
        }
    }

    static class Clicker
    {
        static readonly int InputSize = Marshal.SizeOf(typeof(Native.INPUT));
        static readonly uint[] DownFlags = { 0x0002, 0x0008, 0x0020, 0x0080, 0x0080 };
        static readonly uint[] UpFlags   = { 0x0004, 0x0010, 0x0040, 0x0100, 0x0100 };

        static Native.INPUT Make(Config c, bool down)
        {
            var inp = new Native.INPUT();
            if (c.Action < 5)
            {
                inp.type = 0; // mouse
                inp.u.mi.dwFlags = down ? DownFlags[c.Action] : UpFlags[c.Action];
                if (c.Action == 3) inp.u.mi.mouseData = 1;
                if (c.Action == 4) inp.u.mi.mouseData = 2;
            }
            else
            {
                inp.type = 1; // keyboard
                uint scan = Native.MapVirtualKey((uint)c.KeyVk, 0);
                if (scan != 0)
                {
                    inp.u.ki.wScan = (ushort)scan;
                    inp.u.ki.dwFlags = 0x0008; // SCANCODE
                    if (IsExtended(c.KeyVk)) inp.u.ki.dwFlags |= 0x0001;
                }
                else inp.u.ki.wVk = (ushort)c.KeyVk;
                if (!down) inp.u.ki.dwFlags |= 0x0002; // KEYUP
            }
            return inp;
        }

        static bool IsExtended(int vk)
        {
            return (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0xA3 || vk == 0xA5
                || vk == 0x5B || vk == 0x5C || vk == 0x6F || vk == 0x90;
        }

        public static void Perform(Config c)
        {
            int times = c.DoubleClick ? 2 : 1;
            for (int i = 0; i < times; i++)
            {
                if (i > 0) Thread.Sleep(15);
                if (c.HoldMs <= 0)
                {
                    Native.SendInput(2, new[] { Make(c, true), Make(c, false) }, InputSize);
                }
                else
                {
                    Native.SendInput(1, new[] { Make(c, true) }, InputSize);
                    Thread.Sleep(c.HoldMs);
                    Native.SendInput(1, new[] { Make(c, false) }, InputSize);
                }
            }
        }
    }

    // =====================================================================
    //  Theme + custom dark controls
    // =====================================================================
    static class Theme
    {
        public static readonly Color Bg          = Color.FromArgb(15, 15, 20);
        public static readonly Color Card        = Color.FromArgb(26, 26, 35);
        public static readonly Color CardBorder  = Color.FromArgb(38, 38, 51);
        public static readonly Color Field       = Color.FromArgb(35, 35, 48);
        public static readonly Color FieldHover  = Color.FromArgb(43, 43, 58);
        public static readonly Color FieldBorder = Color.FromArgb(49, 49, 66);
        public static readonly Color Selected    = Color.FromArgb(60, 60, 84);
        public static readonly Color Text        = Color.FromArgb(236, 236, 241);
        public static readonly Color Muted       = Color.FromArgb(142, 142, 163);
        public static readonly Color Dim         = Color.FromArgb(84, 84, 102);
        public static readonly Color Accent1     = Color.FromArgb(56, 189, 248);
        public static readonly Color Accent2     = Color.FromArgb(139, 92, 246);
        public static readonly Color Green       = Color.FromArgb(52, 211, 153);
        public static readonly Color Red         = Color.FromArgb(244, 63, 94);

        public static float S = 1f;
        public static Font Ui, UiBold, Small, Title;

        public static void Init(float scale)
        {
            S = scale;
            string text = HasFont("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
            string disp = HasFont("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI";
            Ui = new Font(text, 9.5f);
            UiBold = new Font(text, 9.5f, FontStyle.Bold);
            Small = new Font(text, 7.5f, FontStyle.Bold);
            Title = new Font(disp, 13f, FontStyle.Bold);
        }

        static bool HasFont(string name)
        {
            foreach (FontFamily f in FontFamily.Families) if (f.Name == name) return true;
            return false;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float rad, Brush fill, Color? border)
        {
            using (var p = Round(r, rad))
            {
                g.FillPath(fill, p);
                if (border.HasValue) using (var pen = new Pen(border.Value, 1f)) g.DrawPath(pen, p);
            }
        }

        public static RectangleF Inset(Rectangle r) { return new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1.5f, r.Height - 1.5f); }

        public static Brush AccentBrush(RectangleF r)
        {
            return new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Accent1, Accent2, 0f);
        }
    }

    class DarkControl : Control
    {
        public DarkControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            Font = Theme.Ui;
            ForeColor = Theme.Text;
        }
        protected Graphics Prep(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            return g;
        }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    }

    class Card : Panel
    {
        public string Title;
        public Card(string title)
        {
            Title = title;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.Card))
                Theme.FillRound(g, Theme.Inset(ClientRectangle), 12 * Theme.S, b, Theme.CardBorder);
            TextRenderer.DrawText(g, Title, Theme.Small, new Point((int)(14 * Theme.S), (int)(12 * Theme.S)), Theme.Muted, TextFormatFlags.NoPrefix);
        }
    }

    // Borderless numeric text box: digits only, arrow keys / mouse wheel step the value
    class NumBox : TextBox
    {
        decimal val, min, max = decimal.MaxValue;
        public event EventHandler ValueChanged;
        public NumBox()
        {
            BorderStyle = BorderStyle.None;
            TextAlign = HorizontalAlignment.Center;
            BackColor = Theme.Field;
            ForeColor = Theme.Text;
            Font = Theme.Ui;
            MaxLength = 10;
            Text = "0";
        }
        public decimal Minimum { get { return min; } set { min = value; Value = val; } }
        public decimal Maximum { get { return max; } set { max = value; Value = val; } }
        public decimal Value
        {
            get { return val; }
            set
            {
                value = Math.Max(min, Math.Min(max, value));
                bool changed = value != val;
                val = value;
                if (Text != val.ToString()) Text = val.ToString();
                if (changed && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }
        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            decimal v;
            if (decimal.TryParse(Text, out v))
            {
                v = Math.Max(min, Math.Min(max, v));
                if (v != val) { val = v; if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
            }
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && !(e.KeyChar == '-' && min < 0)) e.Handled = true;
            base.OnKeyPress(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up) { Value = val + 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { Value = val - 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { Value = val; Text = val.ToString(); e.Handled = e.SuppressKeyPress = true; }
            base.OnKeyDown(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Focused) Value = val + Math.Sign(e.Delta);
            base.OnMouseWheel(e);
        }
        protected override void OnLeave(EventArgs e) { Text = val.ToString(); base.OnLeave(e); }
    }

    // Rounded field container for a NumBox
    class Field : Panel
    {
        public readonly NumBox Num;
        bool focused;
        public Field(NumBox n)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Field;
            Cursor = Cursors.IBeam;
            Num = n;
            Controls.Add(n);
            n.Enter += delegate { focused = true; Invalidate(); };
            n.Leave += delegate { focused = false; Invalidate(); };
            n.EnabledChanged += delegate { Invalidate(); };
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = (int)(6 * Theme.S);
            Num.Left = pad;
            Num.Width = Width - 2 * pad;
            Num.Top = (Height - Num.Height) / 2;
        }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Num.Focus(); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color border = !Num.Enabled ? Theme.CardBorder : focused ? Theme.Accent1 : Theme.FieldBorder;
            using (var b = new SolidBrush(Theme.Field))
                Theme.FillRound(g, Theme.Inset(ClientRectangle), 8 * Theme.S, b, border);
        }
    }

    class Segmented : DarkControl
    {
        readonly string[] items;
        int sel, hover = -1;
        public event EventHandler SelectedIndexChanged;
        public Segmented(params string[] items) { this.items = items; Cursor = Cursors.Hand; }
        public int SelectedIndex
        {
            get { return sel; }
            set
            {
                value = Math.Max(0, Math.Min(items.Length - 1, value));
                if (sel == value) return;
                sel = value; Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }
        int IndexAt(int x) { return Math.Max(0, Math.Min(items.Length - 1, x * items.Length / Math.Max(1, Width))); }
        protected override void OnMouseMove(MouseEventArgs e) { int h = IndexAt(e.X); if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (Enabled && e.Button == MouseButtons.Left) SelectedIndex = IndexAt(e.X); base.OnMouseDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = Theme.Inset(ClientRectangle);
            using (var b = new SolidBrush(Theme.Field))
                Theme.FillRound(g, r, 8 * Theme.S, b, Enabled ? Theme.FieldBorder : Theme.CardBorder);
            float pad = 3 * Theme.S;
            float w = (r.Width - 2 * pad) / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                var seg = new RectangleF(r.X + pad + i * w, r.Y + pad, w, r.Height - 2 * pad);
                if (i == sel)
                    using (var b = new SolidBrush(Enabled ? Theme.Selected : Theme.FieldHover))
                        Theme.FillRound(g, seg, 6 * Theme.S, b, null);
                Color c = !Enabled ? Theme.Dim : i == sel ? Theme.Text : i == hover ? Color.FromArgb(200, 200, 215) : Theme.Muted;
                TextRenderer.DrawText(g, items[i], i == sel ? Theme.UiBold : Theme.Ui, Rectangle.Round(seg), c,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }
    }

    class ToggleSwitch : DarkControl
    {
        bool on;
        public event EventHandler CheckedChanged;
        public ToggleSwitch() { Cursor = Cursors.Hand; }
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }
        protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float S = Theme.S, tw = 36 * S, th = 20 * S;
            var track = new RectangleF(0.5f, (Height - th) / 2, tw, th);
            if (on)
                using (var b = Theme.AccentBrush(track)) Theme.FillRound(g, track, th / 2, b, null);
            else
                using (var b = new SolidBrush(Theme.Field)) Theme.FillRound(g, track, th / 2, b, Theme.FieldBorder);
            float d = 14 * S;
            float kx = on ? track.Right - 3 * S - d : track.X + 3 * S;
            using (var b = new SolidBrush(on ? Color.White : Theme.Muted))
                g.FillEllipse(b, kx, track.Y + (th - d) / 2, d, d);
            var tr = new Rectangle((int)(tw + 8 * S), 0, Width - (int)(tw + 8 * S), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    class ModernButton : DarkControl
    {
        public bool Primary;
        public Color? Solid;
        bool hover, down;
        public ModernButton() { Cursor = Cursors.Hand; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = Theme.Inset(ClientRectangle);
            float rad = 8 * Theme.S;
            bool strong = Enabled && (Primary || Solid.HasValue);
            if (!Enabled)
                using (var b = new SolidBrush(Theme.Field)) Theme.FillRound(g, r, rad, b, Theme.CardBorder);
            else if (Solid.HasValue)
                using (var b = new SolidBrush(Solid.Value)) Theme.FillRound(g, r, rad, b, null);
            else if (Primary)
                using (var b = Theme.AccentBrush(r)) Theme.FillRound(g, r, rad, b, null);
            else
                using (var b = new SolidBrush(hover ? Theme.FieldHover : Theme.Field)) Theme.FillRound(g, r, rad, b, Theme.FieldBorder);

            if (strong && (hover || down))
                using (var b = new SolidBrush(down ? Color.FromArgb(40, 0, 0, 0) : Color.FromArgb(22, 255, 255, 255)))
                    Theme.FillRound(g, r, rad, b, null);

            Color tc = !Enabled ? Theme.Dim : strong ? Color.White : Theme.Text;
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, tc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    class Pill : DarkControl
    {
        public Color Dot = Theme.Muted;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = Theme.Inset(ClientRectangle);
            using (var b = new SolidBrush(Theme.Card)) Theme.FillRound(g, r, r.Height / 2, b, Theme.CardBorder);
            float S = Theme.S, d = 8 * S;
            using (var b = new SolidBrush(Dot)) g.FillEllipse(b, 12 * S, (Height - d) / 2, d, d);
            var tr = new Rectangle((int)(26 * S), 0, Width - (int)(30 * S), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    // =====================================================================
    //  Main window
    // =====================================================================
    public class MainForm : Form
    {
        Config cfg;
        volatile bool running, closing;
        volatile int generation;
        volatile int clickCount;
        volatile int hotVk;
        volatile bool holdMode;
        volatile int bindTarget; // 0 none, 1 hotkey, 2 action key

        NumBox nH, nM, nS, nMs, nJitter, nHold, nCount, nX, nY;
        Segmented segAction, segType, segRepeat, segPos, segMode;
        ModernButton btnKey, btnPick, btnHotkey, btnStart;
        ToggleSwitch swTop;
        Label lblCps, lblHint;
        Pill pill;
        Card[] settingCards;
        Image logo;
        System.Windows.Forms.Timer uiTimer, pickTimer;
        int pickCountdown;

        public MainForm()
        {
            cfg = Config.Load();
            hotVk = cfg.HotkeyVk;
            holdMode = cfg.HoldMode;
            try { logo = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png")); } catch { }
            BuildUi();
            ApplyConfigToUi();

            uiTimer = new System.Windows.Forms.Timer { Interval = 100 };
            uiTimer.Tick += delegate { if (running) UpdateStatus(); };
            uiTimer.Start();

            var poller = new Thread(PollLoop) { IsBackground = true, Name = "HotkeyPoller" };
            poller.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int one = 1;
                Native.DwmSetWindowAttribute(Handle, 20, ref one, 4);   // dark title bar
                int cap = Theme.Bg.R | (Theme.Bg.G << 8) | (Theme.Bg.B << 16);
                Native.DwmSetWindowAttribute(Handle, 35, ref cap, 4);   // caption color (Windows 11)
                int round = 2;
                Native.DwmSetWindowAttribute(Handle, 33, ref round, 4); // rounded corners (Windows 11)
            }
            catch { }
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); ActiveControl = null; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            float S = Theme.S;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (logo != null) g.DrawImage(logo, 18 * S, 17 * S, 30 * S, 30 * S);
            TextRenderer.DrawText(g, "LiteClicker", Theme.Title, new Point((int)(56 * S), (int)(18 * S)), Theme.Text);
        }

        // ---------- UI construction ----------
        Label L(Control p, string t, int x, int y)
        {
            var l = new Label { Text = t, Left = x, Top = y + 7, AutoSize = true, BackColor = Theme.Card, ForeColor = Theme.Muted };
            p.Controls.Add(l); return l;
        }
        NumBox N(Control p, int x, int y, int w, int min, int max)
        {
            var n = new NumBox { Maximum = max, Minimum = min };
            var f = new Field(n) { Left = x, Top = y, Width = w, Height = 30 };
            p.Controls.Add(f); return n;
        }
        Card AddCard(string title, int y, int h)
        {
            var c = new Card(title) { Left = 16, Top = y, Width = 388, Height = h };
            Controls.Add(c); return c;
        }
        T Add<T>(Control p, T c, int x, int y, int w, int h) where T : Control
        {
            c.SetBounds(x, y, w, h); p.Controls.Add(c); return c;
        }

        void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.Ui;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            DoubleBuffered = true;
            Text = "LiteClicker";
            ClientSize = new Size(420, 652);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var tip = new ToolTip { OwnerDraw = true, InitialDelay = 400 };
            tip.Draw += (s, e) =>
            {
                using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var p = new Pen(Theme.FieldBorder)) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, e.Bounds, Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };

            pill = Add(this, new Pill(), 274, 18, 130, 28);

            // Interval
            var cI = AddCard("INTERVAL", 64, 122);
            nH = N(cI, 14, 38, 60, 0, 999);    L(cI, "h", 78, 38);
            nM = N(cI, 100, 38, 60, 0, 59);    L(cI, "m", 164, 38);
            nS = N(cI, 186, 38, 60, 0, 59);    L(cI, "s", 250, 38);
            nMs = N(cI, 272, 38, 72, 0, 999);  L(cI, "ms", 348, 38);
            L(cI, "Random offset ±", 14, 78);
            nJitter = N(cI, 128, 78, 64, 0, 10000); L(cI, "ms", 198, 78);
            lblCps = new Label { Left = 220, Top = 78, Width = 154, Height = 30, TextAlign = ContentAlignment.MiddleRight,
                                 BackColor = Theme.Card, ForeColor = Theme.Accent1, Font = Theme.UiBold };
            cI.Controls.Add(lblCps);
            tip.SetToolTip(nJitter, "Randomizes each delay by up to this many ms\nso clicks look less robotic.");

            // Click
            var cC = AddCard("CLICK", 198, 122);
            segAction = Add(cC, new Segmented("Left", "Right", "Middle", "M4", "M5", "Key"), 14, 38, 360, 30);
            segType = Add(cC, new Segmented("Single", "Double"), 14, 78, 140, 30);
            L(cC, "Hold", 166, 78);
            nHold = N(cC, 202, 78, 56, 0, 10000); L(cC, "ms", 262, 78);
            btnKey = Add(cC, new ModernButton(), 290, 78, 84, 30);
            tip.SetToolTip(nHold, "How long the button stays down per click.\nRaise to 30-50 if a game misses clicks; 0 = fastest.");
            tip.SetToolTip(btnKey, "Keyboard key to press (choose \"Key\" above).\nClick, then press a key. Esc cancels.");

            // Repeat & position
            var cR = AddCard("REPEAT & POSITION", 332, 122);
            segRepeat = Add(cR, new Segmented("Forever", "Count"), 14, 38, 140, 30);
            nCount = N(cR, 164, 38, 100, 1, 100000000); L(cR, "times", 270, 38);
            segPos = Add(cR, new Segmented("Cursor", "Fixed"), 14, 78, 140, 30);
            L(cR, "X", 164, 78); nX = N(cR, 178, 78, 56, -32768, 32767);
            L(cR, "Y", 242, 78); nY = N(cR, 256, 78, 56, -32768, 32767);
            btnPick = Add(cR, new ModernButton { Text = "Pick" }, 320, 78, 54, 30);
            tip.SetToolTip(btnPick, "3 second countdown - hover the spot you want.");

            // Hotkey
            var cH = AddCard("HOTKEY", 466, 82);
            btnHotkey = Add(cH, new ModernButton(), 14, 38, 100, 30);
            segMode = Add(cH, new Segmented("Toggle", "Hold"), 124, 38, 140, 30);
            swTop = Add(cH, new ToggleSwitch { Text = "On top" }, 276, 38, 98, 30);
            tip.SetToolTip(btnHotkey, "Click, then press any key or mouse 3/4/5.\nEsc cancels.");
            tip.SetToolTip(segMode, "Toggle: press once to start, again to stop.\nHold: clicks only while the hotkey is held.");

            btnStart = Add(this, new ModernButton { Primary = true }, 16, 564, 388, 46);
            btnStart.Font = new Font(Theme.UiBold.FontFamily, 10.5f, FontStyle.Bold);
            lblHint = new Label { Left = 16, Top = 618, Width = 388, Height = 22, TextAlign = ContentAlignment.MiddleCenter,
                                  BackColor = Theme.Bg, ForeColor = Theme.Muted };
            Controls.Add(lblHint);

            settingCards = new[] { cI, cC, cR };

            // events
            EventHandler recalc = delegate { UpdateCps(); };
            nH.ValueChanged += recalc; nM.ValueChanged += recalc; nS.ValueChanged += recalc;
            nMs.ValueChanged += recalc; segType.SelectedIndexChanged += recalc;
            segAction.SelectedIndexChanged += delegate { btnKey.Enabled = segAction.SelectedIndex == 5 && !running; };
            btnKey.Click += delegate { BeginBind(2); };
            btnHotkey.Click += delegate { BeginBind(1); };
            segMode.SelectedIndexChanged += delegate { holdMode = segMode.SelectedIndex == 1; cfg.HoldMode = holdMode; UpdateStatus(); };
            swTop.CheckedChanged += delegate { TopMost = swTop.Checked; };
            btnPick.Click += delegate { StartPick(); };
            btnStart.Click += delegate { Toggle(); };

            pickTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            pickTimer.Tick += delegate { PickTick(); };

            ResumeLayout(false);
        }

        static decimal Clamp(NumBox n, int v) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }

        void ApplyConfigToUi()
        {
            nH.Value = Clamp(nH, cfg.Hours); nM.Value = Clamp(nM, cfg.Minutes);
            nS.Value = Clamp(nS, cfg.Seconds); nMs.Value = Clamp(nMs, cfg.Millis);
            nJitter.Value = Clamp(nJitter, cfg.Jitter);
            segAction.SelectedIndex = cfg.Action;
            segType.SelectedIndex = cfg.DoubleClick ? 1 : 0;
            nHold.Value = Clamp(nHold, cfg.HoldMs);
            segRepeat.SelectedIndex = cfg.Limited ? 1 : 0;
            nCount.Value = Clamp(nCount, cfg.Count);
            segPos.SelectedIndex = cfg.FixedPos ? 1 : 0;
            nX.Value = Clamp(nX, cfg.X); nY.Value = Clamp(nY, cfg.Y);
            segMode.SelectedIndex = cfg.HoldMode ? 1 : 0;
            swTop.Checked = cfg.TopMost; TopMost = cfg.TopMost;
            RefreshKeyLabels();
            UpdateCps();
            UpdateStatus();
        }

        void ReadUiToConfig()
        {
            cfg.Hours = (int)nH.Value; cfg.Minutes = (int)nM.Value; cfg.Seconds = (int)nS.Value; cfg.Millis = (int)nMs.Value;
            cfg.Jitter = (int)nJitter.Value;
            cfg.Action = segAction.SelectedIndex;
            cfg.DoubleClick = segType.SelectedIndex == 1;
            cfg.HoldMs = (int)nHold.Value;
            cfg.Limited = segRepeat.SelectedIndex == 1; cfg.Count = (int)nCount.Value;
            cfg.FixedPos = segPos.SelectedIndex == 1; cfg.X = (int)nX.Value; cfg.Y = (int)nY.Value;
            cfg.HoldMode = segMode.SelectedIndex == 1;
            cfg.TopMost = swTop.Checked;
        }

        static string KeyName(int vk)
        {
            switch (vk)
            {
                case 0x04: return "Mouse 3";
                case 0x05: return "Mouse 4";
                case 0x06: return "Mouse 5";
                case 0x20: return "Space";
                case 0x0D: return "Enter";
            }
            string s = ((Keys)vk).ToString();
            if (s.Length == 2 && s[0] == 'D' && char.IsDigit(s[1])) s = s.Substring(1);
            return s;
        }

        void RefreshKeyLabels()
        {
            btnKey.Text = KeyName(cfg.KeyVk);
            btnHotkey.Text = KeyName(cfg.HotkeyVk);
        }

        void UpdateCps()
        {
            var tmp = new Config { Hours = (int)nH.Value, Minutes = (int)nM.Value, Seconds = (int)nS.Value, Millis = (int)nMs.Value };
            double cps = 1000.0 / tmp.IntervalMs * (segType.SelectedIndex == 1 ? 2 : 1);
            lblCps.Text = cps >= 1 ? string.Format("{0:0.#} clicks/sec", cps) : string.Format("1 click / {0:0.#} s", 1 / cps);
        }

        void UpdateStatus()
        {
            string key = KeyName(cfg.HotkeyVk);
            if (running)
            {
                pill.Dot = Theme.Green;
                pill.Text = "Running · " + clickCount.ToString("N0");
                btnStart.Primary = false; btnStart.Solid = Theme.Red;
                btnStart.Text = "Stop   (" + key + ")";
            }
            else
            {
                pill.Dot = Theme.Muted;
                pill.Text = "Idle";
                btnStart.Primary = true; btnStart.Solid = null;
                btnStart.Text = "Start   (" + key + ")";
            }
            pill.Invalidate(); btnStart.Invalidate();
            lblHint.ForeColor = Theme.Muted;
            lblHint.Text = holdMode ? "Hold " + key + " anywhere to click" : "Press " + key + " anywhere to start / stop";

            foreach (var card in settingCards)
                foreach (Control c in card.Controls)
                {
                    if (c is Label) { if (c != lblCps) c.ForeColor = running ? Theme.Dim : Theme.Muted; }
                    else c.Enabled = !running;
                }
            btnKey.Enabled = !running && segAction.SelectedIndex == 5;
            btnHotkey.Enabled = !running;
        }

        // ---------- key binding ----------
        void BeginBind(int target)
        {
            if (running) return;
            if (target == 1) btnHotkey.Text = "Press a key…";
            else btnKey.Text = "Press…";
            bindTarget = target;
        }

        void FinishBind(int target, int vk)
        {
            if (vk != 0x1B)
            {
                if (target == 1) { cfg.HotkeyVk = vk; hotVk = vk; }
                else cfg.KeyVk = vk;
            }
            RefreshKeyLabels();
            UpdateStatus();
        }

        static bool Bindable(int vk, int target)
        {
            if (vk >= 0x10 && vk <= 0x12) return false;          // generic Shift/Ctrl/Alt (L/R versions are used)
            if (vk == 0x01 || vk == 0x02) return false;          // left/right mouse
            if (target == 2 && vk >= 0x04 && vk <= 0x06) return false; // action key must be keyboard
            return true;
        }

        // ---------- pick position ----------
        void StartPick()
        {
            pickCountdown = 3;
            btnPick.Text = "3";
            btnPick.Enabled = false;
            pickTimer.Start();
        }

        void PickTick()
        {
            pickCountdown--;
            if (pickCountdown > 0) { btnPick.Text = pickCountdown.ToString(); return; }
            pickTimer.Stop();
            Native.POINT p;
            Native.GetCursorPos(out p);
            nX.Value = Clamp(nX, p.X); nY.Value = Clamp(nY, p.Y);
            segPos.SelectedIndex = 1;
            btnPick.Text = "Pick";
            btnPick.Enabled = !running;
        }

        // ---------- hotkey poller (GetAsyncKeyState works even in fullscreen / raw-input games) ----------
        void PollLoop()
        {
            bool prevHot = true;
            bool[] prev = new bool[256];
            int lastTarget = 0;
            while (!closing)
            {
                int target = bindTarget;
                if (target != 0)
                {
                    bool prime = lastTarget == 0;
                    for (int vk = 1; vk < 255; vk++)
                    {
                        bool down = Native.IsDown(vk);
                        if (!prime && down && !prev[vk] && Bindable(vk, target) && bindTarget != 0)
                        {
                            bindTarget = 0;
                            int v = vk, t = target;
                            SafeInvoke(delegate { FinishBind(t, v); });
                        }
                        prev[vk] = down;
                    }
                    prevHot = true;
                }
                else
                {
                    bool hot = Native.IsDown(hotVk);
                    if (hot != prevHot)
                    {
                        if (holdMode) { if (hot) SafeInvoke(StartClicking); else SafeInvoke(StopClicking); }
                        else if (hot) SafeInvoke(Toggle);
                        prevHot = hot;
                    }
                }
                lastTarget = target;
                Thread.Sleep(5);
            }
        }

        void SafeInvoke(Action a)
        {
            try { if (!closing && IsHandleCreated) BeginInvoke(a); } catch { }
        }

        // ---------- clicking ----------
        void Toggle() { if (running) StopClicking(); else StartClicking(); }

        static int ActionVk(Config c)
        {
            switch (c.Action) { case 0: return 1; case 1: return 2; case 2: return 4; case 3: return 5; case 4: return 6; default: return c.KeyVk; }
        }

        void StartClicking()
        {
            if (running || bindTarget != 0) return;
            ReadUiToConfig();
            if (ActionVk(cfg) == cfg.HotkeyVk)
            {
                lblHint.ForeColor = Theme.Red;
                lblHint.Text = "Hotkey and click action are the same key — change one.";
                return;
            }
            var snapshot = cfg.Clone();
            clickCount = 0;
            running = true;
            int g = ++generation;
            var t = new Thread(delegate () { ClickLoop(snapshot, g); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            t.Start();
            UpdateStatus();
        }

        void StopClicking()
        {
            if (!running) return;
            running = false;
            generation++;
            UpdateStatus();
        }

        bool Alive(int g) { return running && g == generation && !closing; }

        void ClickLoop(Config c, int g)
        {
            var rnd = new Random();
            var sw = Stopwatch.StartNew();
            double next = 0;
            int done = 0;
            while (Alive(g))
            {
                if (c.FixedPos) Native.SetCursorPos(c.X, c.Y);
                Clicker.Perform(c);
                done++;
                clickCount = done;
                if (c.Limited && done >= c.Count) break;

                double iv = c.IntervalMs;
                if (c.Jitter > 0) iv += rnd.Next(-c.Jitter, c.Jitter + 1);
                if (iv < 1) iv = 1;
                next += iv;
                double now = sw.Elapsed.TotalMilliseconds;
                if (next < now - 50) next = now; // fell far behind (e.g. long hold time) - don't burst to catch up

                // precise wait: coarse sleep, then spin for the final ~2ms
                while (Alive(g))
                {
                    double rem = next - sw.Elapsed.TotalMilliseconds;
                    if (rem <= 0) break;
                    if (rem > 2.5) Thread.Sleep((int)Math.Min(rem - 2, 20));
                    else Thread.SpinWait(200);
                }
            }
            if (g == generation && running)
            {
                running = false;
                SafeInvoke(UpdateStatus);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closing = true;
            running = false;
            ReadUiToConfig();
            cfg.Save();
            base.OnFormClosing(e);
        }

        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "LiteClicker_SingleInstance", out created))
            {
                if (!created) { MessageBox.Show("LiteClicker is already running.", "LiteClicker"); return; }
                try { Native.SetProcessDPIAware(); } catch { }
                float scale = 1f;
                try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f; } catch { }
                Theme.Init(scale);
                Native.timeBeginPeriod(1);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
                Native.timeEndPeriod(1);
            }
        }
    }
}
