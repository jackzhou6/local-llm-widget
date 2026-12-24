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
    public class WidgetForm : Form
    {
        private const int W = 106;
        private const int H = 106;
        private const int CardW = 268;      // 悬停信息卡片宽度（展开在球左侧）

        private Poller poller = new Poller();
        private Bitmap mascot;
        private NotifyIcon tray;
        private Icon trayIcon;
        private System.Windows.Forms.Timer uiTimer;
        private float anim = 0f;
        private DateTime lastBusyLocal = DateTime.MinValue;
        private DateTime lastTipUpdate = DateTime.MinValue;
        private BubbleForm bubble;
        private bool bubbleAsk = false;       // 当前气泡是否是空闲提醒（带按钮）

        private bool mouseDown = false;
        private bool dragging = false;
        private Point downScreen;
        private Point formDownPos;
        private bool menuOpen = false;
        private DateTime lastTopCheck = DateTime.MinValue;
        private bool hoverShown = false;

        // 空闲提醒状态
        private bool reminderActive = false;
        private int reminderMinutes;
        private bool reminderStopping = false;   // 已点“关闭模型”，等待服务离线
        private DateTime reminderDoneAt = DateTime.MinValue;

        private DateTime pendingOpenUntil = DateTime.MinValue;
        // 球底胶囊轮换显示内存监控各项（避免把“多少G + 百分比”挤在一行）
        private int pillPhase = 0;
        private DateTime pillPhaseAt = DateTime.MinValue;

        // ===== M4：多模型切换 / 自动拉起 =====
        private readonly DateTime startedAt = DateTime.Now;
        private bool autoStartChecked = false;
        private string pendingSwitchTo = "";
        private DateTime pendingSwitchAt = DateTime.MinValue;

        public WidgetForm()
        {
            Text = "本地模型悬浮控制球";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(W, H);
            BackColor = Color.FromArgb(11, 30, 34);
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            try { if (File.Exists(Paths.MascotPng)) mascot = new Bitmap(Paths.MascotPng); } catch { mascot = null; }

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int px = Settings.PosX >= 0 ? Settings.PosX : wa.Right - W - 26;
            int py = Settings.PosY >= 0 ? Settings.PosY : wa.Bottom - H - 90;
            Location = ClampToScreens(new Point(px, py));
            UpdateShape();

            MouseDown += OnMouseDown2;
            MouseMove += OnMouseMove2;
            MouseUp += OnMouseUp2;
            MouseEnter += delegate
            {
                if (!reminderActive && !menuOpen && bubble == null && !mouseDown) SetHoverCard(true);
            };
            MouseLeave += delegate
            {
                if (hoverShown) SetHoverCard(false);
            };

            SetupTray();
            Shown += delegate { Native.KeepOnTop(this); };

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 150;
            uiTimer.Tick += OnTick;
            uiTimer.Start();
            poller.Start();
        }

        private Point ClampToScreens(Point p)
        {
            Rectangle wa = Screen.FromPoint(p).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(p.X, wa.Right - W));
            int y = Math.Max(wa.Top, Math.Min(p.Y, wa.Bottom - H));
            return new Point(x, y);
        }

        // 按当前形态（普通球 / 悬停卡展开）重建窗口的可见区域
        private void UpdateShape()
        {
            GraphicsPath gp = new GraphicsPath();
            if (hoverShown)
            {
                gp.AddEllipse(CardW + 1, 1, W - 2, H - 2);
                DrawUtil.AddRoundRect(gp, new RectangleF(2, 2, CardW - 4, H - 4), 16f);
            }
            else
            {
                gp.AddEllipse(1, 1, W - 2, H - 2);
            }
            Region old = Region;
            Region = new Region(gp);
            gp.Dispose();
            if (old != null) old.Dispose();
        }

        // 鼠标悬停时在球左侧展开一张信息卡（不再用系统 ToolTip，不会和右键菜单/提醒气泡互相遮挡）
        private void SetHoverCard(bool show)
        {
            if (reminderActive || bubble != null) show = false;
            if (show == hoverShown) return;
            if (show)
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                if (Location.X - CardW < wa.Left + 2) return; // 左侧没空间就不展开
                hoverShown = true;
                Size = new Size(W + CardW, H);
                Location = new Point(Location.X - CardW, Location.Y);
            }
            else
            {
                hoverShown = false;
                Size = new Size(W, H);
                Location = new Point(Location.X + CardW, Location.Y);
            }
            UpdateShape();
            Invalidate();
        }

        private void SetupTray()
        {
            try
            {
                trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                tray = new NotifyIcon();
                tray.Icon = trayIcon;
                tray.Text = "本地模型悬浮控制球";
                tray.Visible = true;
                tray.MouseDoubleClick += delegate { HandlePrimaryClick(); };
            }
            catch { tray = null; }
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new CuteMenuRenderer();
            m.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
            m.Padding = new Padding(4, 4, 4, 4);

            // 常用功能直接放一级
            ToolStripMenuItem miHarness = new ToolStripMenuItem("打开 DeepSeek Harness");
            miHarness.Click += delegate { OpenHarness(); };
            ToolStripMenuItem miOpen = new ToolStripMenuItem("打开聊天页面（浏览器）");
            miOpen.Click += delegate { OpenChat(); };
            ToolStripMenuItem miStart = new ToolStripMenuItem("启动模型服务");
            miStart.Click += delegate { StartService(false); };
            ToolStripMenuItem miStop = new ToolStripMenuItem("关闭模型服务（释放内存）");
            miStop.Click += delegate { StopService(); };

            // 不常用设置全部收进「设置」
            ToolStripMenuItem miSettings = new ToolStripMenuItem("设置");
            ToolStripMenuItem miClick = new ToolStripMenuItem("左键单击时打开");
            ToolStripMenuItem miClickWeb = new ToolStripMenuItem("浏览器聊天页面");
            miClickWeb.Click += delegate { Settings.ClickAction = "web"; Settings.Save(); };
            ToolStripMenuItem miClickHarness = new ToolStripMenuItem("DeepSeek Harness");
            miClickHarness.Click += delegate { Settings.ClickAction = "harness"; Settings.Save(); };
            miClick.DropDownItems.Add(miClickWeb);
            miClick.DropDownItems.Add(miClickHarness);
            miSettings.DropDownItems.Add(miClick);

            ToolStripMenuItem miIdle = new ToolStripMenuItem("空闲时提醒关闭");
            int[] mins = new int[] { 1, 3, 5, 10 };
            foreach (int mm in mins)
            {
                int mmc = mm;
                ToolStripMenuItem it = new ToolStripMenuItem(mmc + " 分钟无调用");
                it.Click += delegate { Settings.IdleMinutes = mmc; Settings.SnoozeUntil = DateTime.MinValue; Settings.Save(); };
                miIdle.DropDownItems.Add(it);
            }
            ToolStripMenuItem off = new ToolStripMenuItem("总是不提醒");
            off.Click += delegate { Settings.IdleMinutes = 0; Settings.SnoozeUntil = DateTime.MaxValue; Settings.Save(); };
            miIdle.DropDownItems.Add(off);
            miSettings.DropDownItems.Add(miIdle);

            miSettings.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem miAuto = new ToolStripMenuItem("开机自动启动控制球");
            miAuto.Click += delegate { ToggleStartup(); };
            miSettings.DropDownItems.Add(miAuto);
            ToolStripMenuItem miAutoStart = new ToolStripMenuItem("启动控制球时自动拉起当前模型");
            miAutoStart.Click += delegate { Settings.AutoStart = !Settings.AutoStart; Settings.Save(); };
            miSettings.DropDownItems.Add(miAutoStart);

            // 模型：选择 / 切换 / 添加本机其它引擎的模型（Ollama、llama.cpp、LM Studio、Strata…）
            ToolStripMenuItem miModels = new ToolStripMenuItem("模型");
            miModels.DropDownOpening += delegate { BuildModelsMenu(miModels); };

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出控制球");
            miExit.Click += delegate { ExitApp(); };

            m.Items.Add(miHarness);
            m.Items.Add(miOpen);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(miModels);
            m.Items.Add(miStart);
            m.Items.Add(miStop);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(miSettings);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(miExit);

            m.Opening += delegate
            {
                Snapshot s = poller.Snap;
                bool running = State() != "off";
                miStart.Enabled = !running;
                miStop.Enabled = running;
                miClickWeb.Checked = Settings.ClickAction == "web";
                miClickHarness.Checked = Settings.ClickAction == "harness";
                foreach (ToolStripItem it in miIdle.DropDownItems)
                {
                    ToolStripMenuItem tm = it as ToolStripMenuItem;
                    if (tm == null) continue;
                    if (tm.Text == "总是不提醒") tm.Checked = Settings.IdleMinutes == 0;
                    else tm.Checked = tm.Text.StartsWith(Settings.IdleMinutes + " 分钟");
                }
                miAuto.Checked = File.Exists(StartupShortcutPath());
                miAutoStart.Checked = Settings.AutoStart;
                string an = Settings.ActiveProfile.Name;
                miModels.Text = "模型：" + (an.Length > 10 ? an.Substring(0, 10) + "…" : an) + " ▸";
            };
            return m;
        }

        // 「模型」子菜单：列出 widget.ini 里所有 [model:xxx] 配置（当前选中打勾），
        // 下面附上本机扫描到、还没添加的引擎/模型（Ollama 的每个已下载模型一条）
        private void BuildModelsMenu(ToolStripMenuItem parent)
        {
            parent.DropDownItems.Clear();
            string active = Settings.ActiveProfile.Name;
            foreach (EngineProfile prof in Settings.Profiles)
            {
                EngineProfile pc = prof;
                bool isActive = prof.Name == active;
                string label = (isActive ? "● " : "○ ") + prof.Name;
                if (!string.IsNullOrEmpty(prof.LoadModel)) label += "  [" + prof.LoadModel + "]";
                ToolStripMenuItem it = new ToolStripMenuItem(label);
                it.Checked = isActive;
                it.Click += delegate { SwitchModel(pc); };
                parent.DropDownItems.Add(it);
            }
            parent.DropDownItems.Add(new ToolStripSeparator());

            List<EngineProfile> found = EngineDetector.DetectNew();
            if (found.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem("本机没有发现其它可添加的引擎");
                none.Enabled = false;
                parent.DropDownItems.Add(none);
            }
            else
            {
                foreach (EngineProfile cand in found)
                {
                    EngineProfile cc = cand;
                    ToolStripMenuItem it = new ToolStripMenuItem("＋ 添加并启动：" + cand.Name);
                    it.Click += delegate
                    {
                        EngineProfile added = new EngineProfile();
                        added.Name = cc.Name; added.Backend = cc.Backend; added.BaseUrl = cc.BaseUrl;
                        added.ProcessName = cc.ProcessName; added.StartScript = cc.StartScript; added.StopScript = cc.StopScript;
                        added.StartCommand = cc.StartCommand; added.StopCommand = cc.StopCommand; added.LoadModel = cc.LoadModel;
                        added.LogPath = cc.LogPath; added.PageTitleKeyword = cc.PageTitleKeyword; added.LauncherExe = cc.LauncherExe;
                        added.ModelName = cc.ModelName;
                        if (Settings.FindProfile(added.Name) == null) Settings.Profiles.Add(added);
                        SwitchModel(added);
                    };
                    parent.DropDownItems.Add(it);
                }
            }
        }

        // 切换当前模型：存 activeModel → 清掉旧状态 → 1.5 秒后若还没在线就自动拉起它
        private void SwitchModel(EngineProfile p)
        {
            if (p == null) return;
            bool same = (p.Name == Settings.ActiveProfile.Name);
            if (!same)
            {
                Settings.ActiveModel = p.Name;
                Settings.SnoozeUntil = DateTime.MinValue;
                Settings.Save();
                CloseReminder(0);
                pendingOpenUntil = DateTime.MinValue;
                poller.Snap = new Snapshot(); // 立刻清空上一套模型的状态，避免张冠李戴
                pendingSwitchTo = p.Name;
                pendingSwitchAt = DateTime.Now.AddMilliseconds(1600);
            }
            else if (State() == "off")
            {
                pendingSwitchTo = p.Name;
                pendingSwitchAt = DateTime.Now;
            }
        }

        private static string StartupShortcutPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "本地模型悬浮控制球.lnk");
        }

        private void ToggleStartup()
        {
            try
            {
                string lnk = StartupShortcutPath();
                if (File.Exists(lnk)) { File.Delete(lnk); return; }
                string exe = Application.ExecutablePath;
                string ps = "$s=(New-Object -ComObject WScript.Shell).CreateShortcut('" + lnk.Replace("'", "''") + "');$s.TargetPath='" + exe.Replace("'", "''") + "';$s.WorkingDirectory='" + Paths.WidgetDir.Replace("'", "''") + "';$s.IconLocation='" + exe.Replace("'", "''") + ",0';$s.Save()";
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -WindowStyle Hidden -Command \"" + ps + "\"");
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch { }
        }

        private void ShowContextMenu()
        {
            if (hoverShown) SetHoverCard(false); // 右键时收起悬停卡，避免互相遮挡
            ContextMenuStrip m = BuildMenu();
            menuOpen = true;
            m.Closed += delegate { menuOpen = false; };
            m.Show(Cursor.Position);
        }

        private void ExitApp()
        {
            try { uiTimer.Stop(); poller.Stop(); } catch { }
            if (bubble != null) { try { bubble.Close(); } catch { } bubble = null; }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            Application.Exit();
        }

        private string State()
        {
            Snapshot s = poller.Snap;
            if (!s.Online) return "off";
            // Ollama 这类“服务常驻、模型可加载/卸载”的引擎：服务在但没加载模型 = 内存已释放，视为“未运行”
            if (string.Equals(poller.ActiveBackend, "ollama", StringComparison.OrdinalIgnoreCase) && !s.Loaded) return "off";
            if (s.Busy || s.Queued > 0 || s.LiveState == "generating" || s.LiveState == "reading") return "busy";
            return "idle";
        }

        private DateTime LastActivityTime()
        {
            Snapshot s = poller.Snap;
            DateTime t = s.LastActivity;
            if (lastBusyLocal > t) t = lastBusyLocal;
            if (t == DateTime.MinValue) t = s.Updated;
            return t;
        }

        // 系统内存占用百分比 0-100
        private double RamPct()
        {
            Snapshot s = poller.Snap;
            if (s.RamTotal <= 0) return 0;
            return Math.Max(0.0, Math.Min(100.0, s.RamUsed * 100.0 / s.RamTotal));
        }

        // 0 = 正常，1 = 偏高（橙），2 = 过高（红）
        private int WarnLevel()
        {
            Snapshot s = poller.Snap;
            if (!s.Online) return 0;
            int lv = 0;
            double ram = RamPct();
            if (ram >= Settings.RamCritPct) lv = 2;
            else if (ram >= Settings.RamWarnPct) lv = 1;
            if (s.GpuTemp >= Settings.TempCritC) lv = 2;
            else if (s.GpuTemp >= Settings.TempWarnC) lv = Math.Max(lv, 1);
            if (s.CpuUtil >= Settings.CpuWarnPct) lv = Math.Max(lv, 1);
            return lv;
        }

        private bool IsHot()
        {
            Snapshot s = poller.Snap;
            if (!s.Online) return false;
            return s.GpuTemp >= Settings.TempWarnC || s.CpuUtil >= Settings.CpuWarnPct;
        }

        private static string ShortIdleText(TimeSpan idle)
        {
            if (idle.TotalSeconds < 5) return "刚刚完成调用";
            if (idle.TotalMinutes < 1) return (int)idle.TotalSeconds + " 秒无调用";
            return (int)idle.TotalMinutes + " 分钟无调用";
        }

        private void OnTick(object sender, EventArgs e)
        {
            anim += 0.15f;
            string st = State();
            if (st == "busy") lastBusyLocal = DateTime.Now;
            DateTime now = DateTime.Now;
            // 球底胶囊轮换：每 6 秒切换一次
            if ((now - pillPhaseAt).TotalMilliseconds > 6000)
            {
                pillPhaseAt = now;
                pillPhase = (pillPhase + 1) % 5;
            }
            // 保持置顶：豆包桌面端等应用自身也可能是置顶窗口，会把鼠标悬浮球压到后面，所以定时重新置顶
            if (!menuOpen && !mouseDown && (now - lastTopCheck).TotalMilliseconds > 800)
            {
                lastTopCheck = now;
                Native.KeepOnTop(this);
                try { if (bubble != null && bubble.Visible) { Native.KeepOnTop(bubble); if (!mouseDown) PositionBubbleNextToBall(bubble); } } catch { }
            }
            if ((now - lastTipUpdate).TotalMilliseconds > 900)
            {
                lastTipUpdate = now;
                if (tray != null)
                {
                    string shortT;
                    if (st == "off") shortT = "控制球 · 未运行 · 单击启动";
                    else if (st == "busy") shortT = "控制球 · 正在生成" + (poller.Snap.TokS > 0 ? " " + poller.Snap.TokS.ToString("0") + " t/s" : "");
                    else if (reminderActive) shortT = "控制球 · 空闲 " + reminderMinutes + " 分钟 · 可关闭释放内存";
                    else shortT = "控制球 · 空闲 · 内存 " + RamPct().ToString("0") + "% · 模型 " + (poller.Snap.ModelRam / 1073741824.0).ToString("0.0") + "G";
                    if (shortT.Length > 62) shortT = shortT.Substring(0, 62);
                    try { tray.Text = shortT; } catch { }
                }
            }

            // 自动拉起当前模型（设置里打开「启动控制球时自动拉起当前模型」）：等轮询跑几轮后再判断
            if (!autoStartChecked && (now - startedAt).TotalSeconds > 7)
            {
                autoStartChecked = true;
                if (Settings.AutoStart && st == "off") StartService(true);
            }
            // 切换模型后：给轮询 1.6 秒看新模型在不在线，不在线就自动拉起
            if (pendingSwitchTo.Length > 0 && now >= pendingSwitchAt)
            {
                string target = pendingSwitchTo;
                pendingSwitchTo = "";
                if (target == Settings.ActiveProfile.Name && st == "off") StartService(true);
            }

            // 离线时点了左键：等待模型上线后自动打开目标
            if (pendingOpenUntil != DateTime.MinValue)
            {
                if (st != "off")
                {
                    pendingOpenUntil = DateTime.MinValue;
                    if (Settings.ClickAction == "harness") OpenHarness(); else OpenChat();
                }
                else if (now > pendingOpenUntil) pendingOpenUntil = DateTime.MinValue;
            }

            // 空闲提醒流程
            if (reminderActive)
            {
                if (reminderStopping)
                {
                    if (st == "off")
                    {
                        reminderStopping = false;
                        if (bubbleAsk && bubble != null) { bubble.ShowResult("已关闭，内存已释放 ✓"); reminderDoneAt = now.AddSeconds(2.6); }
                        else CloseReminder(0);
                    }
                    else if (now > reminderDoneAt) // 超时保护
                    {
                        reminderStopping = false;
                        reminderDoneAt = DateTime.MinValue;
                    }
                }
                else if (reminderDoneAt != DateTime.MinValue)
                {
                    if (now > reminderDoneAt) CloseReminder(0);
                }
                else if (st != "idle")
                {
                    CloseReminder(0); // 模型被调用或已离线，提醒没必要留着
                }
            }
            else if (st == "idle" && Settings.IdleMinutes > 0 && now >= Settings.SnoozeUntil
                     && !mouseDown && !menuOpen && !hoverShown && bubble == null)
            {
                TimeSpan idle = now - LastActivityTime();
                if (idle.TotalMinutes >= Settings.IdleMinutes) BeginReminder(idle);
            }
            Invalidate();
        }

        // ================= 空闲提醒：球变枯叶黄 + 球旁小气泡（两个对称卡通按钮） =================
        private void BeginReminder(TimeSpan idle)
        {
            if (reminderActive) return;
            if (hoverShown) SetHoverCard(false);
            Snapshot s = poller.Snap;
            double gb = s.ModelRam / 1073741824.0;
            int mins = Math.Max(1, (int)idle.TotalMinutes);
            string msg = "已经空闲 " + mins + " 分钟，模型没有被调用。\n要关闭它、释放约 " + gb.ToString("0") + " GB 内存吗？";
            reminderActive = true;
            reminderMinutes = mins;
            reminderStopping = false;
            reminderDoneAt = DateTime.MinValue;

            BubbleForm b = new BubbleForm(true, msg, mascot);
            bubble = b;
            bubbleAsk = true;
            b.CloseRequested += delegate
            {
                reminderStopping = true;
                reminderDoneAt = DateTime.Now.AddSeconds(12);
                b.ShowResult("正在关闭本地模型…");
                StopService();
            };
            b.SnoozeRequested += delegate
            {
                Settings.SnoozeUntil = DateTime.Now.AddMinutes(10);
                CloseReminder(0);
            };
            b.Finished += delegate
            {
                if (bubble == b) { bubble = null; bubbleAsk = false; }
                if (reminderActive)
                {
                    // 45 秒没操作被自动收起：5 分钟后再提醒
                    if (!reminderStopping && reminderDoneAt == DateTime.MinValue && Settings.SnoozeUntil < DateTime.Now)
                        Settings.SnoozeUntil = DateTime.Now.AddMinutes(5);
                    reminderActive = false;
                    reminderStopping = false;
                    reminderDoneAt = DateTime.MinValue;
                }
            };
            ShowBubbleNextToBall(b);
            b.TopMost = true;
        }

        private void CloseReminder(int snoozeMinutes)
        {
            reminderActive = false;
            reminderStopping = false;
            reminderDoneAt = DateTime.MinValue;
            if (snoozeMinutes > 0) Settings.SnoozeUntil = DateTime.Now.AddMinutes(snoozeMinutes);
            if (bubble != null)
            {
                BubbleForm b = bubble;
                bubble = null;
                bubbleAsk = false;
                try { b.Close(); } catch { }
            }
        }

        private void ShowBubbleNextToBall(BubbleForm b)
        {
            PositionBubbleNextToBall(b);
            b.Show();
        }

        // 按悬浮球当前位置计算气泡该放哪（球左侧，放不下就右侧，再夹到屏幕工作区内）
        private void PositionBubbleNextToBall(BubbleForm b)
        {
            Point p = this.Location;
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int bx = p.X - b.Width - 10;
            if (bx < wa.Left + 4) bx = p.X + W + 8;
            if (bx + b.Width > wa.Right - 4) bx = wa.Right - b.Width - 4;
            int by = p.Y + H / 2 - b.Height / 2;
            by = Math.Max(wa.Top + 4, Math.Min(by, wa.Bottom - b.Height - 4));
            b.Location = new Point(bx, by);
        }

        // ================= 小提示气泡（启动中 / 出错） =================
        private void ShowInfoBubble(string msg, int ms)
        {
            if (hoverShown) SetHoverCard(false);
            if (bubble != null) { try { bubble.Close(); } catch { } bubble = null; bubbleAsk = false; }
            BubbleForm b = new BubbleForm(false, msg, mascot);
            bubble = b;
            bubbleAsk = false;
            b.Finished += delegate { if (bubble == b) bubble = null; };
            ShowBubbleNextToBall(b);
            b.TopMost = true;
        }

        // ================= 打开目标 =================
        private void OpenChat()
        {
            if (State() == "off") { StartService(false); return; }
            // 1) 用 UI Automation 在所有浏览器窗口里找标题含关键词（默认 Strata，可在 widget.ini 的 pageTitleKeyword 改）的标签页
            //    （即使它不是当前激活标签也能找到），找到就把该标签选中并把窗口提到前台，不会新开标签页/窗口
            string keyword = poller.PageKeyword;
            if (string.IsNullOrEmpty(keyword)) keyword = Paths.PageTitleKeyword;
            if (keyword.Length > 0 && Native.FocusStrataTab(keyword)) return;
            // 2) 兜底：按窗口标题找
            IntPtr existing = keyword.Length > 0 ? Native.FindStrataBrowserWindow(keyword) : IntPtr.Zero;
            if (existing != IntPtr.Zero)
            {
                try
                {
                    if (Native.IsIconic(existing)) Native.ShowWindow(existing, 9); // SW_RESTORE
                    Native.SetForegroundWindow(existing);
                    return;
                }
                catch { }
            }
            // 3) 确实没有打开过，才用默认浏览器打开一次
            try { Process.Start(Paths.BaseUrl + "/"); } catch { }
        }

        private void OpenHarness()
        {
            try
            {
                string exe = Paths.HarnessExe;
                if (!File.Exists(exe))
                {
                    ShowInfoBubble("没找到 DeepSeek Harness：\n" + exe, 6000);
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.UseShellExecute = true;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                ShowInfoBubble("启动 DeepSeek Harness 失败：\n" + ex.Message, 6000);
            }
        }

        // 左键单击（或托盘双击）：在线 → 按设置打开 Harness / 浏览器页；离线 → 先启动模型，等上线后再打开目标
        private void HandlePrimaryClick()
        {
            if (State() != "off")
            {
                if (Settings.ClickAction == "harness") OpenHarness(); else OpenChat();
                return;
            }
            pendingOpenUntil = DateTime.Now.AddSeconds(120);
            StartService(false);
        }

        // 启动当前选中的模型：按这套配置的 startScript / startCommand / 引擎默认方式（Ollama 会自动 serve + 预热）
        private bool StartService(bool quiet)
        {
            if (State() != "off") return true;
            EngineProfile p = Settings.ActiveProfile;
            if (!EngineHub.Start(p))
            {
                ShowInfoBubble("「" + p.Name + "」还没有配置启动方式。\n请在 widget.ini 里给它写 startScript 或 startCommand。", 7000);
                return false;
            }
            if (!quiet)
            {
                if (Settings.ClickAction == "harness")
                    ShowInfoBubble("正在启动「" + p.Name + "」…\n上线后会自动打开 DeepSeek Harness。", 6000);
                else
                    ShowInfoBubble("正在启动「" + p.Name + "」…\n上线后点我打开聊天页面。", 6000);
            }
            return true;
        }

        // 关闭当前模型：按这套配置的 stopScript / stopCommand；Ollama 则调用引擎接口把模型从内存卸载
        private void StopService()
        {
            EngineProfile p = Settings.ActiveProfile;
            if (!EngineHub.Stop(p, poller.Snap.ModelId))
                ShowInfoBubble("「" + p.Name + "」还没有配置关闭方式。\n请在 widget.ini 里给它写 stopScript 或 stopCommand。", 6000);
        }

        // ================= 鼠标 =================
        private void OnMouseDown2(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { ShowContextMenu(); return; }
            if (e.Button != MouseButtons.Left) return;
            mouseDown = true;
            dragging = false;
            downScreen = Cursor.Position;
            formDownPos = Location;
        }

        private void OnMouseMove2(object sender, MouseEventArgs e)
        {
            if (!mouseDown) return;
            Point cur = Cursor.Position;
            int dx = cur.X - downScreen.X;
            int dy = cur.Y - downScreen.Y;
            if (!dragging && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)) dragging = true;
            if (dragging)
            {
                Point np = new Point(formDownPos.X + dx, formDownPos.Y + dy);
                Location = ClampToScreens(np);
                // 气泡（空闲提醒 / 提示）跟着球一起走
                if (bubble != null && bubble.Visible) PositionBubbleNextToBall(bubble);
            }
        }

        private void OnMouseUp2(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            bool wasDrag = dragging;
            mouseDown = false;
            dragging = false;
            if (wasDrag)
            {
                Settings.PosX = Location.X;
                Settings.PosY = Location.Y;
                Settings.Save();
                return;
            }
            HandlePrimaryClick();
        }

        // ================= 绘制 =================
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.Clear(BackColor);

            int ox = hoverShown ? CardW : 0;
            if (hoverShown) DrawHoverCard(g);

            string st = State();
            int warn = WarnLevel();
            double ramPct = RamPct();
            Snapshot s = poller.Snap;

            // 外圈 = 内存占用三色分段环：模型占用(薄荷绿) / 其他占用(天蓝) / 空闲内存(淡灰蓝)
            double total = s.RamTotal > 0 ? s.RamTotal : 1;
            double usedPct = Math.Max(0.0, Math.Min(100.0, s.RamUsed * 100.0 / total));
            double modelPct = Math.Max(0.0, Math.Min(usedPct, s.ModelRam * 100.0 / total));
            double otherPct = Math.Max(0.0, usedPct - modelPct);
            double freePct = Math.Max(0.0, 100.0 - usedPct);

            Color glowCol;
            if (warn >= 2) glowCol = Color.FromArgb(239, 68, 68);          // 红色告警
            else if (warn == 1) glowCol = Color.FromArgb(245, 158, 11);    // 橙色告警
            else if (st == "off") glowCol = Color.FromArgb(148, 163, 184); // 灰
            else if (st == "busy") glowCol = Color.FromArgb(56, 189, 248); // 天蓝
            else if (reminderActive) glowCol = Color.FromArgb(217, 169, 74); // 枯叶黄
            else glowCol = Color.FromArgb(52, 211, 153);                   // 薄荷绿

            // 图标胶囊：轮换显示内存占用（每 6 秒切一项，一次只显示一个，不挤）
            //   已用 25.2G → 已用 79% → 模型 16.8G → 其他 9.6G → 空闲 5.2G
            string label;
            if (st == "off") label = "未开";
            else if (st == "busy") label = s.TokS >= 1 ? s.TokS.ToString("0") + "t/s" : "忙";
            else
            {
                double usedGb = s.RamUsed / 1073741824.0;
                double modelGb = s.ModelRam / 1073741824.0;
                double otherGb = Math.Max(0.0, (s.RamUsed - s.ModelRam) / 1073741824.0);
                double freeGb = Math.Max(0.0, (s.RamTotal - s.RamUsed) / 1073741824.0);
                switch (pillPhase % 5)
                {
                    case 0: label = "已用 " + usedGb.ToString("0.0") + "G"; break;
                    case 1: label = "已用 " + usedPct.ToString("0") + "%"; break;
                    case 2: label = "模型 " + modelGb.ToString("0.0") + "G"; break;
                    case 3: label = "其他 " + otherGb.ToString("0.0") + "G"; break;
                    default: label = "空闲 " + freeGb.ToString("0.0") + "G"; break;
                }
            }

            DrawBall(g, ox + W / 2f, H / 2f, glowCol, st, label, modelPct, otherPct, freePct, warn, IsHot());
        }

        // 圆形悬浮球：
        //   外圈 = 三色内存分段环（模型 / 其他 / 空闲），从正上方顺时针；
        //   外发光颜色表示状态（薄荷绿空闲 / 天蓝忙碌 / 枯叶黄空闲提醒 / 橙红告警 / 灰未运行）；
        //   过热时小猫脸红 + 流汗。
        private void DrawBall(Graphics g, float cx, float cy, Color glowCol, string st, string label, double modelPct, double otherPct, double freePct, int warn, bool hot)
        {
            float pulse = st == "busy" || warn > 0 ? (float)(0.5 + 0.5 * Math.Sin(anim * (warn > 0 ? 2.0 : 1.0))) : 0.35f;
            int glowAlpha = (int)(36 + 75 * pulse);
            using (Pen glow = new Pen(Color.FromArgb(glowAlpha, glowCol), 10f))
                g.DrawEllipse(glow, cx - 48f, cy - 48f, 96f, 96f);

            // 底环（轨道）
            using (Pen track = new Pen(Color.FromArgb(50, 148, 163, 184), 5f))
                g.DrawEllipse(track, cx - 47.5f, cy - 47.5f, 95f, 95f);

            if (st != "off")
            {
                Color modelCol = Color.FromArgb(45, 212, 160);   // 模型占用：薄荷绿
                Color otherCol = Color.FromArgb(56, 189, 248);   // 其他占用：天蓝
                Color freeCol = Color.FromArgb(148, 163, 184);   // 空闲内存：淡灰蓝
                // 内存占用过高时，空闲段变橙/红提醒（模型段与其他段颜色保持不变）
                double ramPct2 = modelPct + otherPct;
                if (ramPct2 >= Settings.RamCritPct) freeCol = Color.FromArgb(239, 68, 68);
                else if (ramPct2 >= Settings.RamWarnPct) freeCol = Color.FromArgb(245, 158, 11);

                float start = -90f;
                float gap = 3.2f;
                start = DrawRingSegment(g, cx, cy, start, (float)(modelPct * 3.6), gap, modelCol);
                start = DrawRingSegment(g, cx, cy, start, (float)(otherPct * 3.6), gap, otherCol);
                start = DrawRingSegment(g, cx, cy, start, (float)(freePct * 3.6), gap, freeCol);
            }

            if (mascot != null)
            {
                g.DrawImage(mascot, cx - 38f, cy - 38f, 76f, 76f);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(6, 120, 90))) g.FillEllipse(b, cx - 38f, cy - 38f, 76f, 76f);
            }

            // 过热：脸红 + 流汗
            if (hot)
            {
                using (SolidBrush tint = new SolidBrush(Color.FromArgb(62, 255, 66, 48)))
                    g.FillEllipse(tint, cx - 36f, cy - 36f, 72f, 72f);
                float bob = (float)(Math.Sin(anim * 1.3) * 1.8);
                DrawSweatDrop(g, cx + 17f, cy - 20f + bob, 9f, 12f);
                DrawSweatDrop(g, cx + 26f, cy - 3f - bob, 6.5f, 9f);
            }

            if (st == "busy")
            {
                using (Pen spin = new Pen(Color.FromArgb(235, 255, 255, 255), 3.0f))
                {
                    spin.StartCap = LineCap.Round;
                    spin.EndCap = LineCap.Round;
                    float start = (anim * 46f) % 360f;
                    g.DrawArc(spin, cx - 47.5f, cy - 47.5f, 95f, 95f, start, 75f);
                }
            }
            if (st == "off")
            {
                using (SolidBrush veil = new SolidBrush(Color.FromArgb(110, 16, 24, 28)))
                    g.FillEllipse(veil, cx - 38f, cy - 38f, 76f, 76f);
            }

            if (label == null) return;
            using (Font bf = new Font("Microsoft YaHei UI", 7.2f, FontStyle.Bold, GraphicsUnit.Point))
            {
                SizeF ts = g.MeasureString(label, bf);
                float pw = ts.Width + 11f;
                float ph = 17f;
                RectangleF pill = new RectangleF(cx - pw / 2f, cy + 27f, pw, ph);
                using (GraphicsPath path = DrawUtil.RoundRect(pill, 8.5f))
                {
                    using (SolidBrush pb = new SolidBrush(Color.FromArgb(225, 9, 28, 32))) g.FillPath(pb, path);
                    using (Pen pp = new Pen(Color.FromArgb(170, glowCol), 1f)) g.DrawPath(pp, path);
                }
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(label, bf, Brushes.White, pill, sf);
                }
            }
        }

        // 画一段内存环：从 startDeg 开始顺时针画 angleDeg（两段之间留 gapDeg 空隙），返回下一段的起始角
        private static float DrawRingSegment(Graphics g, float cx, float cy, float startDeg, float angleDeg, float gapDeg, Color col)
        {
            float sweep = angleDeg - gapDeg;
            if (angleDeg > gapDeg + 0.4f && sweep > 0.4f)
            {
                using (Pen pen = new Pen(col, 5.5f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, cx - 47.5f, cy - 47.5f, 95f, 95f, startDeg + gapDeg / 2f, sweep);
                }
            }
            return startDeg + angleDeg;
        }

        // 卡通汗珠：上尖下圆的水滴
        private static void DrawSweatDrop(Graphics g, float x, float y, float w, float h)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(x + w * 0.5f, y, x + w * 0.95f, y + h * 0.45f, x + w * 0.98f, y + h * 0.72f, x + w * 0.5f, y + h);
                p.AddBezier(x + w * 0.5f, y + h, x + w * 0.02f, y + h * 0.72f, x + w * 0.05f, y + h * 0.45f, x + w * 0.5f, y);
                p.CloseFigure();
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(235, 125, 211, 252))) g.FillPath(fill, p);
                using (Pen outline = new Pen(Color.FromArgb(200, 14, 116, 144), 1.2f)) g.DrawPath(outline, p);
            }
            using (SolidBrush hi = new SolidBrush(Color.FromArgb(210, 255, 255, 255)))
                g.FillEllipse(hi, x + w * 0.28f, y + h * 0.52f, w * 0.22f, h * 0.18f);
        }

        // 悬停信息卡（奶油底 + 墨青描边 + 偏移阴影，画在球左侧）
        private void DrawHoverCard(Graphics g)
        {
            RectangleF card = new RectangleF(2, 2, CardW - 4, H - 4);
            using (GraphicsPath sp = DrawUtil.RoundRect(new RectangleF(card.X, card.Y + 3f, card.Width, card.Height), 16f))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(60, 10, 30, 34))) g.FillPath(sb, sp);
            using (GraphicsPath bp = DrawUtil.RoundRect(card, 16f))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 250, 236))) g.FillPath(bg, bp);
            using (GraphicsPath bp2 = DrawUtil.RoundRect(card, 16f))
            using (Pen ink = new Pen(Color.FromArgb(18, 62, 68), 2f)) g.DrawPath(ink, bp2);

            Snapshot s = poller.Snap;
            string st = State();
            int warn = WarnLevel();
            double ramPct = RamPct();
            Color dot;
            string statusLine;
            if (st == "off") { dot = Color.FromArgb(148, 163, 184); statusLine = "未运行 · 单击启动"; }
            else if (st == "busy")
            {
                dot = Color.FromArgb(56, 189, 248);
                statusLine = s.TokS >= 1 ? "正在生成 " + s.TokS.ToString("0.0") + " tok/s" : "正在处理请求";
            }
            else { dot = Color.FromArgb(52, 211, 153); statusLine = "空闲 · " + ShortIdleText(DateTime.Now - LastActivityTime()); }
            if (st != "off" && (s.GpuTemp >= Settings.TempWarnC || s.CpuUtil >= Settings.CpuWarnPct)) statusLine += " · 偏热";

            float x = 14f;
            // 标题：widget.ini 的 modelName，没写就用当前后端的默认名（如 Qwen4-35B-A3B 本地模型 / Ollama 本地模型）
            string title = poller.ModelTitle;
            if (string.IsNullOrEmpty(title)) title = Paths.ModelName;
            // 右上角小标签：当前接入的是哪家引擎的监控器（Strata / Ollama / llama.cpp server …）
            float titleW = CardW - x - 8f;
            string engTag = s.Online ? s.EngineName : "";
            if (engTag.Length > 0)
            {
                using (Font ef = new Font("Microsoft YaHei UI", 6.3f, FontStyle.Bold, GraphicsUnit.Point))
                {
                    SizeF es = g.MeasureString(engTag, ef);
                    float ew = es.Width + 3f;
                    RectangleF tagR = new RectangleF(CardW - ew - 7f, 4f, ew, 13f);
                    using (GraphicsPath tp = DrawUtil.RoundRect(tagR, 6.5f))
                    using (SolidBrush tbg = new SolidBrush(Color.FromArgb(214, 244, 232))) g.FillPath(tbg, tp);
                    using (StringFormat tfm = new StringFormat())
                    {
                        tfm.Alignment = StringAlignment.Center;
                        tfm.LineAlignment = StringAlignment.Center;
                        using (SolidBrush tfg = new SolidBrush(Color.FromArgb(15, 100, 96)))
                            g.DrawString(engTag, ef, tfg, tagR, tfm);
                    }
                    titleW = CardW - x - ew - 14f;
                }
            }
            using (Font tf = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Bold, GraphicsUnit.Point))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(15, 100, 96)))
            using (StringFormat tsf = new StringFormat())
            {
                tsf.FormatFlags = StringFormatFlags.NoWrap;
                tsf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(title, tf, tb, new RectangleF(x, 3f, titleW, 16f), tsf);
            }
            using (Font bf = new Font("Microsoft YaHei UI", 7.3f, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush txt = new SolidBrush(Color.FromArgb(30, 58, 62)))
            {
                float y = 21f;
                using (SolidBrush db = new SolidBrush(dot)) g.FillEllipse(db, x + 1f, y + 5f, 8f, 8f);
                g.DrawString(statusLine, bf, txt, x + 14f, y);
                y += 17f;
                if (st != "off")
                {
                    // 系统内存
                    Color ramCol = ramPct >= Settings.RamCritPct ? Color.FromArgb(200, 30, 30)
                                 : (ramPct >= Settings.RamWarnPct ? Color.FromArgb(180, 95, 5) : Color.FromArgb(30, 58, 62));
                    using (SolidBrush rb = new SolidBrush(ramCol))
                        g.DrawString("系统内存 " + ramPct.ToString("0") + "% · " + (s.RamUsed / 1073741824.0).ToString("0.0") + "/" + (s.RamTotal / 1073741824.0).ToString("0.0") + " GB", bf, rb, x, y);
                    y += 16f;
                    // 显存 + 温度
                    Color gpuCol = s.GpuTemp >= Settings.TempCritC ? Color.FromArgb(200, 30, 30)
                                : (s.GpuTemp >= Settings.TempWarnC ? Color.FromArgb(180, 95, 5) : Color.FromArgb(30, 58, 62));
                    using (SolidBrush gb2 = new SolidBrush(gpuCol))
                        g.DrawString("显存 " + (s.GpuUsed / 1073741824.0).ToString("0.0") + "/" + (s.GpuTotal / 1073741824.0).ToString("0.0") + " GB · " + s.GpuTemp.ToString("0") + "°C · " + s.GpuUtil.ToString("0") + "%", bf, gb2, x, y);
                    y += 16f;
                    // CPU + 模型内存
                    Color cpuCol = s.CpuUtil >= Settings.CpuWarnPct ? Color.FromArgb(180, 95, 5) : Color.FromArgb(30, 58, 62);
                    using (SolidBrush cb = new SolidBrush(cpuCol))
                        g.DrawString("CPU " + s.CpuUtil.ToString("0") + "% · 模型 " + (s.ModelRam / 1073741824.0).ToString("0.0") + " GB", bf, cb, x, y);
                    // 最后一行（小字）：这一轮指标来自哪家引擎的监控器 + 当前加载的模型 id
                    using (Font df = new Font("Microsoft YaHei UI", 6.2f, FontStyle.Regular, GraphicsUnit.Point))
                    using (SolidBrush dsb = new SolidBrush(Color.FromArgb(105, 130, 132)))
                    using (StringFormat dsf = new StringFormat())
                    {
                        dsf.FormatFlags = StringFormatFlags.NoWrap;
                        dsf.Trimming = StringTrimming.EllipsisCharacter;
                        string srcLine = "监控 " + s.DataSource;
                        if (!string.IsNullOrEmpty(s.ModelId)) srcLine += " · " + s.ModelId;
                        g.DrawString(srcLine, df, dsb, new RectangleF(x, 86f, CardW - x - 8f, 12f), dsf);
                    }
                }
                else
                {
                    g.DrawString("单击控制球启动模型服务", bf, txt, x, y);
                }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { uiTimer.Stop(); poller.Stop(); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (trayIcon != null) { try { trayIcon.Dispose(); } catch { } }
            base.OnFormClosed(e);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created = false;
            using (Mutex mutex = new Mutex(true, "Qwen4LocalWidget_SingleInstance_v1", out created))
            {
                if (!created) return;
                try { Native.SetProcessDPIAware(); } catch { }
                Settings.Load();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new WidgetForm());
            }
        }
    }
}
