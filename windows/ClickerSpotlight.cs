// Clicker Spotlight for Windows: hold the clicker's Mute button to dim the screen around where you point.
//
// Same behaviour as the Mac app (../main.swift). Mute arrives as "consumer" usage 0xE2: report 1 carries
// the usage while held and 0 on release. Windows also turns it into the mute key, so that key is claimed
// with RegisterHotKey. The claim covers every keyboard, so a mute that wasn't the clicker's is passed on.
// No keyboard hook is used: other keys are never seen. Written for the C# 5 compiler built into Windows.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICE { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFO
    {
        public int Size, Width, Height; public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant, Colors;
    }

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint size, uint header);
    [DllImport("user32.dll")] public static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint n, uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW")]
    public static extern uint GetRawInputDeviceInfo(IntPtr h, uint cmd, StringBuilder data, ref uint size);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
}

/// One click-through overlay per display. Only the display being pointed at dims.
sealed class Overlay : Form
{
    readonly Rectangle area;
    IntPtr dc, bitmap, oldBitmap, bits;
    readonly int[] darkRow;
    readonly int[] hole;
    readonly int side;
    Rectangle drawn = Rectangle.Empty;
    double opacity;

    public Overlay(Rectangle screen, double dim, double size)
    {
        area = screen;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen;

        // Black at varying transparency: only the top (alpha) byte is ever set.
        int dark = unchecked((int)((uint)Math.Round(dim * 255) << 24));
        double radius = screen.Height * size / 2, inner = radius * 0.85, outer = radius * 1.12;
        side = (int)Math.Ceiling(outer) * 2 + 2;
        hole = new int[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                double dx = x + 0.5 - side / 2.0, dy = y + 0.5 - side / 2.0;
                double t = (Math.Sqrt(dx * dx + dy * dy) - inner) / (outer - inner);
                t = Math.Max(0, Math.Min(1, t));
                hole[y * side + x] = unchecked((int)((uint)Math.Round(t * dim * 255) << 24));
            }

        darkRow = new int[screen.Width];
        for (int i = 0; i < darkRow.Length; i++) darkRow[i] = dark;

        Native.BITMAPINFO info = new Native.BITMAPINFO();
        info.Size = 40; info.Width = screen.Width; info.Height = -screen.Height; info.Planes = 1; info.BitCount = 32;
        dc = Native.CreateCompatibleDC(IntPtr.Zero);
        bitmap = Native.CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero) throw new InvalidOperationException("Could not create the overlay image.");
        oldBitmap = Native.SelectObject(dc, bitmap);
        Darken(new Rectangle(0, 0, screen.Width, screen.Height));
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x80 | 0x8000000; // layered, click-through, topmost, no taskbar, never focused
            return p;
        }
    }

    public bool Contains(Point p) { return area.Contains(p); }

    void Darken(Rectangle r)
    {
        for (int y = r.Top; y < r.Bottom; y++)
            Marshal.Copy(darkRow, 0, Pixel(r.Left, y), r.Width);
    }

    IntPtr Pixel(int x, int y) { return new IntPtr(bits.ToInt64() + ((long)y * area.Width + x) * 4); }

    /// Moves the hole to a point in desktop coordinates and steps the fade towards on or off.
    public void Draw(double px, double py, bool on, double seconds)
    {
        double before = opacity;
        opacity = on ? Math.Min(1, opacity + seconds / 0.15) : Math.Max(0, opacity - seconds / 0.2);
        if (opacity == 0 && before == 0) return;

        Rectangle full = new Rectangle(0, 0, area.Width, area.Height);
        Rectangle at = new Rectangle((int)Math.Round(px) - area.Left - side / 2, (int)Math.Round(py) - area.Top - side / 2, side, side);
        Rectangle clip = Rectangle.Intersect(at, full);
        if (clip == drawn && opacity == before) return;
        if (!drawn.IsEmpty) Darken(drawn);
        for (int y = clip.Top; y < clip.Bottom; y++)
            Marshal.Copy(hole, (y - at.Top) * side + clip.Left - at.Left, Pixel(clip.Left, y), clip.Width);
        drawn = clip;

        Native.POINT pos = new Native.POINT(); pos.X = area.Left; pos.Y = area.Top;
        Native.SIZE size = new Native.SIZE(); size.W = area.Width; size.H = area.Height;
        Native.POINT zero = new Native.POINT();
        Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
        blend.Alpha = (byte)Math.Round(opacity * 255); blend.Format = 1;
        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, dc, ref zero, 0, ref blend, 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (dc != IntPtr.Zero)
        {
            Native.SelectObject(dc, oldBitmap);
            Native.DeleteObject(bitmap);
            Native.DeleteDC(dc);
            dc = IntPtr.Zero;
        }
        base.Dispose(disposing);
    }
}

/// Invisible window that receives the clicker's signals and owns the tray icon.
sealed class Spotlight : Form
{
    const string ClickerId = "VID_4037&PID_2804";
    const int MuteUsage = 0xE2, MuteKey = 0xAD;
    const string SettingsPath = @"Software\ClickerSpotlight", RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<Overlay> overlays = new List<Overlay>();
    double lastTick, hiddenAt, previewUntil, x, y, clickerMuteAt = -1;
    bool held, connected, fromKey, muteClaimed;

