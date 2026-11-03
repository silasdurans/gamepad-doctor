// Gamepad Doctor - visualização, diagnóstico e remapeamento simples de controles XInput.
// Compilar: .\build.ps1  (usa o csc.exe do .NET Framework que já vem no Windows)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace GamepadDoctor
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct XGamepad { public ushort Buttons; public byte LT; public byte RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XState { public uint Packet; public XGamepad Pad; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XVibration { public ushort Left; public ushort Right; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XCaps { public byte Type; public byte SubType; public ushort Flags; public XGamepad Pad; public XVibration Vib; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XBattery { public byte Type; public byte Level; }

        // Ordinal 100 = XInputGetStateEx, que também informa o botão Guide/Home.
        [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern uint XInputGetStateEx(uint i, out XState s);
        [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint i, out XState s);
        [DllImport("xinput1_4.dll")] public static extern uint XInputSetState(uint i, ref XVibration v);
        [DllImport("xinput1_4.dll")] public static extern uint XInputGetCapabilities(uint i, uint flags, out XCaps c);
        [DllImport("xinput1_4.dll")] public static extern uint XInputGetBatteryInformation(uint i, byte devType, out XBattery b);

        static bool exAvailable = true;
        public static bool GetState(int i, out XState s)
        {
            if (exAvailable)
            {
                try { return XInputGetStateEx((uint)i, out s) == 0; }
                catch (EntryPointNotFoundException) { exAvailable = false; }
            }
            return XInputGetState((uint)i, out s) == 0;
        }

        public static void Vibrate(int i, double left, double right)
        {
            var v = new XVibration { Left = (ushort)(left * 65535), Right = (ushort)(right * 65535) };
            XInputSetState((uint)i, ref v);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public InputUnion u; }

        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string app, string idList);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        static readonly HashSet<Keys> extendedKeys = new HashSet<Keys> {
            Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.Insert, Keys.Delete, Keys.Home, Keys.End,
            Keys.PageUp, Keys.PageDown, Keys.RControlKey, Keys.RMenu, Keys.Divide, Keys.NumLock };

        static void Send(INPUT inp) { SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(INPUT))); }

        public static void Key(Keys k, bool down)
        {
            var inp = new INPUT();
            if (k == Keys.LButton || k == Keys.RButton || k == Keys.MButton)
            {
                inp.type = 0;
                if (k == Keys.LButton) inp.u.mi.dwFlags = down ? 0x0002u : 0x0004u;
                else if (k == Keys.RButton) inp.u.mi.dwFlags = down ? 0x0008u : 0x0010u;
                else inp.u.mi.dwFlags = down ? 0x0020u : 0x0040u;
                Send(inp);
                return;
            }
            inp.type = 1;
            ushort vk = (ushort)k;
            ushort sc = (ushort)MapVirtualKey(vk, 0);
            inp.u.ki.wVk = vk;
            uint flags = 0;
            // Scan codes são lidos por jogos que ignoram teclas virtuais (DirectInput/raw input).
            if (sc != 0) { inp.u.ki.wScan = sc; flags |= 0x0008; }
            if (extendedKeys.Contains(k)) flags |= 0x0001;
            if (!down) flags |= 0x0002;
            inp.u.ki.dwFlags = flags;
            Send(inp);
        }

        public static void MouseMove(int dx, int dy)
        {
            var inp = new INPUT();
            inp.type = 0;
            inp.u.mi.dx = dx; inp.u.mi.dy = dy; inp.u.mi.dwFlags = 0x0001;
            Send(inp);
        }
    }

    static class Pad
    {
        public static readonly string[] Inputs = {
            "A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "Guide", "LS", "RS",
            "Cima", "Baixo", "Esquerda", "Direita", "LS Cima", "LS Baixo", "LS Esq", "LS Dir" };
        public const int DeadL = 7849, DeadR = 8689, TriggerThreshold = 30, StickDir = 16000;

        public static bool Active(string name, Native.XGamepad p)
        {
            switch (name)
            {
                case "Cima": return (p.Buttons & 0x0001) != 0;
                case "Baixo": return (p.Buttons & 0x0002) != 0;
                case "Esquerda": return (p.Buttons & 0x0004) != 0;
                case "Direita": return (p.Buttons & 0x0008) != 0;
                case "Start": return (p.Buttons & 0x0010) != 0;
                case "Back": return (p.Buttons & 0x0020) != 0;
                case "LS": return (p.Buttons & 0x0040) != 0;
                case "RS": return (p.Buttons & 0x0080) != 0;
                case "LB": return (p.Buttons & 0x0100) != 0;
                case "RB": return (p.Buttons & 0x0200) != 0;
                case "Guide": return (p.Buttons & 0x0400) != 0;
                case "A": return (p.Buttons & 0x1000) != 0;
                case "B": return (p.Buttons & 0x2000) != 0;
                case "X": return (p.Buttons & 0x4000) != 0;
                case "Y": return (p.Buttons & 0x8000) != 0;
                case "LT": return p.LT > TriggerThreshold;
                case "RT": return p.RT > TriggerThreshold;
                case "LS Cima": return p.LY > StickDir;
                case "LS Baixo": return p.LY < -StickDir;
                case "LS Esq": return p.LX < -StickDir;
                case "LS Dir": return p.LX > StickDir;
            }
            return false;
        }
    }

    // Base de dispositivos conhecidos: fabricante por VID e significado de alguns VID:PID.
    static class KnownDevices
    {
        public static readonly Dictionary<string, string> Vendors = new Dictionary<string, string> {
            {"045E","Microsoft"}, {"3537","GameSir"}, {"054C","Sony"}, {"057E","Nintendo"}, {"2DC8","8BitDo"},
            {"0E6F","PDP"}, {"24C6","PowerA"}, {"20D6","PowerA"}, {"0F0D","Hori"}, {"046D","Logitech"},
            {"2563","ShanWan (genérico)"}, {"0079","DragonRise (genérico)"}, {"28DE","Valve"}, {"1532","Razer"},
            {"0738","Mad Catz"}, {"1BAD","Harmonix/clone"}, {"11C0","Betop"}, {"2F24","Flydigi"}, {"04B4","Flydigi"} };

        public static readonly Dictionary<string, string> Products = new Dictionary<string, string> {
            {"045E:028E","Xbox 360 com fio (ou clone em modo Xbox 360)"},
            {"045E:0719","Receptor sem fio Xbox 360 para PC"},
            {"045E:028F","Controle Xbox 360 sem fio (via Play & Charge)"},
            {"045E:02D1","Xbox One (USB)"}, {"045E:02DD","Xbox One (USB)"}, {"045E:02EA","Xbox One S (USB)"},
            {"045E:02E0","Xbox One S (Bluetooth)"}, {"045E:02FD","Xbox One S (Bluetooth)"},
            {"045E:0B12","Xbox Series X|S (USB)"}, {"045E:0B13","Xbox Series X|S (Bluetooth)"},
            {"045E:02E3","Xbox Elite"}, {"045E:0B00","Xbox Elite Series 2 (USB)"}, {"045E:0B05","Xbox Elite Series 2 (Bluetooth)"},
            {"045E:02FE","Adaptador sem fio Xbox para Windows"}, {"045E:0B22","Adaptador sem fio Xbox"},
            {"3537:2106","Dongle GameSir SEM controle conectado (esperando o controle/pareamento)"},
            {"3537:1040","GameSir em modo X-input / Xbox 360 (modo PC)"},
            {"054C:05C4","DualShock 4"}, {"054C:09CC","DualShock 4 (v2)"}, {"054C:0BA0","Adaptador sem fio DualShock 4"},
            {"054C:0CE6","DualSense (PS5)"}, {"054C:0DF2","DualSense Edge"},
            {"057E:2009","Switch Pro Controller"}, {"057E:2006","Joy-Con (E)"}, {"057E:2007","Joy-Con (D)"},
            {"046D:C21D","Logitech F310 (modo XInput)"}, {"046D:C216","Logitech F310 (modo DirectInput)"},
            {"046D:C21F","Logitech F710 (modo XInput)"}, {"046D:C219","Logitech F710 (modo DirectInput)"},
            {"28DE:1102","Steam Controller (com fio)"}, {"28DE:1142","Dongle Steam Controller"} };

        public static readonly Dictionary<int, string> ErrorCodes = new Dictionary<int, string> {
            {1,"configuração incorreta"}, {10,"o dispositivo não pode iniciar"}, {22,"dispositivo desabilitado"},
            {28,"driver não instalado"}, {31,"driver não carregou"}, {39,"driver corrompido ou ausente"},
            {43,"o Windows parou o dispositivo (falha de comunicação USB/cabo)"}, {45,"dispositivo desconectado"} };
    }

    class DevEntry { public string Id, Name, Class; public int Err; }

    class DevGroup
    {
        public string Vid, Pid, Name, Vendor, Interp, Bus;
        public bool IsXInput, IsHidGamepad, IsController;
        public int Err;
        public List<DevEntry> Entries = new List<DevEntry>();
        public string Key { get { return Vid + ":" + Pid; } }
        public string Label { get { return Vendor + " " + Key + " (" + Bus + ")"; } }
        public bool Warn { get { return Key == "3537:2106" || (IsHidGamepad && !IsXInput); } }
    }

    // ===================== Tema =====================
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(24, 24, 27);
        public static readonly Color Surface = Color.FromArgb(31, 31, 35);
        public static readonly Color Surface2 = Color.FromArgb(39, 39, 44);
        public static readonly Color Hover = Color.FromArgb(50, 50, 56);
        public static readonly Color Border = Color.FromArgb(56, 56, 63);
        public static readonly Color Text = Color.FromArgb(228, 228, 231);
        public static readonly Color Muted = Color.FromArgb(146, 146, 155);
        // Destaque único e neutro: cinza claro com texto escuro por cima.
        public static readonly Color Accent = Color.FromArgb(212, 212, 216);
        public static readonly Color OnAccent = Color.FromArgb(24, 24, 27);
        public static readonly Color Cyan = Accent;
        public static readonly Color Violet = Accent;
        public static readonly Color Green = Color.FromArgb(120, 178, 138);
        public static readonly Color Amber = Color.FromArgb(206, 168, 96);
        public static readonly Color Red = Color.FromArgb(206, 108, 108);

        public static float Dpi = 1f;
        public static int D(float px) { return (int)Math.Round(px * Dpi); }

        static readonly HashSet<string> families = new HashSet<string>(FontFamily.Families.Select(f => f.Name));
        public static readonly string Display = families.Contains("Segoe UI Semibold") ? "Segoe UI Semibold" : "Segoe UI";
        public static readonly string MonoFamily = families.Contains("Cascadia Mono") ? "Cascadia Mono" : "Consolas";
        public static readonly string Semi = families.Contains("Segoe UI Semibold") ? "Segoe UI Semibold" : "Segoe UI";

        static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();
        public static Font Get(string family, float size, FontStyle st, GraphicsUnit unit)
        {
            string k = family + size + st + unit;
            Font f;
            if (!cache.TryGetValue(k, out f)) { f = new Font(family, size, st, unit); cache[k] = f; }
            return f;
        }
        public static Font UI(float pt) { return Get("Segoe UI", pt, FontStyle.Regular, GraphicsUnit.Point); }
        public static Font UISemi(float pt) { return Get(Semi, pt, FontStyle.Regular, GraphicsUnit.Point); }
        public static Font Head(float pt) { return Get(Display, pt, FontStyle.Regular, GraphicsUnit.Point); }
        public static Font Mono(float pt) { return Get(MonoFamily, pt, FontStyle.Regular, GraphicsUnit.Point); }
        public static Font Px(string family, float px, FontStyle st) { return Get(family, px, family == Display ? FontStyle.Regular : st, GraphicsUnit.Pixel); }

        public static void Prep(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static LinearGradientBrush Gradient(RectangleF r, int alpha)
        {
            var rr = new RectangleF(r.X - 1, r.Y - 1, Math.Max(2, r.Width + 2), Math.Max(2, r.Height + 2));
            return new LinearGradientBrush(rr, Color.FromArgb(alpha, Accent), Color.FromArgb(alpha, Accent), LinearGradientMode.Vertical);
        }

        public static void FillRound(Graphics g, Brush b, RectangleF r, float rad) { using (var p = Round(r, rad)) g.FillPath(b, p); }
        public static void FillRound(Graphics g, Color c, RectangleF r, float rad) { using (var b = new SolidBrush(c)) FillRound(g, b, r, rad); }
        public static void StrokeRound(Graphics g, Color c, RectangleF r, float rad, float w) { using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p); }
        public static void StrokeRound(Graphics g, Brush b, RectangleF r, float rad, float w) { using (var p = Round(r, rad)) using (var pen = new Pen(b, w)) g.DrawPath(pen, p); }

        // Efeitos de brilho desativados no tema sóbrio; mantidos como no-op para não espalhar condicionais.
        public static void Glow(Graphics g, RectangleF r, float rad, Color c, float spread, int alpha) { }
        public static void GlowEllipse(Graphics g, RectangleF r, Color c, float spread, int alpha) { }

        public static void Str(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h, StringAlignment v)
        {
            using (var b = new SolidBrush(c)) Str(g, s, f, b, r, h, v);
        }

        public static void Str(Graphics g, string s, Font f, Brush b, RectangleF r, StringAlignment h, StringAlignment v)
        {
            using (var sf = new StringFormat { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(s, f, b, r, sf);
        }

        public static void DarkTree(Control c)
        {
            if (c is ScrollableControl || c is ListBox) Native.SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
            foreach (Control ch in c.Controls) DarkTree(ch);
        }
    }

    // ===================== Componentes =====================
    class Smooth : Control
    {
        public Smooth()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            ForeColor = Theme.Text;
        }
        protected Color ParentBg { get { return Parent != null ? Parent.BackColor : Theme.Bg; } }
        protected Graphics Begin(PaintEventArgs e) { var g = e.Graphics; Theme.Prep(g); g.Clear(ParentBg); return g; }
    }

    class Card : Panel
    {
        public string Title, Badge;
        public Card(string title)
        {
            Title = title;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            Padding = new Padding(Theme.D(16), Theme.D(title == null ? 16 : 46), Theme.D(16), Theme.D(14));
            Margin = new Padding(Theme.D(6));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prep(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, Theme.Surface, r, Theme.D(8));
            Theme.StrokeRound(g, Theme.Border, r, Theme.D(8), 1);
            if (Title == null) return;
            Theme.Str(g, Title, Theme.Head(10f), Theme.Text, new RectangleF(Theme.D(16), Theme.D(12), Width - Theme.D(140), Theme.D(24)), StringAlignment.Near, StringAlignment.Center);
            if (!string.IsNullOrEmpty(Badge))
                Theme.Str(g, Badge, Theme.UISemi(8.5f), Theme.Muted, new RectangleF(Width - Theme.D(176), Theme.D(12), Theme.D(160), Theme.D(24)), StringAlignment.Far, StringAlignment.Center);
        }
    }

    class FlatButton : Smooth
    {
        public bool Primary;
        bool hover, down;
        public FlatButton(string text, bool primary)
        {
            Text = text; Primary = primary; Cursor = Cursors.Hand;
            Font = Theme.UISemi(9.5f);
            Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.D(34), Theme.D(36));
            Margin = new Padding(0, 0, Theme.D(8), Theme.D(8));
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            var r = new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f);
            float rad = Theme.D(6);
            if (Primary)
            {
                using (var b = Theme.Gradient(r, down ? 190 : 255)) Theme.FillRound(g, b, r, rad);
                Theme.Str(g, Text, Font, Theme.OnAccent, r, StringAlignment.Center, StringAlignment.Center);
            }
            else
            {
                Theme.FillRound(g, down ? Theme.Surface : hover ? Theme.Hover : Theme.Surface2, r, rad);
                Theme.StrokeRound(g, hover ? Theme.Muted : Theme.Border, r, rad, 1);
                Theme.Str(g, Text, Font, Theme.Text, r, StringAlignment.Center, StringAlignment.Center);
            }
        }
    }

    class Toggle : Smooth
    {
        bool on;
        public event EventHandler CheckedChanged;
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }
        public Toggle(string text)
        {
            Text = text; Cursor = Cursors.Hand; Font = Theme.UI(9.5f);
            Size = new Size(Theme.D(56) + TextRenderer.MeasureText(text, Font).Width, Theme.D(34));
            Margin = new Padding(0, 0, Theme.D(16), Theme.D(6));
        }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            float h = Theme.D(22), w = Theme.D(42);
            var pill = new RectangleF(1, (Height - h) / 2, w, h);
            if (on)
            {
                Theme.Glow(g, pill, h / 2, Theme.Cyan, Theme.D(5), 60);
                using (var b = Theme.Gradient(pill, 255)) Theme.FillRound(g, b, pill, h / 2);
            }
            else
            {
                Theme.FillRound(g, Theme.Surface2, pill, h / 2);
                Theme.StrokeRound(g, Theme.Border, pill, h / 2, 1);
            }
            float k = h - Theme.D(6);
            float kx = on ? pill.Right - k - Theme.D(3) : pill.X + Theme.D(3);
            using (var b = new SolidBrush(on ? Theme.OnAccent : Theme.Muted)) g.FillEllipse(b, kx, pill.Y + Theme.D(3), k, k);
            Theme.Str(g, Text, Font, on ? Theme.Text : Color.FromArgb(200, 205, 220), new RectangleF(w + Theme.D(12), 0, Width - w - Theme.D(12), Height), StringAlignment.Near, StringAlignment.Center);
        }
    }

    class Slider : Smooth
    {
        public int Minimum = 0, Maximum = 100;
        public string Suffix = "%";
        int val;
        bool drag;
        public event EventHandler ValueChanged;
        public int Value
        {
            get { return val; }
            set
            {
                int v = Math.Max(Minimum, Math.Min(Maximum, value));
                if (v == val) return;
                val = v; Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }
        public Slider(string label, int value) { Text = label; val = value; Height = Theme.D(48); Cursor = Cursors.Hand; Font = Theme.UI(9); }

        void SetFromX(int x)
        {
            float t = (x - Theme.D(9)) / (float)Math.Max(1, Width - Theme.D(18));
            Value = Minimum + (int)Math.Round(Math.Max(0, Math.Min(1, t)) * (Maximum - Minimum));
        }
        protected override void OnMouseDown(MouseEventArgs e) { drag = true; SetFromX(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFromX(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = false; base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            Theme.Str(g, Text, Font, Theme.Muted, new RectangleF(0, 0, Width * 0.7f, Theme.D(20)), StringAlignment.Near, StringAlignment.Center);
            Theme.Str(g, val + Suffix, Theme.Mono(9), Theme.Text, new RectangleF(Width * 0.5f, 0, Width * 0.5f, Theme.D(20)), StringAlignment.Far, StringAlignment.Center);
            float y = Height - Theme.D(14);
            var track = new RectangleF(Theme.D(9), y - Theme.D(3), Width - Theme.D(18), Theme.D(6));
            Theme.FillRound(g, Theme.Hover, track, Theme.D(3));
            float t = (val - Minimum) / (float)Math.Max(1, Maximum - Minimum);
            var fill = new RectangleF(track.X, track.Y, Math.Max(Theme.D(6), track.Width * t), track.Height);
            using (var b = Theme.Gradient(track, 255)) Theme.FillRound(g, b, fill, Theme.D(3));
            float tx = track.X + track.Width * t, ts = Theme.D(16);
            var thumb = new RectangleF(tx - ts / 2, y - ts / 2, ts, ts);
            Theme.GlowEllipse(g, thumb, Theme.Cyan, Theme.D(6), 70);
            using (var b = new SolidBrush(Theme.Text)) g.FillEllipse(b, thumb);
            using (var p = new Pen(Theme.Surface, 2)) g.DrawEllipse(p, thumb);
        }
    }

    class DarkCombo : ComboBox
    {
        public DarkCombo()
        {
            DrawMode = DrawMode.OwnerDrawFixed; DropDownStyle = ComboBoxStyle.DropDownList; FlatStyle = FlatStyle.Flat;
            BackColor = Theme.Surface2; ForeColor = Theme.Text; Font = Theme.UI(9.5f); ItemHeight = Theme.D(24);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.SetWindowTheme(Handle, "DarkMode_CFD", null); }

        // O ComboBox nativo desenha a borda e o botão da seta claros; repinta os dois por cima no tema escuro.
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x000F) return; // WM_PAINT
            using (var g = Graphics.FromHwnd(Handle))
            {
                Theme.Prep(g);
                int bw = Theme.D(26);
                var btn = new Rectangle(Width - bw - 1, 1, bw, Height - 2);
                using (var b = new SolidBrush(Theme.Surface2)) g.FillRectangle(b, btn);
                float cx = btn.X + btn.Width / 2f, cy = Height / 2f, s = Theme.D(4);
                using (var p = new Pen(Focused || DroppedDown ? Theme.Cyan : Theme.Muted, Theme.D(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(p, new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) });
                g.SmoothingMode = SmoothingMode.None;
                using (var p = new Pen(Focused || DroppedDown ? Theme.Violet : Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0, edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            using (var b = new SolidBrush(sel && !edit ? Theme.Hover : Theme.Surface2)) e.Graphics.FillRectangle(b, e.Bounds);
            var o = Items[e.Index] as KeyOpt;
            bool none = o != null && o.Key == Keys.None;
            Color c = none ? Theme.Muted : sel && !edit ? Theme.Cyan : Theme.Text;
            var r = new Rectangle(e.Bounds.X + Theme.D(6), e.Bounds.Y, e.Bounds.Width - Theme.D(6), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, Items[e.Index].ToString(), Font, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    class Led : Smooth
    {
        bool on;
        public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }
        public Led() { Size = new Size(Theme.D(22), Theme.D(22)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            float s = Theme.D(9);
            var r = new RectangleF((Width - s) / 2, (Height - s) / 2, s, s);
            if (on) { Theme.GlowEllipse(g, r, Theme.Green, Theme.D(6), 110); using (var b = new SolidBrush(Theme.Green)) g.FillEllipse(b, r); }
            else using (var b = new SolidBrush(Theme.Hover)) g.FillEllipse(b, r);
        }
    }

    class SlotSelector : Smooth
    {
        public int Selected;
        public readonly bool[] Conn = new bool[4];
        public event EventHandler SelectedChanged;
        int PillW { get { return Theme.D(50); } }
        int Gap { get { return Theme.D(6); } }
        public SlotSelector() { Size = new Size(PillW * 4 + Gap * 3, Theme.D(32)); Cursor = Cursors.Hand; }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = Math.Min(3, e.X / (PillW + Gap));
            if (i != Selected) { Selected = i; Invalidate(); if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty); }
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            for (int i = 0; i < 4; i++)
            {
                var r = new RectangleF(i * (PillW + Gap) + 0.5f, 0.5f, PillW - 1, Height - 1.5f);
                bool sel = i == Selected;
                Theme.FillRound(g, sel ? Theme.Hover : Theme.Surface, r, Theme.D(6));
                Theme.StrokeRound(g, sel ? Theme.Muted : Theme.Border, r, Theme.D(6), 1);
                Theme.Str(g, "P" + (i + 1), Theme.Head(9.5f), sel ? Theme.Text : Theme.Muted, new RectangleF(r.X + Theme.D(8), r.Y, r.Width, r.Height), StringAlignment.Near, StringAlignment.Center);
                float d = Theme.D(7);
                var dot = new RectangleF(r.Right - Theme.D(15), r.Y + (r.Height - d) / 2, d, d);
                if (Conn[i]) { Theme.GlowEllipse(g, dot, Theme.Green, Theme.D(4), 120); using (var b = new SolidBrush(Theme.Green)) g.FillEllipse(b, dot); }
                else using (var b = new SolidBrush(Theme.Border)) g.FillEllipse(b, dot);
            }
        }
    }

    class NavTab : Smooth
    {
        public bool Active;
        bool hover;
        public NavTab(string text) { Text = text; Font = Theme.Head(10.5f); Cursor = Cursors.Hand; Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.D(28), Theme.D(68)); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            Theme.Str(g, Text, Font, Active ? Theme.Text : hover ? Color.FromArgb(200, 205, 222) : Theme.Muted, new RectangleF(0, 0, Width, Height), StringAlignment.Center, StringAlignment.Center);
            if (Active)
            {
                var bar = new RectangleF(Theme.D(14), Height - Theme.D(2), Width - Theme.D(28), Theme.D(2));
                Theme.Glow(g, bar, Theme.D(2), Theme.Cyan, Theme.D(5), 70);
                using (var b = Theme.Gradient(bar, 255)) Theme.FillRound(g, b, bar, Theme.D(2));
            }
        }
    }

    class NavBar : Panel
    {
        public readonly List<NavTab> Tabs = new List<NavTab>();
        public readonly SlotSelector Slots = new SlotSelector();
        public string Status = "Procurando controles...";
        public int ConnCount;
        public event EventHandler<int> TabChanged;

        public NavBar(params string[] tabs)
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Surface;
            Height = Theme.D(68);
            Dock = DockStyle.Top;
            for (int i = 0; i < tabs.Length; i++)
            {
                var t = new NavTab(tabs[i]) { Active = i == 0 };
                int idx = i;
                t.Click += (s, e) => Select(idx);
                Tabs.Add(t); Controls.Add(t);
            }
            Controls.Add(Slots);
        }

        public void Select(int idx)
        {
            for (int i = 0; i < Tabs.Count; i++) { Tabs[i].Active = i == idx; Tabs[i].Invalidate(); }
            if (TabChanged != null) TabChanged(this, idx);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int x = Theme.D(270);
            foreach (var t in Tabs) { t.Location = new Point(x, 0); t.Height = Height; x += t.Width; }
            Slots.Location = new Point(Width - Slots.Width - Theme.D(20), (Height - Slots.Height) / 2);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prep(g);
            g.Clear(Theme.Surface);
            using (var b = new SolidBrush(Theme.Border)) g.FillRectangle(b, 0, Height - 1, Width, 1);

            float ls = Theme.D(34);
            var logo = new RectangleF(Theme.D(20), (Height - ls) / 2, ls, ls);
            Theme.FillRound(g, Theme.Surface2, logo, Theme.D(7));
            Theme.StrokeRound(g, Theme.Border, logo, Theme.D(7), 1);
            DrawLogoGlyph(g, logo);

            var f = Theme.Head(13f);
            var size1 = g.MeasureString("Gamepad", f);
            float tx = logo.Right + Theme.D(12), ty = (Height - size1.Height) / 2;
            using (var b = new SolidBrush(Theme.Text)) g.DrawString("Gamepad", f, b, tx, ty);
            using (var b = new SolidBrush(Theme.Muted)) g.DrawString("Doctor", Theme.UI(13f), b, tx + size1.Width - Theme.D(4), ty);

            // Chip de status à esquerda do seletor de slot.
            var sf = Theme.UISemi(9f);
            float sw = g.MeasureString(Status, sf).Width + Theme.D(36);
            var chip = new RectangleF(Slots.Left - sw - Theme.D(14), (Height - Theme.D(30)) / 2, sw, Theme.D(30));
            Color sc = ConnCount > 0 ? Theme.Green : Theme.Muted;
            Theme.FillRound(g, Theme.Surface2, chip, Theme.D(6));
            Theme.StrokeRound(g, Theme.Border, chip, Theme.D(6), 1);
            float d = Theme.D(7);
            var dot = new RectangleF(chip.X + Theme.D(13), chip.Y + (chip.Height - d) / 2, d, d);
            Theme.GlowEllipse(g, dot, sc, Theme.D(4), 120);
            using (var b = new SolidBrush(sc)) g.FillEllipse(b, dot);
            Theme.Str(g, Status, sf, Theme.Text, new RectangleF(chip.X + Theme.D(26), chip.Y, chip.Width - Theme.D(30), chip.Height), StringAlignment.Near, StringAlignment.Center);
        }

        public static void DrawLogoGlyph(Graphics g, RectangleF logo)
        {
            // Mini controle estilizado: corpo + direcional + dois botões.
            float u = logo.Width / 38f;
            var body = new RectangleF(logo.X + 7 * u, logo.Y + 13 * u, 24 * u, 13 * u);
            using (var b = new SolidBrush(Theme.Text)) Theme.FillRound(g, b, body, 6.5f * u);
            using (var b = new SolidBrush(Theme.Surface2))
            {
                g.FillRectangle(b, logo.X + 11 * u, logo.Y + 18.5f * u, 6 * u, 2 * u);
                g.FillRectangle(b, logo.X + 13 * u, logo.Y + 16.5f * u, 2 * u, 6 * u);
                g.FillEllipse(b, logo.X + 22 * u, logo.Y + 16 * u, 3 * u, 3 * u);
                g.FillEllipse(b, logo.X + 25 * u, logo.Y + 19.5f * u, 3 * u, 3 * u);
            }
        }
    }

    class StatList : Smooth
    {
        public List<KeyValuePair<string, string>> Rows = new List<KeyValuePair<string, string>>();
        public StatList() { Font = Theme.UI(9.5f); }
        public void SetRows(List<KeyValuePair<string, string>> rows)
        {
            if (rows.SequenceEqual(Rows)) return;
            Rows = rows; Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            float rh = Theme.D(27);
            for (int i = 0; i < Rows.Count; i++)
            {
                float y = i * rh;
                Theme.Str(g, Rows[i].Key, Font, Theme.Muted, new RectangleF(0, y, Width * 0.45f, rh), StringAlignment.Near, StringAlignment.Center);
                Color vc = Rows[i].Value.StartsWith("●") ? Theme.Green : Rows[i].Value.StartsWith("○") ? Theme.Amber : Theme.Text;
                Theme.Str(g, Rows[i].Value, Theme.UISemi(9.5f), vc, new RectangleF(Width * 0.35f, y, Width * 0.65f, rh), StringAlignment.Far, StringAlignment.Center);
                if (i < Rows.Count - 1) using (var p = new Pen(Color.FromArgb(120, Theme.Border))) g.DrawLine(p, 0, y + rh, Width, y + rh);
            }
        }
    }

    class DriftView : Smooth
    {
        public double L = -1, R = -1, Progress;
        public bool Measuring;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            if (Measuring)
            {
                Theme.Str(g, "Medindo… não toque nos analógicos", Theme.UISemi(9.5f), Theme.Text, new RectangleF(0, 0, Width, Theme.D(30)), StringAlignment.Near, StringAlignment.Center);
                var track = new RectangleF(0, Theme.D(40), Width - 1, Theme.D(8));
                Theme.FillRound(g, Theme.Hover, track, Theme.D(4));
                using (var b = Theme.Gradient(track, 255)) Theme.FillRound(g, b, new RectangleF(track.X, track.Y, Math.Max(Theme.D(8), track.Width * (float)Progress), track.Height), Theme.D(4));
                return;
            }
            if (L < 0)
            {
                TextRenderer.DrawText(g, "Solte os analógicos e clique em Testar drift: mede o quanto eles se mexem sozinhos parados.", Theme.UI(9), new Rectangle(0, Theme.D(4), Width, Theme.D(60)), Theme.Muted, Theme.Surface, TextFormatFlags.WordBreak);
                return;
            }
            Bar(g, 0, "Esquerdo", L, Pad.DeadL);
            Bar(g, Theme.D(46), "Direito", R, Pad.DeadR);
        }

        void Bar(Graphics g, float y, string name, double v, int dead)
        {
            double pct = v / 32767 * 100;
            bool bad = v > dead;
            Color c = bad ? Theme.Red : Theme.Green;
            Theme.Str(g, name, Theme.UI(9), Theme.Muted, new RectangleF(0, y, Width / 2f, Theme.D(20)), StringAlignment.Near, StringAlignment.Center);
            Theme.Str(g, string.Format("{0:0.0}%  {1}", pct, bad ? "DRIFT" : "OK"), Theme.Mono(9), c, new RectangleF(Width / 2f, y, Width / 2f, Theme.D(20)), StringAlignment.Far, StringAlignment.Center);
            // Escala da barra: 0 a 50% de deflexão; a linha âmbar marca a zona morta padrão.
            var track = new RectangleF(0, y + Theme.D(24), Width - 1, Theme.D(8));
            Theme.FillRound(g, Theme.Hover, track, Theme.D(4));
            float t = (float)Math.Min(1, pct / 50);
            using (var b = new SolidBrush(c)) Theme.FillRound(g, b, new RectangleF(track.X, track.Y, Math.Max(Theme.D(8), track.Width * t), track.Height), Theme.D(4));
            float dx = track.X + track.Width * (float)(dead / 32767.0 * 100 / 50);
            using (var p = new Pen(Theme.Muted, Theme.D(2))) g.DrawLine(p, dx, track.Y - Theme.D(3), dx, track.Bottom + Theme.D(3));
        }
    }

    class ChipGrid : Smooth
    {
        public HashSet<string> Tested;
        public Func<string, bool> IsActive;
        const int Cols = 4;
        public int NeededHeight(int width) { int rows = (Pad.Inputs.Length + Cols - 1) / Cols; return rows * (Theme.D(30) + Theme.D(7)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            float gap = Theme.D(7), h = Theme.D(30), w = (Width - gap * (Cols - 1)) / Cols;
            for (int i = 0; i < Pad.Inputs.Length; i++)
            {
                string n = Pad.Inputs[i];
                var r = new RectangleF((i % Cols) * (w + gap) + 0.5f, (i / Cols) * (h + gap) + 0.5f, w - 1, h - 1);
                bool active = IsActive != null && IsActive(n), done = Tested != null && Tested.Contains(n);
                if (active)
                {
                    Theme.Glow(g, r, Theme.D(8), Theme.Cyan, Theme.D(5), 70);
                    using (var b = Theme.Gradient(r, 255)) Theme.FillRound(g, b, r, Theme.D(8));
                    Theme.Str(g, n, Theme.UISemi(8.5f), Theme.OnAccent, r, StringAlignment.Center, StringAlignment.Center);
                }
                else if (done)
                {
                    Theme.FillRound(g, Theme.Surface2, r, Theme.D(6));
                    Theme.StrokeRound(g, Color.FromArgb(120, Theme.Green), r, Theme.D(6), 1);
                    Theme.Str(g, n, Theme.UISemi(8.5f), Theme.Green, r, StringAlignment.Center, StringAlignment.Center);
                }
                else
                {
                    Theme.FillRound(g, Theme.Surface2, r, Theme.D(8));
                    Theme.StrokeRound(g, Theme.Border, r, Theme.D(8), 1);
                    Theme.Str(g, n, Theme.UI(8.5f), Theme.Muted, r, StringAlignment.Center, StringAlignment.Center);
                }
            }
        }
    }

    class DeviceCard : Smooth
    {
        public DevGroup Dev;
        public DeviceCard(DevGroup d) { Dev = d; Height = Theme.D(86); Margin = new Padding(0, 0, 0, Theme.D(8)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, Theme.Surface2, r, Theme.D(12));
            Theme.StrokeRound(g, Theme.Border, r, Theme.D(12), 1);

            Color accent = Dev.Err != 0 ? Theme.Red : Dev.Warn ? Theme.Amber : Theme.Muted;
            var badge = new RectangleF(Theme.D(14), (Height - Theme.D(50)) / 2, Theme.D(50), Theme.D(50));
            Theme.FillRound(g, Theme.Hover, badge, Theme.D(8));
            Theme.StrokeRound(g, Dev.Err != 0 || Dev.Warn ? Color.FromArgb(150, accent) : Theme.Border, badge, Theme.D(8), 1);
            string tag = Dev.Bus == "Bluetooth" ? "BT" : Dev.Bus == "USB" ? "USB" : "?";
            Theme.Str(g, tag, Theme.Head(10f), Dev.Err != 0 || Dev.Warn ? accent : Theme.Text, badge, StringAlignment.Center, StringAlignment.Center);

            float x = badge.Right + Theme.D(14);
            string status = Dev.Err == 0 ? "OK" : "ERRO " + Dev.Err;
            float cw = g.MeasureString(status, Theme.Head(8.5f)).Width + Theme.D(18);
            var chip = new RectangleF(Width - cw - Theme.D(14), Theme.D(14), cw, Theme.D(22));
            Color cc = Dev.Err == 0 ? Theme.Green : Theme.Red;
            Theme.FillRound(g, Color.FromArgb(32, cc), chip, Theme.D(11));
            Theme.Str(g, status, Theme.Head(8.5f), cc, chip, StringAlignment.Center, StringAlignment.Center);

            float tw = chip.X - x - Theme.D(10);
            Theme.Str(g, Dev.Name, Theme.Head(10.5f), Theme.Text, new RectangleF(x, Theme.D(10), tw, Theme.D(24)), StringAlignment.Near, StringAlignment.Center);
            Theme.Str(g, Dev.Vendor + "  ·  " + Dev.Key + "  ·  " + Dev.Bus, Theme.Mono(8.5f), Theme.Muted, new RectangleF(x, Theme.D(33), Width - x - Theme.D(14), Theme.D(20)), StringAlignment.Near, StringAlignment.Center);
            Theme.Str(g, Dev.Interp, Theme.UI(9f), Dev.Err != 0 ? Theme.Red : Dev.Warn ? Theme.Amber : Theme.Muted,
                new RectangleF(x, Theme.D(54), Width - x - Theme.D(14), Theme.D(22)), StringAlignment.Near, StringAlignment.Center);
        }
    }

    class TipList : Smooth
    {
        List<string> tips = new List<string>();
        public TipList() { Font = Theme.UI(9.5f); }

        public void SetTips(List<string> t)
        {
            if (t.SequenceEqual(tips)) return;
            tips = t; Relayout(); Invalidate();
        }

        static Color Sev(char c) { return c == '✖' ? Theme.Red : c == '⚠' ? Theme.Amber : c == '✔' ? Theme.Green : Theme.Cyan; }
        static string Glyph(char c) { return c == '✖' ? "×" : c == '⚠' ? "!" : c == '✔' ? "✓" : "i"; }

        int TextWidth { get { return Math.Max(50, Width - Theme.D(66)); } }
        int ItemH(string body)
        {
            var sz = TextRenderer.MeasureText(body, Font, new Size(TextWidth, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            return Math.Max(Theme.D(50), sz.Height + Theme.D(24));
        }

        void Relayout()
        {
            int h = 0;
            foreach (var t in tips) h += ItemH(t.Substring(1).Trim()) + Theme.D(10);
            h = Math.Max(h, Theme.D(40));
            if (Height != h) Height = h;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            int y = 0;
            foreach (var t in tips)
            {
                char sev = t[0];
                string body = t.Substring(1).Trim();
                int h = ItemH(body);
                Color c = Sev(sev);
                var r = new RectangleF(0.5f, y + 0.5f, Width - 1.5f, h - 1);
                Theme.FillRound(g, Theme.Surface2, r, Theme.D(8));
                Theme.StrokeRound(g, Theme.Border, r, Theme.D(8), 1);
                var ic = new RectangleF(Theme.D(14), y + Theme.D(13), Theme.D(26), Theme.D(26));
                Theme.GlowEllipse(g, ic, c, Theme.D(4), 50);
                using (var p = new Pen(c, 1.4f)) g.DrawEllipse(p, ic);
                Theme.Str(g, Glyph(sev), Theme.Get("Segoe UI Symbol", 10.5f, FontStyle.Bold, GraphicsUnit.Point), c, ic, StringAlignment.Center, StringAlignment.Center);
                TextRenderer.DrawText(g, body, Font, new Rectangle(Theme.D(52), y + Theme.D(12), TextWidth, h - Theme.D(18)), Theme.Text, Theme.Surface2, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                y += h + Theme.D(10);
            }
        }
    }

    class LogList : ListBox
    {
        public LogList()
        {
            DrawMode = DrawMode.OwnerDrawFixed; BorderStyle = BorderStyle.None; IntegralHeight = false;
            BackColor = Theme.Surface; ForeColor = Theme.Text; Font = Theme.UI(9f); ItemHeight = Theme.D(26);
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            Theme.Prep(g);
            using (var b = new SolidBrush(Theme.Surface)) g.FillRectangle(b, e.Bounds);
            string s = Items[e.Index].ToString();
            string time = s.Length > 8 ? s.Substring(0, 8) : s, msg = s.Length > 10 ? s.Substring(10) : "";
            Color c = msg.StartsWith("+") || msg.Contains("conectou no") ? Theme.Green
                    : msg.StartsWith("-") || msg.Contains("DESCONECTOU") ? Theme.Red
                    : Theme.Muted;
            var b2 = e.Bounds;
            TextRenderer.DrawText(g, time, Theme.Mono(8.5f), new Rectangle(b2.X + Theme.D(2), b2.Y, Theme.D(70), b2.Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            float d = Theme.D(7);
            using (var br = new SolidBrush(c)) g.FillEllipse(br, b2.X + Theme.D(76), b2.Y + (b2.Height - d) / 2, d, d);
            TextRenderer.DrawText(g, msg, Font, new Rectangle(b2.X + Theme.D(92), b2.Y, b2.Width - Theme.D(94), b2.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    // ===================== Visualização do controle =====================
    class ControllerView : Smooth
    {
        public Native.XGamepad State;
        public bool Connected;
        Bitmap backdrop;

        static readonly Color KeyIdle = Color.FromArgb(50, 50, 56);

        bool On(string n) { return Connected && Pad.Active(n, State); }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (backdrop != null) { backdrop.Dispose(); backdrop = null; } }

        Bitmap Backdrop()
        {
            if (backdrop != null || Width < 2 || Height < 2) return backdrop;
            backdrop = new Bitmap(Width, Height);
            using (var g = Graphics.FromImage(backdrop))
            {
                Theme.Prep(g);
                g.Clear(Theme.Surface);
            }
            return backdrop;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            float rad = Theme.D(8);
            var client = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var clip = Theme.Round(client, rad))
            {
                g.SetClip(clip);
                var bd = Backdrop();
                if (bd != null) g.DrawImageUnscaled(bd, 0, 0);
                var saved = g.Save();
                float sc = Math.Min(Width / 660f, Height / 490f);
                g.TranslateTransform((Width - 640 * sc) / 2, (Height - 470 * sc) / 2);
                g.ScaleTransform(sc, sc);
                DrawPad(g);
                g.Restore(saved);
                if (!Connected) DrawWaiting(g);
                g.ResetClip();
            }
            Theme.StrokeRound(g, Theme.Border, client, rad, 1);
            Theme.Str(g, Connected ? "Ao vivo" : "Sem sinal", Theme.UI(9f), Connected ? Theme.Green : Theme.Muted, new RectangleF(Theme.D(34), Theme.D(14), Theme.D(100), Theme.D(20)), StringAlignment.Near, StringAlignment.Center);
            var dot = new RectangleF(Theme.D(18), Theme.D(20), Theme.D(8), Theme.D(8));
            using (var b = new SolidBrush(Connected ? Theme.Green : Theme.Muted)) g.FillEllipse(b, dot);
        }

        static readonly Color Line = Color.FromArgb(104, 104, 114);
        static readonly Color LineSoft = Color.FromArgb(68, 68, 76);
        public int SlotIndex;

        // Silhueta em Bézier: metade direita desenhada à mão e espelhada, formando um contorno único e contínuo.
        static GraphicsPath BodyPath()
        {
            var right = new[] {
                new PointF(320, 96),
                new PointF(372, 96), new PointF(418, 80), new PointF(466, 80),     // topo
                new PointF(526, 80), new PointF(566, 98), new PointF(582, 138),    // ombro
                new PointF(604, 196), new PointF(624, 300), new PointF(614, 345),  // lateral
                new PointF(606, 382), new PointF(560, 394), new PointF(534, 368),  // ponta da empunhadura
                new PointF(512, 346), new PointF(494, 316), new PointF(468, 306),  // lado interno
                new PointF(440, 296), new PointF(380, 294), new PointF(320, 294) }; // arco inferior
            var left = right.Reverse().Select(p => new PointF(640 - p.X, p.Y)).Skip(1);
            var path = new GraphicsPath();
            path.AddBeziers(right.Concat(left).ToArray());
            path.CloseFigure();
            return path;
        }

        void DrawPad(Graphics g)
        {
            DrawTrigger(g, new RectangleF(156, 24, 128, 22), State.LT, "LT");
            DrawTrigger(g, new RectangleF(356, 24, 128, 22), State.RT, "RT");
            DrawBumper(g, new RectangleF(152, 62, 136, 36), On("LB"), "LB");
            DrawBumper(g, new RectangleF(352, 62, 136, 36), On("RB"), "RB");

            using (var body = BodyPath())
            {
                using (var b = new SolidBrush(Theme.Surface2)) g.FillPath(b, body);
                using (var p = new Pen(Line, 1.8f) { LineJoin = LineJoin.Round }) g.DrawPath(p, body);
            }

            DrawStick(g, 196, 166, State.LX, State.LY, Pad.DeadL, On("LS"));
            DrawStick(g, 386, 240, State.RX, State.RY, Pad.DeadR, On("RS"));
            DrawDpad(g, 254, 240);

            DrawFace(g, 444, 134, "Y");
            DrawFace(g, 444, 198, "A");
            DrawFace(g, 412, 166, "X");
            DrawFace(g, 476, 166, "B");

            // Back: quadrado arredondado; Start: círculo com "play"; Home ao centro.
            var back = new RectangleF(282, 160, 16, 16);
            Theme.FillRound(g, On("Back") ? Theme.Accent : KeyIdle, back, 4);
            Theme.StrokeRound(g, Line, back, 4, 1.2f);
            var start = new RectangleF(342, 160, 17, 17);
            using (var b = new SolidBrush(On("Start") ? Theme.Accent : KeyIdle)) g.FillEllipse(b, start);
            using (var p = new Pen(Line, 1.2f)) g.DrawEllipse(p, start);
            using (var b = new SolidBrush(On("Start") ? Theme.OnAccent : Theme.Muted))
                g.FillPolygon(b, new[] { new PointF(348.5f, 164.5f), new PointF(348.5f, 172.5f), new PointF(355, 168.5f) });
            Label(g, "Back", 290, 190, 10, Theme.Muted);
            Label(g, "Start", 350.5f, 190, 10, Theme.Muted);

            var home = new RectangleF(304, 112, 32, 32);
            using (var b = new SolidBrush(On("Guide") ? Theme.Accent : KeyIdle)) g.FillEllipse(b, home);
            using (var p = new Pen(Line, 1.4f)) g.DrawEllipse(p, home);
            using (var p = new Pen(On("Guide") ? Theme.OnAccent : Theme.Muted, 1.4f)) g.DrawEllipse(p, 314, 122, 12, 12);

            // LEDs de jogador: acende o do slot exibido.
            for (int i = 0; i < 4; i++)
            {
                bool lit = Connected && i == SlotIndex;
                using (var b = new SolidBrush(lit ? Theme.Text : LineSoft)) g.FillEllipse(b, 301 + i * 12, 264, 5, 5);
            }

            DrawReadout(g);
        }

        void Label(Graphics g, string s, float cx, float cy, float px, Color c)
        {
            var f = Theme.Px("Segoe UI", px, FontStyle.Regular);
            var sz = g.MeasureString(s, f);
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, cx - sz.Width / 2, cy - sz.Height / 2);
        }

        void DrawBumper(Graphics g, RectangleF r, bool on, string label)
        {
            // Fica atrás do corpo: só a borda superior aparece, como nos controles reais.
            Theme.FillRound(g, on ? Theme.Accent : KeyIdle, r, 14);
            Theme.StrokeRound(g, Line, r, 14, 1.4f);
            Label(g, label, r.X + r.Width / 2, r.Y + 10, 11, on ? Theme.OnAccent : Theme.Muted);
        }

        void DrawTrigger(Graphics g, RectangleF r, byte v, string label)
        {
            Theme.FillRound(g, KeyIdle, r, 11);
            if (Connected && v > 0)
                Theme.FillRound(g, Theme.Accent, new RectangleF(r.X, r.Y, Math.Max(22, r.Width * v / 255f), r.Height), 11);
            Theme.StrokeRound(g, Line, r, 11, 1.2f);
            bool over = Connected && v > 255 * 0.55;
            Label(g, label + "  " + (Connected ? (v * 100 / 255) + "%" : "–"), r.X + r.Width / 2, r.Y + r.Height / 2, 11, over ? Theme.OnAccent : Theme.Muted);
        }

        void DrawStick(Graphics g, float cx, float cy, short x, short y, int dead, bool pressed)
        {
            // Poço com anel duplo; o capuz se desloca dentro do curso disponível.
            float r = 44, inner = 37, capR = 24, travel = r - capR - 2;
            using (var b = new SolidBrush(Theme.Surface)) g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
            using (var p = new Pen(Line, 1.4f)) g.DrawEllipse(p, cx - r, cy - r, r * 2, r * 2);
            using (var p = new Pen(LineSoft, 1f)) g.DrawEllipse(p, cx - inner, cy - inner, inner * 2, inner * 2);
            float dz = capR + travel * dead / 32767f;
            using (var p = new Pen(Color.FromArgb(80, Theme.Muted), 1) { DashStyle = DashStyle.Dot }) g.DrawEllipse(p, cx - dz, cy - dz, dz * 2, dz * 2);

            float px = cx + (Connected ? x : 0) / 32767f * travel, py = cy - (Connected ? y : 0) / 32767f * travel;
            bool moved = Connected && Math.Sqrt((double)x * x + (double)y * y) > dead;
            var cap = new RectangleF(px - capR, py - capR, capR * 2, capR * 2);
            using (var b = new SolidBrush(pressed ? Theme.Accent : KeyIdle)) g.FillEllipse(b, cap);
            using (var p = new Pen(moved || pressed ? Theme.Accent : Line, 1.6f)) g.DrawEllipse(p, cap);
            using (var p = new Pen(pressed ? Color.FromArgb(120, Theme.OnAccent) : LineSoft, 1f)) g.DrawEllipse(p, px - 16, py - 16, 32, 32);
        }

        void DrawDpad(Graphics g, float cx, float cy)
        {
            float w = 26, l = 38, rad = 6;
            var v = new RectangleF(cx - w / 2, cy - l, w, l * 2);
            var h = new RectangleF(cx - l, cy - w / 2, l * 2, w);
            // Contorno largo e preenchimento por cima: a cruz vira uma forma só, sem linhas internas.
            Theme.StrokeRound(g, Line, v, rad, 2.8f);
            Theme.StrokeRound(g, Line, h, rad, 2.8f);
            Theme.FillRound(g, KeyIdle, v, rad);
            Theme.FillRound(g, KeyIdle, h, rad);

            float arm = l - w / 2;
            var arms = new[] {
                new { N = "Cima", R = new RectangleF(cx - w / 2, cy - l, w, arm), A = 0f },
                new { N = "Baixo", R = new RectangleF(cx - w / 2, cy + w / 2, w, arm), A = 180f },
                new { N = "Esquerda", R = new RectangleF(cx - l, cy - w / 2, arm, w), A = 270f },
                new { N = "Direita", R = new RectangleF(cx + w / 2, cy - w / 2, arm, w), A = 90f } };
            foreach (var a in arms)
            {
                bool on = On(a.N);
                if (on) Theme.FillRound(g, Theme.Accent, a.R, rad - 2);
                // Seta pequena e vazada, apontando para fora.
                float ax = a.R.X + a.R.Width / 2, ay = a.R.Y + a.R.Height / 2, s = 4.5f;
                var tri = new[] { new PointF(0, -s), new PointF(s, s * 0.8f), new PointF(-s, s * 0.8f) };
                double rot = a.A * Math.PI / 180;
                var pts = tri.Select(p => new PointF(ax + (float)(p.X * Math.Cos(rot) - p.Y * Math.Sin(rot)), ay + (float)(p.X * Math.Sin(rot) + p.Y * Math.Cos(rot)))).ToArray();
                using (var p = new Pen(on ? Theme.OnAccent : Theme.Muted, 1.2f) { LineJoin = LineJoin.Round }) g.DrawPolygon(p, pts);
            }
        }

        void DrawFace(Graphics g, float cx, float cy, string n)
        {
            bool on = On(n);
            using (var b = new SolidBrush(on ? Theme.Accent : KeyIdle)) g.FillEllipse(b, cx - 16, cy - 16, 32, 32);
            using (var p = new Pen(Line, 1.4f)) g.DrawEllipse(p, cx - 16, cy - 16, 32, 32);
            using (var p = new Pen(on ? Color.FromArgb(120, Theme.OnAccent) : LineSoft, 1f)) g.DrawEllipse(p, cx - 12.5f, cy - 12.5f, 25, 25);
            Label(g, n, cx, cy, 14, on ? Theme.OnAccent : Theme.Text);
        }

        void DrawReadout(Graphics g)
        {
            if (!Connected) return;
            string[] labels = { "LX", "LY", "RX", "RY" };
            short[] vals = { State.LX, State.LY, State.RX, State.RY };
            float w = 104, gap = 10, x0 = 320 - (w * 4 + gap * 3) / 2;
            for (int i = 0; i < 4; i++)
            {
                var r = new RectangleF(x0 + i * (w + gap), 412, w, 24);
                Theme.FillRound(g, Theme.Surface2, r, 6);
                Theme.StrokeRound(g, Theme.Border, r, 6, 1);
                Label(g, labels[i], r.X + 16, r.Y + 12, 10, Theme.Muted);
                var f = Theme.Px(Theme.MonoFamily, 12, FontStyle.Regular);
                Theme.Str(g, vals[i].ToString(), f, Theme.Text, new RectangleF(r.X + 26, r.Y, r.Width - 34, r.Height), StringAlignment.Far, StringAlignment.Center);
            }

            var pressed = Pad.Inputs.Where(n => Pad.Active(n, State)).ToList();
            var cf = Theme.Px(Theme.Display, 11, FontStyle.Bold);
            if (pressed.Count == 0) { Label(g, "Nenhum botão pressionado", 320, 456, 12, Theme.Muted); return; }
            var widths = pressed.Select(p => g.MeasureString(p, cf).Width + 18).ToList();
            float total = widths.Sum() + 6 * (pressed.Count - 1), cx = 320 - total / 2;
            for (int i = 0; i < pressed.Count; i++)
            {
                var r = new RectangleF(cx, 445, widths[i], 22);
                Theme.FillRound(g, Theme.Accent, r, 6);
                Theme.Str(g, pressed[i], cf, Theme.OnAccent, r, StringAlignment.Center, StringAlignment.Center);
                cx += widths[i] + 6;
            }
        }

        void DrawWaiting(Graphics g)
        {
            using (var b = new SolidBrush(Color.FromArgb(215, Theme.Surface))) g.FillRectangle(b, 0, 0, Width, Height);
            float cx = Width / 2f, cy = Height / 2f - Theme.D(30);
            float ls = Theme.D(52);
            var logo = new RectangleF(cx - ls / 2, cy - ls / 2, ls, ls);
            Theme.FillRound(g, Theme.Surface2, logo, Theme.D(10));
            Theme.StrokeRound(g, Theme.Border, logo, Theme.D(10), 1);
            NavBar.DrawLogoGlyph(g, logo);
            Theme.Str(g, "Aguardando controle", Theme.Head(15f), Theme.Text, new RectangleF(0, cy + Theme.D(80), Width, Theme.D(34)), StringAlignment.Center, StringAlignment.Center);
            Theme.Str(g, "Conecte pelo cabo ou ligue o controle no dongle  ·  veja a aba Diagnóstico", Theme.UI(9.5f), Theme.Muted, new RectangleF(0, cy + Theme.D(114), Width, Theme.D(24)), StringAlignment.Center, StringAlignment.Center);
        }
    }

    class KeyOpt
    {
        public Keys Key; public string Label;
        public KeyOpt(Keys k, string l) { Key = k; Label = l; }
        public override string ToString() { return Label; }
    }

    // ===================== Janela principal =====================
    class MainForm : Form
    {
        static int D(float px) { return Theme.D(px); }

        NavBar nav;
        readonly List<Control> pages = new List<Control>();
        ControllerView view;
        StatList stats;
        Slider slVibL, slVibR;
        Toggle tgVib;
        DriftView drift;
        ChipGrid chips;
        Card testCard;
        readonly HashSet<string> tested = new HashSet<string>();

        FlowLayoutPanel devFlow;
        TipList tipList;
        LogList lstLog;
        Toggle tgAllUsb;

        Toggle tgRemap, tgMouse;
        Slider slSens;
        readonly Dictionary<string, DarkCombo> remapBoxes = new Dictionary<string, DarkCombo>();
        readonly Dictionary<string, Led> remapLeds = new Dictionary<string, Led>();
        readonly HashSet<string> remapDown = new HashSet<string>();
        double accX, accY;

        System.Windows.Forms.Timer timer, scanDebounce;
        int slot;
        Native.XState state;
        bool connected;
        uint lastPacket;
        int idleTicks, tickCount;
        readonly bool[] slotConn = new bool[4];
        readonly int[] drops = new int[4];
        DateTime nextOtherPoll, nextInfo;

        DateTime driftStart, driftUntil = DateTime.MinValue;
        bool driftRunning;
        double driftMaxL, driftMaxR;
        string driftResult;
        bool driftBad;

        List<DevGroup> devices = new List<DevGroup>();
        HashSet<string> lastKeys;
        Dictionary<string, string> lastControllerLabels = new Dictionary<string, string>();
        volatile bool scanning;
        bool scanPending;

        static readonly bool demo = Environment.GetCommandLineArgs().Contains("--demo");
        static readonly string ProfilePath = Path.Combine(Application.StartupPath, "perfil.txt");

        public MainForm()
        {
            Text = "Gamepad Doctor";
            Font = Theme.UI(9.5f);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Size = new Size(D(1180), D(780));
            MinimumSize = new Size(D(980), D(640));
            StartPosition = FormStartPosition.CenterScreen;
            Icon = MakeIcon();

            nav = new NavBar("Visualizar", "Diagnóstico", "Remapear");
            nav.TabChanged += (s, i) => ShowPage(i);
            nav.Slots.SelectedChanged += (s, e) => { StopVibration(); ReleaseAll(); slot = nav.Slots.Selected; nextInfo = DateTime.MinValue; };

            var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(D(14)) };
            pages.Add(BuildVisualPage());
            pages.Add(BuildDiagPage());
            pages.Add(BuildRemapPage());
            foreach (var p in pages) { p.Dock = DockStyle.Fill; content.Controls.Add(p); }
            Controls.Add(content);
            Controls.Add(nav);

            // --tab N abre direto numa aba (0 = Visualizar, 1 = Diagnóstico, 2 = Remapear).
            var args = Environment.GetCommandLineArgs();
            int ti = Array.IndexOf(args, "--tab"), tn;
            nav.Select(ti > 0 && ti + 1 < args.Length && int.TryParse(args[ti + 1], out tn) && tn >= 0 && tn < pages.Count ? tn : 0);

            timer = new System.Windows.Forms.Timer { Interval = 10 };
            timer.Tick += (s, e) => Tick();
            scanDebounce = new System.Windows.Forms.Timer { Interval = 900 };
            scanDebounce.Tick += (s, e) => { scanDebounce.Stop(); ScanAsync(); };

            Load += (s, e) => { Theme.DarkTree(this); LoadProfile(false); ScanAsync(); timer.Start(); };
            FormClosing += (s, e) => { timer.Stop(); ReleaseAll(); StopVibration(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1, cap = ColorTranslator.ToWin32(Theme.Surface), txt = ColorTranslator.ToWin32(Theme.Text), border = ColorTranslator.ToWin32(Theme.Border);
                Native.DwmSetWindowAttribute(Handle, 20, ref on, 4);     // título escuro
                Native.DwmSetWindowAttribute(Handle, 35, ref cap, 4);    // cor da barra (Win11)
                Native.DwmSetWindowAttribute(Handle, 36, ref txt, 4);    // cor do texto do título
                Native.DwmSetWindowAttribute(Handle, 34, ref border, 4); // cor da borda
            }
            catch { }
        }

        static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(64, 64))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Theme.Prep(g);
                    var r = new RectangleF(2, 2, 60, 60);
                    Theme.FillRound(g, Theme.Surface2, r, 12);
                    NavBar.DrawLogoGlyph(g, r);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        void ShowPage(int i)
        {
            for (int k = 0; k < pages.Count; k++) pages[k].Visible = k == i;
        }

        // ---------- Visualizar ----------
        Control BuildVisualPage()
        {
            var page = new Panel { BackColor = Theme.Bg };
            view = new ControllerView { Dock = DockStyle.Fill };
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = D(372), BackColor = Theme.Bg, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(D(8), 0, 0, 0) };
            int cw = D(340), inner = cw - D(32);

            var status = new Card("Status do controle") { Width = cw, Height = D(46 + 27 * 6 + 14), Margin = new Padding(0, 0, 0, D(12)) };
            stats = new StatList { Dock = DockStyle.Fill, BackColor = Theme.Surface };
            status.Controls.Add(stats);
            side.Controls.Add(status);

            var vibCard = new Card("Vibração") { Width = cw, Height = D(46 + 40 + 52 * 2 + 14), Margin = new Padding(0, 0, 0, D(12)) };
            var vf = Stack();
            tgVib = new Toggle("Vibrar agora");
            slVibL = new Slider("Motor esquerdo · forte", 50) { Width = inner, Margin = new Padding(0, 0, 0, D(4)) };
            slVibR = new Slider("Motor direito · leve", 50) { Width = inner };
            EventHandler vib = (s, e) => { if (tgVib.Checked) Native.Vibrate(slot, slVibL.Value / 100.0, slVibR.Value / 100.0); else StopVibration(); };
            tgVib.CheckedChanged += vib; slVibL.ValueChanged += vib; slVibR.ValueChanged += vib;
            vf.Controls.AddRange(new Control[] { tgVib, slVibL, slVibR });
            vibCard.Controls.Add(vf);
            side.Controls.Add(vibCard);

            var driftCard = new Card("Drift dos analógicos") { Width = cw, Height = D(46 + 44 + 96 + 14), Margin = new Padding(0, 0, 0, D(12)) };
            var df = Stack();
            var btnDrift = new FlatButton("Testar drift", true) { Width = inner };
            btnDrift.Click += (s, e) => { driftStart = DateTime.Now; driftUntil = driftStart.AddSeconds(3); driftRunning = true; driftMaxL = driftMaxR = 0; drift.Measuring = true; drift.Invalidate(); };
            drift = new DriftView { Width = inner, Height = D(90), BackColor = Theme.Surface };
            df.Controls.AddRange(new Control[] { btnDrift, drift });
            driftCard.Controls.Add(df);
            side.Controls.Add(driftCard);

            testCard = new Card("Teste de botões") { Width = cw, Badge = "0/" + Pad.Inputs.Length, Margin = new Padding(0, 0, 0, D(12)) };
            var tf = Stack();
            chips = new ChipGrid { Width = inner, Tested = tested, IsActive = n => connected && Pad.Active(n, state.Pad), BackColor = Theme.Surface };
            chips.Height = chips.NeededHeight(inner);
            var btnReset = new FlatButton("Zerar teste", false) { Width = inner, Margin = new Padding(0, D(6), 0, 0) };
            btnReset.Click += (s, e) => { tested.Clear(); UpdateTestBadge(); chips.Invalidate(); };
            tf.Controls.AddRange(new Control[] { chips, btnReset });
            testCard.Height = D(46 + 14 + 6 + 36) + chips.Height + D(4);
            testCard.Controls.Add(tf);
            side.Controls.Add(testCard);

            page.Controls.Add(view);
            page.Controls.Add(side);
            return page;
        }

        FlowLayoutPanel Stack()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Surface };
        }

        void UpdateTestBadge()
        {
            testCard.Badge = tested.Count + "/" + Pad.Inputs.Length + (tested.Count == Pad.Inputs.Length ? "  ✓ completo" : "");
            testCard.Invalidate();
        }

        // ---------- Diagnóstico ----------
        Control BuildDiagPage()
        {
            var table = new TableLayoutPanel { BackColor = Theme.Bg, ColumnCount = 2, RowCount = 3 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 44));

            var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(D(4), 0, 0, D(2)) };
            var btnScan = new FlatButton("Atualizar", true);
            btnScan.Click += (s, e) => ScanAsync();
            var btnCopy = new FlatButton("Copiar relatório", false);
            btnCopy.Click += (s, e) => { Clipboard.SetText(BuildReport()); Log("Relatório copiado para a área de transferência."); };
            var btnJoy = new FlatButton("Controladores de jogo", false);
            btnJoy.Click += (s, e) => StartProc("joy.cpl");
            var btnDev = new FlatButton("Gerenciador de dispositivos", false);
            btnDev.Click += (s, e) => StartProc("devmgmt.msc");
            tgAllUsb = new Toggle("Mostrar todos os USB/HID") { Margin = new Padding(D(10), D(1), 0, 0) };
            tgAllUsb.CheckedChanged += (s, e) => FillDeviceList();
            bar.Controls.AddRange(new Control[] { btnScan, btnCopy, btnJoy, btnDev, tgAllUsb });
            table.Controls.Add(bar, 0, 0);
            table.SetColumnSpan(bar, 2);

            var devCard = new Card("Dispositivos detectados") { Dock = DockStyle.Fill };
            devFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Surface };
            devFlow.Resize += (s, e) => FitDeviceCards();
            devCard.Controls.Add(devFlow);
            table.Controls.Add(devCard, 0, 1);

            var logCard = new Card("Histórico de conexões") { Dock = DockStyle.Fill };
            lstLog = new LogList { Dock = DockStyle.Fill };
            logCard.Controls.Add(lstLog);
            table.Controls.Add(logCard, 0, 2);

            var tipCard = new Card("Análise e soluções") { Dock = DockStyle.Fill };
            var tipScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Surface };
            tipList = new TipList { Dock = DockStyle.Top, BackColor = Theme.Surface };
            tipScroll.Controls.Add(tipList);
            tipCard.Controls.Add(tipScroll);
            table.Controls.Add(tipCard, 1, 1);
            table.SetRowSpan(tipCard, 2);
            return table;
        }

        void FitDeviceCards()
        {
            int w = devFlow.ClientSize.Width - D(2);
            foreach (Control c in devFlow.Controls) c.Width = w;
        }

        void StartProc(string f)
        {
            try { System.Diagnostics.Process.Start(f); }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
        }

        // ---------- Remapear ----------
        Control BuildRemapPage()
        {
            var page = new Panel { BackColor = Theme.Bg };

            var top = new Card("Remapeamento para teclado e mouse") { Dock = DockStyle.Top, Height = D(46 + 54 + 46 + 14) };
            var tf = Stack();
            var row = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Surface, WrapContents = false, Margin = new Padding(0) };
            tgRemap = new Toggle("Remapeamento ativo") { Font = Theme.UISemi(10f) };
            tgRemap.Width += D(10);
            tgRemap.CheckedChanged += (s, e) => { if (!tgRemap.Checked) ReleaseAll(); };
            tgMouse = new Toggle("Analógico direito move o mouse");
            slSens = new Slider("Sensibilidade do mouse", 10) { Minimum = 1, Maximum = 30, Suffix = "", Width = D(200), Margin = new Padding(0, D(-6), D(20), 0) };
            var btnSave = new FlatButton("Salvar perfil", true);
            btnSave.Click += (s, e) => SaveProfile();
            var btnLoad = new FlatButton("Recarregar", false);
            btnLoad.Click += (s, e) => LoadProfile(true);
            var btnClear = new FlatButton("Limpar tudo", false);
            btnClear.Click += (s, e) => { ReleaseAll(); foreach (var cb in remapBoxes.Values) cb.SelectedIndex = 0; };
            row.Controls.AddRange(new Control[] { tgRemap, tgMouse, slSens, btnSave, btnLoad, btnClear });
            var note = new Label
            {
                AutoSize = false, Width = D(1000), Height = D(40), ForeColor = Theme.Muted, BackColor = Theme.Surface, Font = Theme.UI(9f),
                Text = "Converte o controle em teclas/mouse para jogos sem suporte a controle. O controle continua visível para os jogos: " +
                       "em jogos com suporte nativo, deixe desligado para não duplicar comandos. Funciona com o Gamepad Doctor aberto."
            };
            tf.Controls.AddRange(new Control[] { row, note });
            tf.Resize += (s, e) => note.Width = tf.ClientSize.Width - D(4);
            top.Controls.Add(tf);

            var opts = BuildKeyOptions();
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 2, RowCount = 1 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            var buttons = Pad.Inputs.Take(13).ToArray();
            var dirs = Pad.Inputs.Skip(13).ToArray();
            grid.Controls.Add(MappingCard("Botões", buttons, opts), 0, 0);
            grid.Controls.Add(MappingCard("Direcionais e analógico", dirs, opts), 1, 0);

            page.Controls.Add(grid);
            page.Controls.Add(new Panel { Dock = DockStyle.Top, Height = D(8), BackColor = Theme.Bg });
            page.Controls.Add(top);
            return page;
        }

        Card MappingCard(string title, string[] inputs, object[] opts)
        {
            var card = new Card(title) { Dock = DockStyle.Fill };
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Surface };
            var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, BackColor = Theme.Surface };
            for (int i = 0; i < inputs.Length; i++)
            {
                string n = inputs[i];
                var led = new Led { BackColor = Theme.Surface, Margin = new Padding(0, D(5), D(6), 0) };
                var lbl = new Label { Text = n, Width = D(96), Height = D(32), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Text, BackColor = Theme.Surface, Font = Theme.Head(10f) };
                var cb = new DarkCombo { Width = D(220), Margin = new Padding(0, D(3), 0, D(3)) };
                cb.Items.AddRange(opts);
                cb.SelectedIndex = 0;
                string captured = n;
                cb.SelectedIndexChanged += (s, e) => { if (remapDown.Contains(captured)) remapDown.Remove(captured); };
                remapBoxes[n] = cb; remapLeds[n] = led;
                t.Controls.Add(led, 0, i); t.Controls.Add(lbl, 1, i); t.Controls.Add(cb, 2, i);
            }
            scroll.Controls.Add(t);
            card.Controls.Add(scroll);
            return card;
        }

        static object[] BuildKeyOptions()
        {
            var l = new List<KeyOpt> { new KeyOpt(Keys.None, "— nada —") };
            l.Add(new KeyOpt(Keys.LButton, "Mouse: botão esquerdo"));
            l.Add(new KeyOpt(Keys.RButton, "Mouse: botão direito"));
            l.Add(new KeyOpt(Keys.MButton, "Mouse: botão do meio"));
            l.Add(new KeyOpt(Keys.Space, "Espaço")); l.Add(new KeyOpt(Keys.Return, "Enter")); l.Add(new KeyOpt(Keys.Escape, "Esc"));
            l.Add(new KeyOpt(Keys.Tab, "Tab")); l.Add(new KeyOpt(Keys.Back, "Backspace"));
            l.Add(new KeyOpt(Keys.LShiftKey, "Shift")); l.Add(new KeyOpt(Keys.LControlKey, "Ctrl")); l.Add(new KeyOpt(Keys.LMenu, "Alt"));
            l.Add(new KeyOpt(Keys.Up, "Seta ↑")); l.Add(new KeyOpt(Keys.Down, "Seta ↓")); l.Add(new KeyOpt(Keys.Left, "Seta ←")); l.Add(new KeyOpt(Keys.Right, "Seta →"));
            for (char c = 'A'; c <= 'Z'; c++) l.Add(new KeyOpt((Keys)c, c.ToString()));
            for (int i = 0; i <= 9; i++) l.Add(new KeyOpt(Keys.D0 + i, i.ToString()));
            for (int i = 1; i <= 12; i++) l.Add(new KeyOpt(Keys.F1 + i - 1, "F" + i));
            l.Add(new KeyOpt(Keys.Insert, "Insert")); l.Add(new KeyOpt(Keys.Delete, "Delete"));
            l.Add(new KeyOpt(Keys.Home, "Home")); l.Add(new KeyOpt(Keys.End, "End"));
            l.Add(new KeyOpt(Keys.PageUp, "Page Up")); l.Add(new KeyOpt(Keys.PageDown, "Page Down"));
            return l.Cast<object>().ToArray();
        }

        Keys MappedKey(string n)
        {
            var o = remapBoxes[n].SelectedItem as KeyOpt;
            return o == null ? Keys.None : o.Key;
        }

        void SaveProfile()
        {
            var sb = new StringBuilder();
            foreach (var n in Pad.Inputs) sb.AppendLine(n + "=" + MappedKey(n));
            sb.AppendLine("#mouse=" + (tgMouse.Checked ? 1 : 0));
            sb.AppendLine("#sens=" + slSens.Value);
            File.WriteAllText(ProfilePath, sb.ToString(), Encoding.UTF8);
            Log("Perfil salvo em " + ProfilePath);
        }

        void LoadProfile(bool verbose)
        {
            if (!File.Exists(ProfilePath)) { if (verbose) MessageBox.Show("Nenhum perfil salvo ainda."); return; }
            foreach (var line in File.ReadAllLines(ProfilePath))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                if (k == "#mouse") { tgMouse.Checked = v == "1"; continue; }
                if (k == "#sens") { int sv; if (int.TryParse(v, out sv)) slSens.Value = sv; continue; }
                DarkCombo cb;
                if (!remapBoxes.TryGetValue(k, out cb)) continue;
                Keys key;
                if (!Enum.TryParse(v, out key)) continue;
                for (int i = 0; i < cb.Items.Count; i++)
                    if (((KeyOpt)cb.Items[i]).Key == key) { cb.SelectedIndex = i; break; }
            }
            if (verbose) Log("Perfil carregado.");
        }

        void ReleaseAll()
        {
            foreach (var n in remapDown.ToList())
            {
                var k = MappedKey(n);
                if (k != Keys.None) Native.Key(k, false);
            }
            remapDown.Clear();
        }

        void StopVibration()
        {
            try { Native.Vibrate(slot, 0, 0); } catch { }
            if (tgVib != null && tgVib.Checked) tgVib.Checked = false;
        }

        // ---------- Loop principal ----------
        void Tick()
        {
            DateTime now = DateTime.Now;
            tickCount++;
            bool wasConnected = connected;
            connected = Native.GetState(slot, out state);
            UpdateSlotConn(slot, connected);
            if (now >= nextOtherPoll)
            {
                // Consultar slots vazios é lento no XInput, então os outros são verificados só 2x por segundo.
                nextOtherPoll = now.AddMilliseconds(500);
                for (int i = 0; i < 4; i++)
                {
                    if (i == slot) continue;
                    Native.XState tmp;
                    UpdateSlotConn(i, Native.GetState(i, out tmp));
                }
            }

            view.State = state.Pad;
            // --demo: mostra o layout como conectado mesmo sem controle (capturas de tela e desenvolvimento).
            view.Connected = connected || demo;
            view.SlotIndex = slot;
            bool changed = state.Packet != lastPacket || connected != wasConnected;
            lastPacket = state.Packet;
            idleTicks = changed ? 0 : idleTicks + 1;
            // Redesenha enquanto há movimento; parado, só a cada ~300 ms para o pulso do "ao vivo".
            if (idleTicks < 25 || (!connected && tickCount % 3 == 0) || tickCount % 30 == 0) view.Invalidate();

            if (connected && changed)
            {
                bool newTest = false;
                foreach (var n in Pad.Inputs)
                    if (!tested.Contains(n) && Pad.Active(n, state.Pad)) { tested.Add(n); newTest = true; }
                if (newTest) UpdateTestBadge();
                chips.Invalidate();
            }

            if (driftRunning)
            {
                if (connected)
                {
                    driftMaxL = Math.Max(driftMaxL, Math.Sqrt((double)state.Pad.LX * state.Pad.LX + (double)state.Pad.LY * state.Pad.LY));
                    driftMaxR = Math.Max(driftMaxR, Math.Sqrt((double)state.Pad.RX * state.Pad.RX + (double)state.Pad.RY * state.Pad.RY));
                }
                drift.Progress = Math.Min(1, (now - driftStart).TotalSeconds / 3);
                if (tickCount % 3 == 0) drift.Invalidate();
                if (now >= driftUntil) FinishDrift();
            }

            RemapStep();

            if (now >= nextInfo)
            {
                nextInfo = now.AddSeconds(1);
                UpdateInfo();
                UpdateAnalysis();
            }
        }

        void UpdateSlotConn(int i, bool c)
        {
            if (c == slotConn[i]) return;
            slotConn[i] = c;
            if (c) Log("Controle " + (i + 1) + " conectou no XInput.");
            else { drops[i]++; Log("Controle " + (i + 1) + " DESCONECTOU do XInput."); if (i == slot) ReleaseAll(); }
            int n = slotConn.Count(x => x);
            nav.Slots.Conn[i] = c;
            nav.Slots.Invalidate();
            nav.ConnCount = n;
            nav.Status = n == 0 ? "Nenhum controle conectado" : n == 1 ? "1 controle conectado" : n + " controles conectados";
            nav.Invalidate();
        }

        void FinishDrift()
        {
            driftRunning = false;
            drift.Measuring = false;
            if (!connected) { drift.L = -1; drift.Invalidate(); return; }
            drift.L = driftMaxL; drift.R = driftMaxR; drift.Invalidate();
            driftBad = driftMaxL > Pad.DeadL || driftMaxR > Pad.DeadR;
            driftResult = DriftLine("Esquerdo", driftMaxL, Pad.DeadL) + "; " + DriftLine("Direito", driftMaxR, Pad.DeadR);
            Log("Teste de drift: " + driftResult);
        }

        static string DriftLine(string name, double v, int dead)
        {
            double pct = v / 32767 * 100;
            string verdict = v < 2500 ? "ótimo" : v <= dead ? "ok (dentro da zona morta padrão)" : "DRIFT (precisa zona morta ≥ " + Math.Ceiling(pct + 2) + "%)";
            return string.Format("{0}: {1:0.0}% - {2}", name, pct, verdict);
        }

        void RemapStep()
        {
            if (!tgRemap.Checked || !connected)
            {
                foreach (var led in remapLeds.Values) led.On = false;
                return;
            }
            foreach (var n in Pad.Inputs)
            {
                bool active = Pad.Active(n, state.Pad);
                remapLeds[n].On = active;
                Keys k = MappedKey(n);
                if (k == Keys.None) continue;
                bool down = remapDown.Contains(n);
                if (active && !down) { Native.Key(k, true); remapDown.Add(n); }
                else if (!active && down) { Native.Key(k, false); remapDown.Remove(n); }
            }
            if (tgMouse.Checked)
            {
                double nx = state.Pad.RX / 32767.0, ny = state.Pad.RY / 32767.0;
                double mag = Math.Sqrt(nx * nx + ny * ny), dz = Pad.DeadR / 32767.0;
                if (mag > dz)
                {
                    double f = Math.Min(1, (mag - dz) / (1 - dz));
                    double speed = f * f * slSens.Value * 1.5;
                    accX += nx / mag * speed; accY -= ny / mag * speed;
                    int mx = (int)accX, my = (int)accY;
                    accX -= mx; accY -= my;
                    if (mx != 0 || my != 0) Native.MouseMove(mx, my);
                }
            }
        }

        void UpdateInfo()
        {
            var rows = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) => rows.Add(new KeyValuePair<string, string>(k, v));
            if (!connected)
            {
                add("Slot", "P" + (slot + 1));
                add("Estado", demo ? "Demonstração" : "○ Desconectado");
                add("Quedas nesta sessão", drops[slot].ToString());
                stats.SetRows(rows);
                return;
            }
            add("Estado", "● Conectado · P" + (slot + 1));
            Native.XCaps caps;
            if (Native.XInputGetCapabilities((uint)slot, 0, out caps) == 0)
            {
                add("Tipo", SubTypeName(caps.SubType));
                add("Vibração", caps.Vib.Left > 0 || caps.Vib.Right > 0 ? "Suportada" : "Não informada");
            }
            Native.XBattery bat;
            if (Native.XInputGetBatteryInformation((uint)slot, 0, out bat) == 0)
            {
                string type = bat.Type == 1 ? "Com fio / sem bateria" : bat.Type == 2 ? "Pilha alcalina" : bat.Type == 3 ? "Bateria NiMH" : bat.Type == 0xFF ? "Desconhecida" : "—";
                string lvl = bat.Type == 1 ? "" : " · " + (new[] { "vazia", "baixa", "média", "cheia" })[Math.Min(3, (int)bat.Level)];
                add("Bateria", type + lvl);
            }
            add("Pacote nº", state.Packet.ToString("N0"));
            add("Quedas nesta sessão", drops[slot].ToString());
            stats.SetRows(rows);
        }

        static string SubTypeName(byte st)
        {
            switch (st)
            {
                case 1: return "Gamepad";
                case 2: return "Volante";
                case 3: return "Arcade stick";
                case 4: return "Flight stick";
                case 5: return "Tapete de dança";
                case 6: case 7: case 0x0B: return "Guitarra";
                case 8: return "Bateria (instrumento)";
                case 0x13: return "Arcade pad";
                default: return "Desconhecido (" + st + ")";
            }
        }

        // ---------- Detecção de dispositivos ----------
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x0219 && scanDebounce != null) { scanDebounce.Stop(); scanDebounce.Start(); } // WM_DEVICECHANGE
        }

        void ScanAsync()
        {
            if (scanning) { scanPending = true; return; }
            scanning = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<DevGroup> result = null; string error = null;
                try { result = ScanDevices(); } catch (Exception ex) { error = ex.Message; }
                BeginInvoke(new Action(() =>
                {
                    scanning = false;
                    if (error != null) Log("Erro ao listar dispositivos: " + error);
                    else ApplyScan(result);
                    if (scanPending) { scanPending = false; ScanAsync(); }
                }));
            });
        }

        static readonly Regex VidPid = new Regex(@"VID[_&](?:02)?([0-9A-F]{4})[&_]PID[_&]([0-9A-F]{4})", RegexOptions.IgnoreCase);
        static readonly Regex GamepadName = new Regex(@"controlador de jogo|game ?controller|gamepad|joystick|xinput|xbox|wireless controller", RegexOptions.IgnoreCase);

        static List<DevGroup> ScanDevices()
        {
            var groups = new Dictionary<string, DevGroup>();
            using (var searcher = new ManagementObjectSearcher("SELECT Name, DeviceID, ConfigManagerErrorCode, PNPClass FROM Win32_PnPEntity"))
            {
                foreach (ManagementObject mo in searcher.Get())
                {
                    string id = mo["DeviceID"] as string;
                    if (id == null) continue;
                    var m = VidPid.Match(id);
                    if (!m.Success) continue;
                    string vid = m.Groups[1].Value.ToUpper(), pid = m.Groups[2].Value.ToUpper();
                    DevGroup grp;
                    if (!groups.TryGetValue(vid + ":" + pid, out grp)) { grp = new DevGroup { Vid = vid, Pid = pid }; groups[grp.Key] = grp; }
                    grp.Entries.Add(new DevEntry
                    {
                        Id = id,
                        Name = (mo["Name"] as string) ?? "",
                        Class = (mo["PNPClass"] as string) ?? "",
                        Err = Convert.ToInt32(mo["ConfigManagerErrorCode"] ?? 0)
                    });
                }
            }
            foreach (var g in groups.Values) Classify(g);
            return groups.Values.OrderByDescending(g => g.IsController).ThenBy(g => g.Vendor).ToList();
        }

        static void Classify(DevGroup g)
        {
            string vendor;
            g.Vendor = KnownDevices.Vendors.TryGetValue(g.Vid, out vendor) ? vendor : "VID " + g.Vid;
            g.IsXInput = g.Entries.Any(e => e.Class == "XnaComposite" || e.Id.ToUpper().Contains("&IG_") || e.Name.ToUpper().Contains("XINPUT"));
            g.IsHidGamepad = g.Entries.Any(e => GamepadName.IsMatch(e.Name));
            g.IsController = g.IsXInput || g.IsHidGamepad || g.Key.StartsWith("3537") || KnownDevices.Products.ContainsKey(g.Key);
            g.Err = g.Entries.Select(e => e.Err).DefaultIfEmpty(0).Max();
            g.Bus = g.Entries.Any(e => e.Id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)) ? "USB"
                  : g.Entries.Any(e => e.Id.Contains("{00001812") || e.Id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) ? "Bluetooth" : "Outro";

            var xna = g.Entries.FirstOrDefault(e => e.Class == "XnaComposite");
            var named = g.Entries.FirstOrDefault(e => GamepadName.IsMatch(e.Name));
            var root = g.Entries.FirstOrDefault(e => e.Id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) && !e.Id.Contains("&MI_") && !e.Id.Contains("&IG_"));
            g.Name = xna != null ? xna.Name : named != null ? named.Name : root != null ? root.Name : g.Entries[0].Name;

            string known;
            if (KnownDevices.Products.TryGetValue(g.Key, out known)) g.Interp = known;
            else if (g.IsXInput) g.Interp = "Modo XInput (padrão Xbox): reconhecido pela Steam e pela maioria dos jogos";
            else if (g.IsHidGamepad) g.Interp = "Modo DirectInput/HID genérico: muitos jogos não reconhecem, prefira o modo X-input";
            else g.Interp = "";
            if (g.IsXInput && !KnownDevices.Products.ContainsKey(g.Key) && g.Vid != "045E") g.Interp += " (a Steam mostra como \"XInput Controller\")";
        }

        void ApplyScan(List<DevGroup> list)
        {
            devices = list;
            var keys = new HashSet<string>(list.Select(g => g.Key));
            if (lastKeys == null)
            {
                foreach (var g in list.Where(x => x.IsController)) Log("Encontrado: " + g.Label + " - " + g.Name + (g.Interp != "" ? " → " + g.Interp : ""));
                if (!list.Any(x => x.IsController)) Log("Nenhum controle encontrado no início.");
            }
            else
            {
                foreach (var g in list.Where(x => !lastKeys.Contains(x.Key) && (x.IsController || tgAllUsb.Checked)))
                    Log("+ CONECTOU: " + g.Label + " - " + g.Name + (g.Interp != "" ? " → " + g.Interp : ""));
                foreach (var k in lastKeys.Where(k => !keys.Contains(k)))
                {
                    string label;
                    if (lastControllerLabels.TryGetValue(k, out label) || tgAllUsb.Checked) Log("- REMOVIDO: " + (label ?? k));
                }
            }
            lastKeys = keys;
            lastControllerLabels = list.Where(x => x.IsController).ToDictionary(x => x.Key, x => x.Label + " - " + x.Name);
            FillDeviceList();
            UpdateAnalysis();
        }

        void FillDeviceList()
        {
            devFlow.SuspendLayout();
            foreach (Control c in devFlow.Controls.Cast<Control>().ToList()) c.Dispose();
            devFlow.Controls.Clear();
            foreach (var g in devices.Where(x => x.IsController || tgAllUsb.Checked))
                devFlow.Controls.Add(new DeviceCard(g) { BackColor = Theme.Surface });
            if (devFlow.Controls.Count == 0)
                devFlow.Controls.Add(new Label { Text = "Nenhum controle encontrado.", AutoSize = true, ForeColor = Theme.Muted, BackColor = Theme.Surface });
            FitDeviceCards();
            devFlow.ResumeLayout();
        }

        void UpdateAnalysis()
        {
            if (tipList == null) return;
            var tips = new List<string>();
            var ctrls = devices.Where(x => x.IsController).ToList();
            int xinputSlots = slotConn.Count(x => x);

            if (ctrls.Count == 0 && xinputSlots == 0)
                tips.Add("✖ Nenhum controle detectado. Verifique: o cabo (alguns cabos só carregam, não passam dados), outra porta USB, " +
                         "se o dongle está bem encaixado e se o controle está ligado.");

            foreach (var g in ctrls.Where(x => x.Err != 0))
            {
                string why;
                KnownDevices.ErrorCodes.TryGetValue(g.Err, out why);
                tips.Add("✖ " + g.Name + " (" + g.Key + "): erro de driver código " + g.Err + (why != null ? " - " + why : "") +
                         ". Tente outra porta USB (de preferência direto no PC, sem hub), reconectar, ou desinstalar o dispositivo no " +
                         "Gerenciador de Dispositivos e conectar de novo.");
            }

            if (ctrls.Any(x => x.Key == "3537:2106"))
                tips.Add("⚠ Dongle GameSir conectado, mas SEM controle ligado a ele. Ligue o controle no modo PC/X-input " +
                         "(na maioria dos GameSir: com o controle desligado, segure Home + X por ~3 s). Se não conectar, refaça o pareamento: " +
                         "aperte o botão do dongle (se tiver) até piscar rápido e segure Home (ou o botão de pareamento) no controle até as luzes ficarem fixas.");

            foreach (var g in ctrls.Where(x => x.IsHidGamepad && !x.IsXInput && x.Bus == "USB" && x.Vid != "054C" && x.Vid != "057E"))
                tips.Add("⚠ " + g.Name + " (" + g.Key + ") está em modo DirectInput/HID. Muitos jogos e a Steam funcionam melhor em X-input. " +
                         "Procure a combinação de troca de modo do controle (comum: Home + X, ou chave X/D atrás do controle).");

            foreach (var g in ctrls.Where(x => x.Vid == "054C" || x.Vid == "057E"))
                tips.Add("ℹ " + g.Name + ": controles Sony/Nintendo não usam XInput. Funcionam na Steam (Entrada Steam) mas não aparecem nos slots XInput deste programa.");

            if (ctrls.Any(x => x.IsXInput) && xinputSlots == 0)
                tips.Add("⚠ Há um dispositivo XInput mas nenhum slot está ativo. Se for um dongle, o controle provavelmente está desligado ou não pareado.");

            foreach (var g in ctrls.Where(x => x.IsXInput && x.Vid != "045E" && x.Bus == "USB"))
                tips.Add("ℹ " + g.Name + " (" + g.Key + "): a Steam não conhece este VID e mostra \"XInput Controller\". Para renomear: " +
                         "Steam → Configurações → Controle → clique no controle → Preferências → Nome.");

            for (int i = 0; i < 4; i++)
                if (drops[i] >= 3)
                    tips.Add("⚠ Controle " + (i + 1) + " caiu " + drops[i] + " vezes nesta sessão. Se for sem fio: use um extensor USB para deixar o dongle " +
                             "à vista do controle, evite portas USB 3.0 azuis ao lado (geram interferência em 2.4 GHz) e confira a bateria. Se for com fio: troque o cabo/porta.");

            if (driftBad) tips.Add("⚠ Drift detectado. " + driftResult + ". Aumente a zona morta no jogo ou na Steam " +
                                   "(Configurações do controle → Analógico → Zona morta) ou faça limpeza/calibração do analógico.");

            if (xinputSlots > 1)
                tips.Add("ℹ " + xinputSlots + " controles XInput ativos. Em jogos de um jogador, o controle 1 costuma ser o que vale; desligue os outros se o jogo não responder.");

            if (tips.Count == 0 || tips.All(t => t[0] == 'ℹ')) tips.Insert(0, "✔ Nenhum problema encontrado. Use a aba Visualizar para testar botões e drift.");

            tipList.SetTips(tips);
        }

        readonly List<string> analysisText = new List<string>();

        void Log(string s)
        {
            if (lstLog == null) return;
            lstLog.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
            lstLog.TopIndex = Math.Max(0, lstLog.Items.Count - 1);
        }

        string BuildReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Gamepad Doctor - relatório " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " ===");
            sb.AppendLine("\r\n[Dispositivos]");
            foreach (var g in devices.Where(x => x.IsController))
                sb.AppendLine(string.Format("{0} | {1} | {2} | {3} | {4} | {5}", g.Name, g.Vendor, g.Key, g.Bus, g.Err == 0 ? "OK" : "Erro " + g.Err, g.Interp));
            sb.AppendLine("\r\n[XInput]");
            for (int i = 0; i < 4; i++) sb.AppendLine("Controle " + (i + 1) + ": " + (slotConn[i] ? "conectado" : "vazio") + ", quedas: " + drops[i]);
            if (driftResult != null) sb.AppendLine("Drift: " + driftResult);
            sb.AppendLine("\r\n[Histórico]");
            foreach (var it in lstLog.Items) sb.AppendLine(it.ToString());
            return sb.ToString();
        }

        [STAThread]
        static void Main()
        {
            Native.SetProcessDPIAware();
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Dpi = g.DpiX / 96f;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
