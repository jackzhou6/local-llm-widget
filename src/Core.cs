using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Qwen4Widget
{
    public class Snapshot
    {
        public bool Online;
        public bool Loaded;
        public bool Busy;
        public int Queued;
        public string LiveState = "";
        public double TokS;
        public double GpuUtil;
        public long GpuUsed;
        public long GpuTotal;
        public long RamUsed;
        public long RamTotal;
        public double GpuTemp;
        public double CpuUtil;
        public long ModelRam;
        public long ArenaMib;
        public long Slots;
        public long SlotsTotal;
        public DateTime LastActivity = DateTime.MinValue;
        public DateTime Updated = DateTime.Now;
    }

    public static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public static void KeepOnTop(Form f)
        {
            if (f == null || f.IsDisposed) return;
            try
            {
                if (!f.IsHandleCreated || !f.Visible) return;
                SetWindowPos(f.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            catch { }
        }

        // ---- 浏览器窗口复用（打开聊天页时优先切回已打开的那个窗口，而不是每次新开一个标签页/窗口） ----
        public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int nMaxCount);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);

        private static readonly string[] BrowserNames = new string[] { "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "360se", "360chrome", "360chromex", "qqbrowser", "sogouexplorer", "quark", "iexplore" };

        // 枚举所有可见的浏览器顶层窗口（Edge/Chrome 等 Chromium 内核窗口类名 Chrome_WidgetWin_1）
        public static System.Collections.Generic.List<IntPtr> ListBrowserWindows()
        {
            System.Collections.Generic.List<IntPtr> list = new System.Collections.Generic.List<IntPtr>();
            EnumProc cb = delegate(IntPtr h, IntPtr l)
            {
                try
                {
                    if (!IsWindowVisible(h)) return true;
                    StringBuilder cn = new StringBuilder(128);
                    GetClassName(h, cn, cn.Capacity);
                    if (cn.ToString() != "Chrome_WidgetWin_1") return true;
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (pid == 0) return true;
                    Process p = Process.GetProcessById((int)pid);
                    string pn = (p.ProcessName ?? "").ToLowerInvariant();
                    bool isBrowser = false;
                    foreach (string bn in BrowserNames) { if (pn == bn || pn == bn + ".exe") { isBrowser = true; break; } }
                    if (!isBrowser) return true;
                    list.Add(h);
                    return true;
                }
                catch { return true; }
            };
            try { EnumWindows(cb, IntPtr.Zero); } catch { }
            GC.KeepAlive(cb);
            return list;
        }

        // 在所有浏览器窗口的标签页里找标题包含 keyword 的标签（不管该标签是不是当前激活标签），
        // 找到就切到那个标签并把窗口提到前台，返回 true；这样重复点击也不会新开标签页。
        public static bool FocusStrataTab(string keyword)
        {
            try
            {
                System.Collections.Generic.List<IntPtr> wins = ListBrowserWindows();
                foreach (IntPtr win in wins)
                {
                    AutomationElement winEl = null;
                    try { winEl = AutomationElement.FromHandle(win); } catch { }
                    if (winEl == null) continue;
                    AutomationElement tabEl = null;
                    try
                    {
                        Condition cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem);
                        AutomationElementCollection tabs = winEl.FindAll(TreeScope.Descendants, cond);
                        for (int i = 0; i < tabs.Count; i++)
                        {
                            AutomationElement t = tabs[i];
                            string nm = "";
                            try { nm = t.Current.Name ?? ""; } catch { }
                            if (nm.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) { tabEl = t; break; }
                        }
                    }
                    catch { }
                    // 该窗口里没找到 Strata 标签，但窗口标题里本身就是 Strata（兜底）
                    if (tabEl == null)
                    {
                        StringBuilder sb = new StringBuilder(512);
                        GetWindowText(win, sb, sb.Capacity);
                        if (sb.ToString().IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    }
                    try { if (IsIconic(win)) ShowWindow(win, 9); } catch { } // SW_RESTORE
                    try { SetForegroundWindow(win); } catch { }
                    if (tabEl != null)
                    {
                        try
                        {
                            object pat;
                            if (tabEl.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat))
                                ((SelectionItemPattern)pat).Select();
                            else if (tabEl.TryGetCurrentPattern(InvokePattern.Pattern, out pat))
                                ((InvokePattern)pat).Invoke();
                        }
                        catch { }
                        try { tabEl.SetFocus(); } catch { }
                    }
                    return true;
                }
            }
            catch { }
            return false;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int nMaxCount);

        public static IntPtr FindStrataBrowserWindow(string titleKeyword)
        {
            IntPtr found = IntPtr.Zero;
            EnumProc cb = delegate(IntPtr h, IntPtr l)
            {
                try
                {
                    if (!IsWindowVisible(h)) return true;
                    StringBuilder sb = new StringBuilder(512);
                    GetWindowText(h, sb, sb.Capacity);
                    if (sb.Length == 0) return true;
                    string title = sb.ToString();
                    if (title.IndexOf(titleKeyword, StringComparison.OrdinalIgnoreCase) < 0) return true;
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (pid == 0) return true;
                    Process p = Process.GetProcessById((int)pid);
                    string pn = (p.ProcessName ?? "").ToLowerInvariant();
                    bool isBrowser = false;
                    foreach (string bn in BrowserNames) { if (pn == bn) { isBrowser = true; break; } }
                    if (!isBrowser) return true;
                    found = h;
                    return false;
                }
                catch { return true; }
            };
            try { EnumWindows(cb, IntPtr.Zero); } catch { }
            GC.KeepAlive(cb);
            return found;
        }
    }

    public static class Paths
    {
        public static string WidgetDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
        public static string Root { get { return Path.GetDirectoryName(WidgetDir); } }
        public static string MascotPng { get { return Path.Combine(WidgetDir, "mascot_256.png"); } }
        public static string StartCmd { get { return Path.Combine(Root, "start_qwen4.cmd"); } }
        public static string StopCmd { get { return Path.Combine(Root, "stop_qwen4.cmd"); } }
        public static string EngineLog { get { return Path.Combine(Path.Combine(Root, "logs"), "serve_engine.log"); } }
        public static string IniPath { get { return Path.Combine(WidgetDir, "widget.ini"); } }
        public static string BaseUrl { get { return "http://127.0.0.1:8080"; } }
        public static string HarnessExe { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\DeepSeek Harness\DeepSeek Harness.exe"); } }
    }

    public static class Settings
    {
        public static int IdleMinutes = 3;
        public static DateTime SnoozeUntil = DateTime.MinValue;
        public static int PosX = -1;
        public static int PosY = -1;
        // 左键单击打开的目标：web = 浏览器聊天页；harness = DeepSeek Harness 客户端
        public static string ClickAction = "web";
        // 监控告警阈值
        public static int RamWarnPct = 93;   // 系统内存占用 ≥ 该值：橙色告警
        public static int RamCritPct = 97;   // ≥ 该值：红色告警
        public static int TempWarnC = 80;    // GPU 温度 ≥ 该值（或 CPU ≥ CpuWarnPct）：小猫脸红流汗
        public static int TempCritC = 88;    // GPU 温度 ≥ 该值：红色告警
        public static int CpuWarnPct = 90;   // CPU 占用 ≥ 该值：计入过热告警

        public static void Load()
        {
            try
            {
                if (!File.Exists(Paths.IniPath)) return;
                foreach (string line in File.ReadAllLines(Paths.IniPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "clickAction") { ClickAction = (v == "harness") ? "harness" : "web"; continue; }
                    int iv;
                    if (!int.TryParse(v, out iv)) continue;
                    if (k == "idleMinutes") IdleMinutes = Math.Max(0, iv);
                    else if (k == "x") PosX = iv;
                    else if (k == "y") PosY = iv;
                    else if (k == "ramWarnPct") RamWarnPct = Math.Max(1, Math.Min(99, iv));
                    else if (k == "ramCritPct") RamCritPct = Math.Max(1, Math.Min(100, iv));
                    else if (k == "tempWarnC") TempWarnC = Math.Max(30, Math.Min(110, iv));
                    else if (k == "tempCritC") TempCritC = Math.Max(30, Math.Min(110, iv));
                    else if (k == "cpuWarnPct") CpuWarnPct = Math.Max(10, Math.Min(100, iv));
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("idleMinutes=" + IdleMinutes);
                sb.AppendLine("clickAction=" + ClickAction);
                sb.AppendLine("x=" + PosX);
                sb.AppendLine("y=" + PosY);
                sb.AppendLine("ramWarnPct=" + RamWarnPct);
                sb.AppendLine("ramCritPct=" + RamCritPct);
                sb.AppendLine("tempWarnC=" + TempWarnC);
                sb.AppendLine("tempCritC=" + TempCritC);
                sb.AppendLine("cpuWarnPct=" + CpuWarnPct);
                File.WriteAllText(Paths.IniPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    public class Poller
    {
        public volatile Snapshot Snap = new Snapshot();
        private ManualResetEvent stop = new ManualResetEvent(false);
        private Thread th;

        public void Start()
        {
            th = new Thread(Loop);
            th.IsBackground = true;
            th.Start();
        }

        public void Stop() { stop.Set(); }

        private static string Get(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Proxy = null;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return null; }
        }

        private static long MatchLong(string s, string pattern)
        {
            long v = 0;
            if (s == null) return 0;
            Match m = Regex.Match(s, pattern);
            if (m.Success) long.TryParse(m.Groups[1].Value, out v);
            return v;
        }

        private static double MatchDouble(string s, string pattern)
        {
            double v = 0;
            if (s == null) return 0;
            Match m = Regex.Match(s, pattern);
            if (m.Success) double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            return v;
        }

        private void Loop()
        {
            while (!stop.WaitOne(0))
            {
                Snapshot s = new Snapshot();
                try
                {
                    string h = Get(Paths.BaseUrl + "/health", 700);
                    if (h != null && Regex.IsMatch(h, "\"status\"\\s*:\\s*\"ok\""))
                    {
                        s.Online = true;
                        s.Loaded = Regex.IsMatch(h, "\"loaded\"\\s*:\\s*true");
                        string st = Get(Paths.BaseUrl + "/status", 700);
                        s.Busy = Regex.IsMatch(st ?? "", "\"busy\"\\s*:\\s*true");
                        s.Queued = (int)MatchLong(st, "\"queued\"\\s*:\\s*(\\d+)");
                        string mt = Get(Paths.BaseUrl + "/metrics", 900);
                        if (mt != null)
                        {
                            Match ml = Regex.Match(mt, "\"live\"\\s*:\\s*\\{([^}]*)\\}");
                            if (ml.Success)
                            {
                                string lv = ml.Groups[1].Value;
                                Match ms = Regex.Match(lv, "\"state\"\\s*:\\s*\"([^\"]*)\"");
                                if (ms.Success) s.LiveState = ms.Groups[1].Value;
                                s.TokS = MatchDouble(lv, "\"tok_s\"\\s*:\\s*([0-9.]+)");
                            }
                            // hardware 对象里有嵌套对象（gpu_pcie_bottleneck），不能用 [^}]* 截取，直接在整段 JSON 里匹配各字段
                            s.GpuUtil = MatchDouble(mt, "\"gpu_util\"\\s*:\\s*([0-9.]+)");
                            s.GpuUsed = MatchLong(mt, "\"gpu_mem_used\"\\s*:\\s*(\\d+)");
                            s.GpuTotal = MatchLong(mt, "\"gpu_mem_total\"\\s*:\\s*(\\d+)");
                            s.GpuTemp = MatchDouble(mt, "\"gpu_temp\"\\s*:\\s*([0-9.]+)");
                            s.CpuUtil = MatchDouble(mt, "\"cpu\"\\s*:\\s*([0-9.]+)");
                            s.RamUsed = MatchLong(mt, "\"ram_used\"\\s*:\\s*(\\d+)");
                            s.RamTotal = MatchLong(mt, "\"ram_total\"\\s*:\\s*(\\d+)");
                            s.ArenaMib = MatchLong(mt, "\"arena_mib\"\\s*:\\s*(\\d+)");
                            s.Slots = MatchLong(mt, "\"expert_slots\"\\s*:\\s*(\\d+)");
                            s.SlotsTotal = MatchLong(mt, "\"experts\"\\s*:\\s*(\\d+)");
                        }
                        try
                        {
                            foreach (Process p in Process.GetProcessesByName("strata"))
                            {
                                try { s.ModelRam += p.WorkingSet64; } catch { }
                                try { p.Dispose(); } catch { }
                            }
                        }
                        catch { }
                        if (s.ModelRam == 0 && s.ArenaMib > 0) s.ModelRam = s.ArenaMib * 1024L * 1024L;
                        try
                        {
                            if (File.Exists(Paths.EngineLog)) s.LastActivity = File.GetLastWriteTime(Paths.EngineLog);
                        }
                        catch { }
                    }
                }
                catch { }
                s.Updated = DateTime.Now;
                Snap = s;
                stop.WaitOne(1000);
            }
        }
    }

    public static class DrawUtil
    {
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            AddRoundRect(p, r, radius);
            return p;
        }

        public static void AddRoundRect(GraphicsPath p, RectangleF r, float radius)
        {
            float d = radius * 2f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
        }
    }

    // 奶油色卡通风右键菜单配色
    public class CuteColorTable : ProfessionalColorTable
    {
        private static readonly Color Cream = Color.FromArgb(255, 250, 236);
        private static readonly Color Ink = Color.FromArgb(18, 62, 68);
        public override Color ToolStripDropDownBackground { get { return Cream; } }
        public override Color ImageMarginGradientBegin { get { return Cream; } }
        public override Color ImageMarginGradientMiddle { get { return Cream; } }
        public override Color ImageMarginGradientEnd { get { return Cream; } }
        public override Color MenuBorder { get { return Ink; } }
        public override Color MenuItemBorder { get { return Ink; } }
        public override Color MenuItemSelected { get { return Color.FromArgb(214, 244, 232); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(214, 244, 232); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(200, 240, 225); } }
        public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(224, 246, 236); } }
        public override Color MenuItemPressedGradientMiddle { get { return Color.FromArgb(224, 246, 236); } }
        public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(224, 246, 236); } }
        public override Color SeparatorDark { get { return Color.FromArgb(190, 210, 205); } }
        public override Color SeparatorLight { get { return Cream; } }
    }

    public class CuteMenuRenderer : ToolStripProfessionalRenderer
    {
        public CuteMenuRenderer() : base(new CuteColorTable())
        {
            RoundedEdges = false;
        }
    }

    // 小气泡：ask=true 时空闲提醒（两个对称的卡通按钮）；ask=false 时只是小提示（启动中 / 出错）
}