    public Spotlight(bool preview)
    {
        ShowInTaskbar = false;
        timer.Interval = 10;
        timer.Tick += delegate { Tick(); };
        CreateHandle();

        Native.RAWINPUTDEVICE d = new Native.RAWINPUTDEVICE();
        d.Page = 0x0C; d.Usage = 0x01; d.Flags = 0x100 | 0x2000; d.Target = Handle; // also in background, tell us about plug/unplug
        if (!Native.RegisterRawInputDevices(new[] { d }, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE))))
            MessageBox.Show("Windows did not let Clicker Spotlight listen to the clicker.", "Clicker Spotlight");

        tray.Icon = MakeIcon();
        tray.Text = "Clicker Spotlight";
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { BuildMenu(); e.Cancel = false; };
        BuildMenu();
        tray.Visible = true;
        FindClicker();
        SystemEvents.DisplaySettingsChanged += delegate { if (overlays.Count > 0) BuildOverlays(); };
        if (preview) Preview();
    }

    protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

    // ---- clicker

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0xFF) ReadClicker(m.LParam);                   // WM_INPUT
        else if (m.Msg == 0xFE) FindClicker();                      // WM_INPUT_DEVICE_CHANGE
        else if (m.Msg == 0x312) MuteKeyPressed();                  // WM_HOTKEY
        base.WndProc(ref m);
    }

    void MuteKeyPressed()
    {
        if (Program.TestMode) { fromKey = true; SetHeld(true); return; }
        // Give the clicker's direct signal a moment to arrive; without it, this was another keyboard's mute key.
        System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer();
        wait.Interval = 150;
        wait.Tick += delegate
        {
            wait.Dispose();
            if (held || clock.Elapsed.TotalSeconds - clickerMuteAt < 0.5) return;
            Native.SendMessage(Handle, 0x319, Handle, new IntPtr(8 << 16)); // WM_APPCOMMAND, mute: Windows' own handling
        };
        wait.Start();
    }

    void ReadClicker(IntPtr handle)
    {
        uint header = (uint)(8 + 2 * IntPtr.Size), size = 0;
        Native.GetRawInputData(handle, 0x10000003, null, ref size, header);
        if (size < header + 8) return;
        byte[] b = new byte[size];
        if (Native.GetRawInputData(handle, 0x10000003, b, ref size, header) != b.Length) return;
        if (BitConverter.ToInt32(b, 0) != 2) return;
        IntPtr device = IntPtr.Size == 8 ? new IntPtr(BitConverter.ToInt64(b, 8)) : new IntPtr(BitConverter.ToInt32(b, 8));
        if (!IsClicker(device)) return;
        int length = BitConverter.ToInt32(b, (int)header), count = BitConverter.ToInt32(b, (int)header + 4);
        for (int i = 0; i < count; i++)
        {
            int at = (int)header + 8 + i * length;
            if (length < 3 || at + length > b.Length || b[at] != 1) continue;
            bool mute = (b[at + 1] | b[at + 2] << 8) == MuteUsage;
            if (mute || held) clickerMuteAt = clock.Elapsed.TotalSeconds;
            fromKey = false;
            SetHeld(mute);
        }
    }

    static bool IsClicker(IntPtr device)
    {
        uint n = 0;
        Native.GetRawInputDeviceInfo(device, 0x20000007, null, ref n);
        if (n == 0) return false;
        StringBuilder name = new StringBuilder((int)n + 1);
        Native.GetRawInputDeviceInfo(device, 0x20000007, name, ref n);
        return name.ToString().ToUpperInvariant().Contains(ClickerId);
    }

    void FindClicker()
    {
        uint n = 0, size = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICELIST));
        Native.GetRawInputDeviceList(null, ref n, size);
        Native.RAWINPUTDEVICELIST[] list = new Native.RAWINPUTDEVICELIST[n + 8];
        n = (uint)list.Length;
        uint got = Native.GetRawInputDeviceList(list, ref n, size);
        connected = false;
        if (got != uint.MaxValue)
            for (int i = 0; i < got; i++) if (IsClicker(list[i].Device)) { connected = true; break; }
        if (!connected && !fromKey) SetHeld(false); // unplugged mid-hold: never leave the screen dark

        // Claim the mute key only while the clicker is plugged in.
        bool want = connected || Program.TestMode;
        if (want && !muteClaimed) muteClaimed = Native.RegisterHotKey(Handle, 1, 0x4000, MuteKey);
        else if (!want && muteClaimed) { Native.UnregisterHotKey(Handle, 1); muteClaimed = false; }
    }

    void SetHeld(bool on)
    {
        if (on == held) return;
        held = on;
        if (on) ShowSpotlight(); else hiddenAt = clock.Elapsed.TotalSeconds;
    }

    // ---- spotlight

    void BuildOverlays()
    {
        CloseOverlays();
        foreach (Screen s in Screen.AllScreens)
        {
            Overlay o = new Overlay(s.Bounds, Setting("dim", 65) / 100.0, Setting("size", 30) / 100.0);
            overlays.Add(o);
            o.Show();
        }
    }

    void CloseOverlays()
    {
        foreach (Overlay o in overlays) o.Dispose();
        overlays.Clear();
    }

    void ShowSpotlight()
    {
        x = Cursor.Position.X; y = Cursor.Position.Y;
        BuildOverlays();
        lastTick = clock.Elapsed.TotalSeconds;
        timer.Start();
    }

    void Tick()
    {
        double now = clock.Elapsed.TotalSeconds, dt = now - lastTick;
        lastTick = now;
        if (held && fromKey && (Native.GetAsyncKeyState(MuteKey) & 0x8000) == 0) { fromKey = false; SetHeld(false); }
        if (previewUntil > 0 && now > previewUntil) { previewUntil = 0; SetHeld(false); }

        // Glide a little towards the pointer so hand shake doesn't make the circle jitter.
        Point target = Cursor.Position;
        double k = 1 - Math.Pow(0.7, dt * 120);
        x += (target.X - x) * k; y += (target.Y - y) * k;
        foreach (Overlay o in overlays) o.Draw(x, y, held && o.Contains(target), dt);
        if (!held && now - hiddenAt > 0.3) { timer.Stop(); CloseOverlays(); }
    }

    void Preview() { previewUntil = clock.Elapsed.TotalSeconds + 3; SetHeld(true); }

    // ---- tray menu

    void BuildMenu()
    {
        ToolStripItemCollection items = tray.ContextMenuStrip.Items;
        items.Clear();
        string state = !connected ? "Clicker not connected"
            : muteClaimed ? "Clicker connected: hold Mute"
            : "Clicker connected (another app uses Mute, so sound may mute too)";
        items.Add(state).Enabled = false;
        items.Add(new ToolStripSeparator());
        items.Add(Choices("Dimming", "dim", 65, new[] { "Light", "Medium", "Strong" }, new[] { 50, 65, 80 }));
        items.Add(Choices("Circle size", "size", 30, new[] { "Small", "Medium", "Large" }, new[] { 20, 30, 45 }));
        items.Add("Preview for 3 seconds", null, delegate { Preview(); });
        items.Add(new ToolStripSeparator());
        ToolStripMenuItem login = new ToolStripMenuItem("Open when Windows starts");
        login.Checked = OpensAtLogin();
        login.Click += delegate { SetOpensAtLogin(!OpensAtLogin()); };
        items.Add(login);
        items.Add("Quit", null, delegate { tray.Visible = false; CloseOverlays(); Application.Exit(); });
    }

    static ToolStripMenuItem Choices(string title, string key, int standard, string[] names, int[] values)
    {
        ToolStripMenuItem parent = new ToolStripMenuItem(title);
        for (int i = 0; i < names.Length; i++)
        {
            int value = values[i];
            ToolStripMenuItem item = new ToolStripMenuItem(names[i]);
            item.Checked = Setting(key, standard) == value;
            item.Click += delegate { using (RegistryKey k = Registry.CurrentUser.CreateSubKey(SettingsPath)) k.SetValue(key, value); };
            parent.DropDownItems.Add(item);
        }
        return parent;
    }

    static int Setting(string key, int standard)
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(SettingsPath))
        {
            object v = k == null ? null : k.GetValue(key);
            return v is int ? Math.Max(5, Math.Min(95, (int)v)) : standard;
        }
    }

    static string RunCommand { get { return "\"" + Application.ExecutablePath + "\""; } }

    static bool OpensAtLogin()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunPath))
            return k != null && RunCommand.Equals(k.GetValue("ClickerSpotlight") as string, StringComparison.OrdinalIgnoreCase);
    }

    static void SetOpensAtLogin(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunPath))
            if (on) k.SetValue("ClickerSpotlight", RunCommand); else k.DeleteValue("ClickerSpotlight", false);
    }

    static Icon MakeIcon()
    {
        using (Bitmap b = new Bitmap(32, 32))
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.Black, 1, 1, 30, 30);
            g.FillEllipse(Brushes.White, 8, 8, 16, 16);
            IntPtr h = b.GetHicon();
            try { using (Icon i = Icon.FromHandle(h)) return (Icon)i.Clone(); }
            finally { Native.DestroyIcon(h); }
        }
    }
}

static class Program
{
    public static bool TestMode;

    [STAThread]
    static void Main(string[] args)
    {
        TestMode = Array.IndexOf(args, "--test") >= 0; // lets the build check press Mute without a clicker
        bool first;
        using (Mutex only = new Mutex(true, "ClickerSpotlight.SingleInstance", out first))
        {
            if (!first) { MessageBox.Show("Clicker Spotlight is already running. Look for its circle icon near the clock.", "Clicker Spotlight"); return; }
            Application.EnableVisualStyles();
            Spotlight app = new Spotlight(Array.IndexOf(args, "--preview") >= 0);
            Application.Run();
            GC.KeepAlive(app);
        }
    }
}
