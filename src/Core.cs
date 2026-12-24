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
        // ===== M4：来自引擎自带监控器的数据 =====
        public long ModelVram;          // 引擎自报的显存占用（如 Ollama /api/ps 的 size_vram）
        public string ModelId = "";     // 引擎当前加载的模型 id（Strata: health.model；Ollama: ps.name；llama.cpp/OpenAI: /v1/models）
        public string EngineName = "";  // 当前接入的是哪家的监控器（Strata / Ollama / llama.cpp server ...）
        public string DataSource = "";  // 这轮指标实际的数据来源说明（悬停卡最后一行显示）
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
        public static string IniPath { get { return Path.Combine(WidgetDir, "widget.ini"); } }

        // 环境变量展开（%LOCALAPPDATA% 这类写法也能用）
        public static string Expand(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            return Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
        }

        // 配置里写相对路径时，一律相对安装根目录（widget 的上一级），换盘符也能用
        public static string Resolve(string configured, string fallbackRel)
        {
            string e = Expand(configured);
            if (e.Length == 0) e = Expand(fallbackRel);
            if (e.Length == 0) return "";
            if (!Path.IsPathRooted(e)) e = Path.Combine(Root, e);
            return e;
        }

        // 当前生效的模型配置（右键菜单「模型」里切换的就是它）
        public static EngineProfile Profile { get { return Settings.ActiveProfile; } }

        // 某套模型配置的启动 / 关闭脚本；配了 startCommand / stopCommand 时不走脚本。
        // 只有“默认”配置（老格式）或 strata/auto 后端才会在没写脚本时回退到 start_qwen4.cmd / stop_qwen4.cmd
        public static string StartCmdFor(EngineProfile p)
        {
            if (p == null) return "";
            if (!string.IsNullOrEmpty((p.StartCommand ?? "").Trim())) return "";
            string s = Expand(p.StartScript);
            if (s.Length > 0) return Resolve(s, "");
            string b = BackendCatalog.Normalize(p.Backend);
            if (p.IsDefault || b == "strata" || b == "auto") return Resolve("", @"start_qwen4.cmd");
            return "";
        }

        public static string StopCmdFor(EngineProfile p)
        {
            if (p == null) return "";
            if (!string.IsNullOrEmpty((p.StopCommand ?? "").Trim())) return "";
            string s = Expand(p.StopScript);
            if (s.Length > 0) return Resolve(s, "");
            string b = BackendCatalog.Normalize(p.Backend);
            if (p.IsDefault || b == "strata" || b == "auto") return Resolve("", @"stop_qwen4.cmd");
            return "";
        }

        public static string StartCmd { get { return StartCmdFor(Profile); } }
        public static string StopCmd { get { return StopCmdFor(Profile); } }

        public static string BaseUrlFor(EngineProfile p)
        {
            if (p == null) return BackendCatalog.DefaultBaseUrl("auto");
            string u = Expand(p.BaseUrl);
            if (u.Length == 0) u = BackendCatalog.DefaultBaseUrl(p.Backend);
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) u = "http://" + u;
            return u.TrimEnd('/');
        }

        public static string BaseUrl { get { return BaseUrlFor(Profile); } }

        public static string EngineLogFor(EngineProfile p)
        {
            if (p == null) return "";
            return Resolve(p.LogPath, BackendCatalog.DefaultLogPath(p.Backend));
        }

        public static string EngineLog { get { return EngineLogFor(Profile); } }

        public static string HarnessExeFor(EngineProfile p)
        {
            return Resolve(p == null ? "" : p.LauncherExe, @"%LOCALAPPDATA%\Programs\DeepSeek Harness\DeepSeek Harness.exe");
        }

        public static string HarnessExe { get { return HarnessExeFor(Profile); } }

        public static string PageKeywordFor(EngineProfile p)
        {
            if (p == null) return "";
            string k = (p.PageTitleKeyword ?? "").Trim();
            return k.Length > 0 ? k : BackendCatalog.DefaultPageKeyword(p.Backend);
        }

        public static string PageTitleKeyword { get { return PageKeywordFor(Profile); } }

        public static string ModelNameFor(EngineProfile p)
        {
            if (p == null) return "";
            string n = (p.ModelName ?? "").Trim();
            return n.Length > 0 ? n : BackendCatalog.DefaultModelName(p.Backend);
        }

        public static string ModelName { get { return ModelNameFor(Profile); } }

        public static string ProcessNameFor(EngineProfile p)
        {
            if (p == null) return "";
            string n = (p.ProcessName ?? "").Trim();
            if (n.Length == 0) n = BackendCatalog.DefaultProcess(p.Backend);
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            return n;
        }

        public static string ProcessName { get { return ProcessNameFor(Profile); } }
    }

    // ===== M4：一套「模型配置」= 一个引擎（或同一引擎里的某个模型）=====
    // widget.ini 里每个 [model:名字] 段对应一个 EngineProfile；右键菜单「模型」里可以选择 / 切换 / 启动
    public class EngineProfile
    {
        public string Name = "默认";
        public string Backend = "auto";      // auto | strata | ollama | llamacpp | lmstudio | vllm | openai
        public string BaseUrl = "";
        public string ProcessName = "";
        public string StartScript = "";
        public string StopScript = "";
        public string StartCommand = "";     // 没有脚本的引擎直接跑的命令（隐藏窗口），如 "ollama.exe" serve
        public string StopCommand = "";
        public string LoadModel = "";        // 引擎内要加载的模型 id（Ollama 的 name:tag；留空 = 引擎默认/当前已加载）
        public string LogPath = "";
        public string PageTitleKeyword = "";
        public string LauncherExe = "";
        public string ModelName = "";
        public bool IsDefault = false;       // widget.ini 顶层那套老格式配置
    }

    public static class Settings
    {
        public static int IdleMinutes = 3;
        public static DateTime SnoozeUntil = DateTime.MinValue;
        public static int PosX = -1;
        public static int PosY = -1;
        // 左键单击打开的目标：web = 浏览器聊天页；harness = 启动器（默认 DeepSeek Harness）
        public static string ClickAction = "web";
        // 监控告警阈值
        public static int RamWarnPct = 93;   // 系统内存占用 ≥ 该值：橙色告警
        public static int RamCritPct = 97;   // ≥ 该值：红色告警
        public static int TempWarnC = 80;    // GPU 温度 ≥ 该值（或 CPU ≥ CpuWarnPct）：小猫脸红流汗
        public static int TempCritC = 88;    // GPU 温度 ≥ 该值：红色告警
        public static int CpuWarnPct = 90;   // CPU 占用 ≥ 该值：计入过热告警

        // ===== M4：多模型配置（widget.ini 里 [model:名字] 段，全部外置，换模型不改代码）=====
        public static List<EngineProfile> Profiles = new List<EngineProfile>();
        public static string ActiveModel = "";   // 当前选中的配置名（存 activeModel=）
        public static bool AutoStart = false;    // 启动控制球时，若当前模型未运行就自动拉起它

        // 顶层（没有 [model:] 段的老格式，或 [model:默认]）
        private static EngineProfile defaultProfile = new EngineProfile();

        private static void EnsureDefault()
        {
            if (defaultProfile == null) defaultProfile = new EngineProfile();
            defaultProfile.Name = "默认";
            defaultProfile.IsDefault = true;
            if (Profiles.Count == 0) Profiles.Add(defaultProfile);
        }

        public static EngineProfile FindProfile(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (EngineProfile p in Profiles) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        public static EngineProfile ActiveProfile
        {
            get
            {
                if (Profiles.Count == 0) EnsureDefault();
                EngineProfile p = FindProfile(ActiveModel);
                return p != null ? p : Profiles[0];
            }
        }

        private static void ApplyModelKey(EngineProfile p, string k, string v)
        {
            if (p == null) return;
            if (k == "backend") p.Backend = BackendCatalog.Normalize(v);
            else if (k == "baseUrl") p.BaseUrl = v;
            else if (k == "processName") p.ProcessName = v;
            else if (k == "startScript") p.StartScript = v;
            else if (k == "stopScript") p.StopScript = v;
            else if (k == "startCommand") p.StartCommand = v;
            else if (k == "stopCommand") p.StopCommand = v;
            else if (k == "loadModel") p.LoadModel = v;
            else if (k == "logPath") p.LogPath = v;
            else if (k == "pageTitleKeyword") p.PageTitleKeyword = v;
            else if (k == "launcherExe") p.LauncherExe = v;
            else if (k == "modelName") p.ModelName = v;
        }

        public static void Load()
        {
            defaultProfile = new EngineProfile();
            defaultProfile.Name = "默认";
            defaultProfile.IsDefault = true;
            List<EngineProfile> sections = new List<EngineProfile>();
            EngineProfile cur = null;
            bool legacyTouched = false;
            string active = "";
            try
            {
                if (File.Exists(Paths.IniPath))
                {
                    foreach (string raw in File.ReadAllLines(Paths.IniPath))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                        // [model:名字] 开始一段新的模型配置
                        if (line.StartsWith("[") && line.EndsWith("]"))
                        {
                            string nm = line.Substring(1, line.Length - 2).Trim();
                            if (nm.StartsWith("model:", StringComparison.OrdinalIgnoreCase)) nm = nm.Substring(6).Trim();
                            if (nm.Length == 0) { cur = null; continue; }
                            if (string.Equals(nm, "默认", StringComparison.Ordinal)) { cur = defaultProfile; legacyTouched = true; continue; }
                            cur = new EngineProfile();
                            cur.Name = nm;
                            sections.Add(cur);
                            continue;
                        }
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();
                        // 全局配置
                        if (k == "activeModel") { active = v; continue; }
                        if (k == "autoStart") { AutoStart = (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)); continue; }
                        if (k == "clickAction") { ClickAction = (v == "harness") ? "harness" : "web"; continue; }
                        int iv;
                        if (int.TryParse(v, out iv))
                        {
                            if (k == "idleMinutes") { IdleMinutes = Math.Max(0, iv); continue; }
                            if (k == "x") { PosX = iv; continue; }
                            if (k == "y") { PosY = iv; continue; }
                            if (k == "ramWarnPct") { RamWarnPct = Math.Max(1, Math.Min(99, iv)); continue; }
                            if (k == "ramCritPct") { RamCritPct = Math.Max(1, Math.Min(100, iv)); continue; }
                            if (k == "tempWarnC") { TempWarnC = Math.Max(30, Math.Min(110, iv)); continue; }
                            if (k == "tempCritC") { TempCritC = Math.Max(30, Math.Min(110, iv)); continue; }
                            if (k == "cpuWarnPct") { CpuWarnPct = Math.Max(10, Math.Min(100, iv)); continue; }
                        }
                        // 模型配置键：写在 [model:] 段里就归那段，写在顶层就归“默认”配置
                        ApplyModelKey(cur != null ? cur : defaultProfile, k, v);
                        if (cur == null) legacyTouched = true;
                    }
                }
            }
            catch { }
            Profiles = new List<EngineProfile>();
            if (legacyTouched || sections.Count == 0) Profiles.Add(defaultProfile);
            foreach (EngineProfile sec in sections)
                if (FindProfile(sec.Name) == null) Profiles.Add(sec);
            if (Profiles.Count == 0) { defaultProfile.IsDefault = true; Profiles.Add(defaultProfile); }
            if (FindProfile(active) == null) active = Profiles[0].Name;
            ActiveModel = active;
        }

        public static void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 本地模型悬浮控制球 配置（改完重启生效）");
                sb.AppendLine("# 顶层：全局设置 + 当前选中的模型（右键菜单「模型」里切换，改的就是 activeModel）");
                sb.AppendLine("activeModel=" + ActiveModel);
                sb.AppendLine("autoStart=" + (AutoStart ? "1" : "0"));
                sb.AppendLine("idleMinutes=" + IdleMinutes);
                sb.AppendLine("clickAction=" + ClickAction);
                sb.AppendLine("x=" + PosX);
                sb.AppendLine("y=" + PosY);
                sb.AppendLine("ramWarnPct=" + RamWarnPct);
                sb.AppendLine("ramCritPct=" + RamCritPct);
                sb.AppendLine("tempWarnC=" + TempWarnC);
                sb.AppendLine("tempCritC=" + TempCritC);
                sb.AppendLine("cpuWarnPct=" + CpuWarnPct);
                sb.AppendLine();
                sb.AppendLine("# ---------- 模型配置：每个 [model:名字] 段是一套引擎 / 一个模型 ----------");
                sb.AppendLine("# backend     ：auto | strata | ollama | llamacpp | lmstudio | vllm | openai");
                sb.AppendLine("# baseUrl     ：服务地址，留空按后端默认端口；auto 且留空时依次探测 8080/11434/1234/8000");
                sb.AppendLine("# processName ：引擎进程名（统计模型内存）；留空按后端默认");
                sb.AppendLine("# startScript / stopScript：启动 / 关闭脚本（相对安装根目录或绝对路径）");
                sb.AppendLine("# startCommand / stopCommand：没有脚本时直接跑的隐藏命令行（如 ollama serve）");
                sb.AppendLine("# loadModel   ：该引擎里要加载的模型 id（如 Ollama 的 qwen3:8b），启动时用它做预热 / 关闭时用它卸载");
                sb.AppendLine("# logPath / pageTitleKeyword / launcherExe / modelName：同前（留空按后端默认）");
                if (Profiles.Count == 0) EnsureDefault();
                foreach (EngineProfile p in Profiles)
                {
                    sb.AppendLine();
                    sb.AppendLine("[model:" + p.Name + "]");
                    sb.AppendLine("backend=" + p.Backend);
                    sb.AppendLine("baseUrl=" + (p.BaseUrl ?? ""));
                    sb.AppendLine("processName=" + (p.ProcessName ?? ""));
                    sb.AppendLine("startScript=" + (p.StartScript ?? ""));
                    sb.AppendLine("stopScript=" + (p.StopScript ?? ""));
                    sb.AppendLine("startCommand=" + (p.StartCommand ?? ""));
                    sb.AppendLine("stopCommand=" + (p.StopCommand ?? ""));
                    sb.AppendLine("loadModel=" + (p.LoadModel ?? ""));
                    sb.AppendLine("logPath=" + (p.LogPath ?? ""));
                    sb.AppendLine("pageTitleKeyword=" + (p.PageTitleKeyword ?? ""));
                    sb.AppendLine("launcherExe=" + (p.LauncherExe ?? ""));
                    sb.AppendLine("modelName=" + (p.ModelName ?? ""));
                }
                File.WriteAllText(Paths.IniPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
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
