// Spike Fase 1: ancorar uma janela layered no desktop do Windows 11 24H2+
// e verificar se ela sobrevive ao Win+D, fica abaixo dos ícones e é click-through.
// Compilável com o csc.exe do .NET Framework (C# 5) — sem SDK.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class AnchorSpike
{
    const int W = 420, H = 170;
    static readonly Color Probe = Color.FromArgb(255, 255, 0, 255); // magenta sólido p/ amostragem
    static IntPtr hwnd;
    static WndProcDelegate wndProc; // mantém o delegate vivo
    static int failures;
    static string renderMode = "ulw"; // ulw = UpdateLayeredWindow | slwa = SetLayeredWindowAttributes + WM_PAINT
    static bool popup, no052c, shots; // shots: salva capturas da tela (só para diagnóstico, desligado por padrão)
    static string place = "in-defview"; // in-defview (funciona no 26H2) | below-defview | above-defview (falham no 26H2)

    static int Main(string[] args)
    {
        int hold = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--hold" && i + 1 < args.Length) hold = int.Parse(args[++i]);
            else if (args[i] == "--render" && i + 1 < args.Length) renderMode = args[++i];
            else if (args[i] == "--popup") popup = true;
            else if (args[i] == "--no052c") no052c = true;
            else if (args[i] == "--shots") shots = true;
            else if (args[i] == "--place" && i + 1 < args.Length) place = args[++i];
        }
        Log("Opções: place=" + place + " render=" + renderMode + " popup=" + popup + " no052c=" + no052c);

        SetProcessDpiAwarenessContext(new IntPtr(-4)); // PER_MONITOR_AWARE_V2
        Log("Windows " + Environment.OSVersion.Version);

        IntPtr progman = FindWindow("Progman", null);
        Log("Progman = " + Hex(progman));
        Log("== Hierarquia ANTES do 0x052C ==");
        DumpDesktop(progman);

        if (!no052c)
        {
            IntPtr res;
            SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out res);
            SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out res);
            Pump(500);
            Log("== Hierarquia DEPOIS do 0x052C ==");
            DumpDesktop(progman);
        }

        CreateClockWindow();
        Point screenPos = CenterOfPrimary();
        string mode;
        if (popup)
        {
            SetWindowPos(hwnd, new IntPtr(-1), screenPos.X, screenPos.Y, W, H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            mode = "popup";
        }
        else mode = Anchor(progman, screenPos);
        Pump(300);
        Render();
        Pump(500);

        Log("== Hierarquia COM o relógio ancorado ==");
        DumpDesktop(progman);

        // ---- Verificações ----
        Check("Janela visível", IsWindowVisible(hwnd));
        IntPtr parent = GetParent(hwnd);
        Check("Pai = " + ClassOf(parent) + " (" + Hex(parent) + ")", parent != IntPtr.Zero);

        if (mode == "24H2" && place == "in-defview")
        {
            IntPtr dv = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr list = FindWindowEx(dv, IntPtr.Zero, "SysListView32", null);
            bool listAbove = false;
            for (IntPtr c = GetWindow(dv, GW_CHILD); c != IntPtr.Zero && c != hwnd; c = GetWindow(c, GW_HWNDNEXT))
                if (c == list) listAbove = true;
            Check("Z-order: SysListView32 (ícones) acima do relógio dentro do DefView", listAbove);
        }
        if (mode == "24H2" && place == "below-defview")
        {
            IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr below = GetWindow(defView, GW_HWNDNEXT);
            Check("Z-order: relógio logo abaixo do SHELLDLL_DefView (ícones por cima)", below == hwnd);
        }

        Shot("0_ancorado.png");
        RECT r; GetWindowRect(hwnd, out r);
        Point sample = new Point(r.Left + 25, r.Top + 25);
        Log("Rect na tela: " + r.Left + "," + r.Top + " " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + "  amostra em " + sample);

        // Win+D -> desktop exposto
        SendWinD();
        Pump(1500);
        Shot("1_apos_wind.png");
        Log("Janela em primeiro plano: " + ClassOf(GetForegroundWindow()));
        Log("Janelas top-level visíveis que contêm a amostra (ordem Z, de cima p/ baixo):");
        for (IntPtr t = GetWindow(GetDesktopWindow(), GW_CHILD); t != IntPtr.Zero; t = GetWindow(t, GW_HWNDNEXT))
        {
            if (!IsWindowVisible(t)) continue;
            RECT tr; GetWindowRect(t, out tr);
            if (sample.X >= tr.Left && sample.X < tr.Right && sample.Y >= tr.Top && sample.Y < tr.Bottom && !IsIconic(t))
                Log("    " + Describe(t));
        }
        Color c1 = ScreenPixel(sample);
        Log("Pixel após Win+D: " + c1);
        Check("Relógio visível após Win+D", Near(c1, Probe));

        IntPtr hit = WindowFromPoint(new POINT { X = sample.X, Y = sample.Y });
        Check("Click-through: WindowFromPoint não é o relógio (é " + ClassOf(hit) + ")", hit != hwnd);

        // Win+D de novo -> janelas restauradas; depois mais um ciclo para garantir
        SendWinD();
        Pump(1200);
        Check("Janela ainda visível após restaurar", IsWindowVisible(hwnd));
        SendWinD();
        Pump(1500);
        Color c2 = ScreenPixel(sample);
        Log("Pixel após 2º Win+D: " + c2);
        Check("Relógio visível no 2º ciclo de Win+D", Near(c2, Probe));
        SendWinD();
        Pump(1000);

        if (hold > 0) { Log("Segurando a janela por " + hold + "s para inspeção visual..."); Pump(hold * 1000); }

        DestroyWindow(hwnd);
        Log(failures == 0 ? "RESULTADO: PASSOU (modo " + mode + ")" : "RESULTADO: FALHOU (" + failures + " verificação(ões), modo " + mode + ")");
        return failures == 0 ? 0 : 1;
    }

    // ---------------- Ancoragem ----------------
    static string Anchor(IntPtr progman, Point screenPos)
    {
        IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        int style = GetWindowLong(hwnd, GWL_STYLE);
        style = (style & ~WS_POPUP) | WS_CHILD;

        if (defView != IntPtr.Zero)
        {
            // 24H2+: DefView e WorkerW são filhos do Progman.
            // Ordem desejada entre irmãos: DefView (ícones) > relógio > WorkerW (wallpaper).
            SetWindowLong(hwnd, GWL_STYLE, style);
            IntPtr host = place == "in-defview" ? defView : progman;
            SetParent(hwnd, host);
            POINT p = new POINT { X = screenPos.X, Y = screenPos.Y };
            ScreenToClient(host, ref p);
            IntPtr after = place == "below-defview" ? defView : (place == "above-defview" ? IntPtr.Zero /*HWND_TOP*/ : new IntPtr(1) /*HWND_BOTTOM*/);
            SetWindowPos(hwnd, after, p.X, p.Y, W, H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            Log("Ancorado no modo 24H2: place=" + place);
            if (place == "in-defview") { Log("  Filhos do DefView:"); for (IntPtr c = GetWindow(defView, GW_CHILD); c != IntPtr.Zero; c = GetWindow(c, GW_HWNDNEXT)) Log("    " + Describe(c)); }
            return "24H2";
        }

        // Legado (<24H2): WorkerW de nível superior logo após a janela que contém o DefView.
        IntPtr workerw = IntPtr.Zero;
        EnumWindows(delegate (IntPtr top, IntPtr l)
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                workerw = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);
        SetWindowLong(hwnd, GWL_STYLE, style);
        SetParent(hwnd, workerw);
        POINT q = new POINT { X = screenPos.X, Y = screenPos.Y };
        ScreenToClient(workerw, ref q);
        SetWindowPos(hwnd, IntPtr.Zero, q.X, q.Y, W, H, SWP_NOACTIVATE | SWP_NOZORDER | SWP_SHOWWINDOW);
        Log("Ancorado no modo legado: filho do WorkerW " + Hex(workerw));
        return "legado";
    }

    // ---------------- Janela e render ----------------
    static void CreateClockWindow()
    {
        wndProc = ClockProc;
        WNDCLASSEX wc = new WNDCLASSEX();
        wc.cbSize = Marshal.SizeOf(typeof(WNDCLASSEX));
        wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc);
        wc.hInstance = GetModuleHandle(null);
        wc.lpszClassName = "DepthClockSpike";
        RegisterClassEx(ref wc);

        int ex = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        hwnd = CreateWindowEx(ex, "DepthClockSpike", "DepthClockSpike", WS_POPUP,
            0, 0, W, H, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) throw new Exception("CreateWindowEx falhou: " + Marshal.GetLastWin32Error());
        Log("Janela criada " + Hex(hwnd));
    }

    static void Render()
    {
        if (renderMode == "slwa")
        {
            bool ok2 = SetLayeredWindowAttributes(hwnd, 0, 255, 2 /*LWA_ALPHA*/);
            InvalidateRect(hwnd, IntPtr.Zero, true);
            UpdateWindow(hwnd);
            Check("SetLayeredWindowAttributes", ok2);
            return;
        }
        using (Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (SolidBrush b = new SolidBrush(Probe)) g.FillRectangle(b, 0, 0, W, 60);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(160, 0, 0, 0))) g.FillRectangle(b, 0, 60, W, H - 60);
                using (Font f = new Font("Segoe UI", 54, FontStyle.Bold, GraphicsUnit.Pixel))
                    g.DrawString(DateTime.Now.ToString("HH:mm"), f, Brushes.White, 20, 70);
            }

            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(memDc, hBmp);
            SIZE size = new SIZE { cx = W, cy = H };
            POINT src = new POINT();
            BLENDFUNCTION blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            bool ok = UpdateLayeredWindow(hwnd, screenDc, IntPtr.Zero, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
            int err = Marshal.GetLastWin32Error();
            SelectObject(memDc, old);
            DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            Check("UpdateLayeredWindow em janela filha" + (ok ? "" : " (erro " + err + ")"), ok);
        }
    }

    static IntPtr ClockProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (m == 0x000F /*WM_PAINT*/ && renderMode == "slwa")
        {
            PAINTSTRUCT ps;
            IntPtr dc = BeginPaint(h, out ps);
            using (Graphics g = Graphics.FromHdc(dc))
            {
                g.Clear(Color.Black);
                using (SolidBrush b = new SolidBrush(Probe)) g.FillRectangle(b, 0, 0, W, 60);
                using (Font f = new Font("Segoe UI", 54, FontStyle.Bold, GraphicsUnit.Pixel))
                    g.DrawString(DateTime.Now.ToString("HH:mm"), f, Brushes.White, 20, 70);
            }
            EndPaint(h, ref ps);
            return IntPtr.Zero;
        }
        return DefWindowProc(h, m, w, l);
    }

    // ---------------- Utilidades ----------------
    static Point CenterOfPrimary()
    {
        int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
        return new Point(sw / 2 - W / 2, sh / 2 - H / 2);
    }

    static void SendWinD()
    {
        keybd_event(0x5B, 0, 0, UIntPtr.Zero);        // LWIN down
        keybd_event(0x44, 0, 0, UIntPtr.Zero);        // D down
        keybd_event(0x44, 0, 2, UIntPtr.Zero);        // D up
        keybd_event(0x5B, 0, 2, UIntPtr.Zero);        // LWIN up
        Log("-> Win+D enviado");
    }

    static void Shot(string name)
    {
        if (!shots) return;
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        using (Bitmap full = new Bitmap(vw, vh))
        {
            using (Graphics g = Graphics.FromImage(full)) g.CopyFromScreen(vx, vy, 0, 0, new Size(vw, vh));
            using (Bitmap small = new Bitmap(full, vw / 2, vh / 2)) small.Save(name, ImageFormat.Png);
        }
        Log("Captura salva: " + name);
    }

    static Color ScreenPixel(Point p)
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        uint v = GetPixel(dc, p.X, p.Y);
        ReleaseDC(IntPtr.Zero, dc);
        return Color.FromArgb((int)(v & 0xFF), (int)((v >> 8) & 0xFF), (int)((v >> 16) & 0xFF));
    }

    static bool Near(Color a, Color b)
    {
        return Math.Abs(a.R - b.R) < 12 && Math.Abs(a.G - b.G) < 12 && Math.Abs(a.B - b.B) < 12;
    }

    static void Pump(int ms)
    {
        DateTime end = DateTime.Now.AddMilliseconds(ms);
        MSG m;
        while (DateTime.Now < end)
        {
            while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref m); DispatchMessage(ref m); }
            Thread.Sleep(15);
        }
    }

    static void DumpDesktop(IntPtr progman)
    {
        Log("  Progman " + Hex(progman) + " filhos:");
        for (IntPtr c = GetWindow(progman, GW_CHILD); c != IntPtr.Zero; c = GetWindow(c, GW_HWNDNEXT))
            Log("    " + Describe(c));
        List<IntPtr> tops = new List<IntPtr>();
        EnumWindows(delegate (IntPtr top, IntPtr l) { if (ClassOf(top) == "WorkerW") tops.Add(top); return true; }, IntPtr.Zero);
        foreach (IntPtr t in tops)
        {
            Log("  WorkerW top-level " + Describe(t));
            for (IntPtr c = GetWindow(t, GW_CHILD); c != IntPtr.Zero; c = GetWindow(c, GW_HWNDNEXT))
                Log("      " + Describe(c));
        }
    }

    static string Describe(IntPtr h)
    {
        RECT r; GetWindowRect(h, out r);
        uint pid; GetWindowThreadProcessId(h, out pid);
        string pname = "?";
        try { pname = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { }
        return ClassOf(h) + " " + Hex(h) + " ex=0x" + GetWindowLong(h, -20).ToString("X") + " st=0x" + GetWindowLong(h, -16).ToString("X") + " proc=" + pname + (IsWindowVisible(h) ? " visível " : " oculto ") +
               "[" + r.Left + "," + r.Top + " " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + "]";
    }

    static string ClassOf(IntPtr h)
    {
        StringBuilder sb = new StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    static string Hex(IntPtr h) { return "0x" + h.ToInt64().ToString("X"); }
    static void Log(string s) { Console.WriteLine(s); }
    static void Check(string what, bool ok) { if (!ok) failures++; Log((ok ? "[OK]   " : "[FALHA] ") + what); }

    // ---------------- Interop ----------------
    const int GWL_STYLE = -16, WS_POPUP = unchecked((int)0x80000000), WS_CHILD = 0x40000000;
    const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOOLWINDOW = 0x80;
    const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    const uint GW_HWNDNEXT = 2, GW_CHILD = 5;
    const int ULW_ALPHA = 2;

    delegate IntPtr WndProcDelegate(IntPtr h, uint m, IntPtr w, IntPtr l);
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public int cbSize; public uint style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct PAINTSTRUCT { public IntPtr hdc; public bool fErase; public RECT rc; public bool fRestore, fIncUpdate; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] reserved; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string c, string n);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr h, IntPtr r, bool erase);
    [DllImport("user32.dll")] static extern bool UpdateWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetParent(IntPtr c, IntPtr p);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, IntPtr pptDst, ref SIZE size, IntPtr src, ref POINT pptSrc, int key, ref BLENDFUNCTION blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
}
