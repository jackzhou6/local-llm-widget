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
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Qwen4Widget
{
    // ================= 后端目录：每种本地模型服务的默认端口 / 进程名 / 日志 / 标签关键词 =================
    public static class BackendCatalog
    {
        public static string Normalize(string b)
        {
            b = (b ?? "").Trim().ToLowerInvariant();
            if (b == "llama.cpp" || b == "llama" || b == "llama-server" || b == "llamacpp-server" || b == "llama_cpp") return "llamacpp";
            if (b == "lm-studio" || b == "lmstudio") return "lmstudio";
            if (b == "openai-compatible" || b == "generic" || b == "openai" || b == "openai_compat") return "openai";
            if (b == "strata" || b == "ollama" || b == "vllm" || b == "auto") return b;
            return "auto";
        }

        public static string DefaultBaseUrl(string b)
        {
            switch (Normalize(b))
            {
                case "ollama": return "http://127.0.0.1:11434";
                case "lmstudio": return "http://127.0.0.1:1234";
                case "vllm": return "http://127.0.0.1:8000";
                case "openai": return "http://127.0.0.1:8000";
                default: return "http://127.0.0.1:8080";
            }
        }

        public static string DefaultProcess(string b)
        {
            switch (Normalize(b))
            {
                case "ollama": return "ollama";
                case "llamacpp": return "llama-server";
                case "lmstudio": return "LM Studio";
                case "vllm": return "python";
                case "strata": return "strata";
                default: return "";
            }
        }

        public static string DefaultPageKeyword(string b)
        {
            switch (Normalize(b))
            {
                case "ollama": return "Ollama";
                case "llamacpp": return "llama.cpp";
                case "lmstudio": return "LM Studio";
                case "vllm": return "vLLM";
                case "openai": return "";
                default: return "Strata";
            }
        }

        public static string DefaultModelName(string b)
        {
            switch (Normalize(b))
            {
                case "ollama": return "Ollama 本地模型";
                case "llamacpp": return "llama.cpp 本地模型";
                case "lmstudio": return "LM Studio 本地模型";
                case "vllm": return "vLLM 本地模型";
                case "openai": return "OpenAI 兼容本地模型";
                default: return "Qwen4-35B-A3B 本地模型";
            }
        }

        public static string DefaultLogPath(string b)
        {
            switch (Normalize(b))
            {
                case "ollama": return @"%LOCALAPPDATA%\Ollama\server.log";
                case "llamacpp": return "";
                case "lmstudio": return "";
                case "vllm": return "";
                case "openai": return "";
                default: return @"logs\serve_engine.log";
            }
        }

        public static IBackendAdapter Create(string id, string baseUrl)
        {
            id = Normalize(id);
            if (id == "strata") return new StrataAdapter(baseUrl);
            if (id == "ollama") return new OllamaAdapter(baseUrl);
            if (id == "llamacpp") return new LlamaCppAdapter(baseUrl);
            if (id == "lmstudio") return new OpenAiCompatAdapter("lmstudio", "LM Studio", baseUrl, DefaultProcess("lmstudio"), DefaultPageKeyword("lmstudio"), DefaultModelName("lmstudio"));
            if (id == "vllm") return new OpenAiCompatAdapter("vllm", "vLLM", baseUrl, DefaultProcess("vllm"), DefaultPageKeyword("vllm"), DefaultModelName("vllm"));
            if (id == "openai") return new OpenAiCompatAdapter("openai", "OpenAI 兼容", baseUrl, DefaultProcess("openai"), DefaultPageKeyword("openai"), DefaultModelName("openai"));
            return null;
        }
    }

    // ================= 轻量 HTTP / JSON 取值助手 =================
    public static class J
    {
        public static string Get(string url, int timeoutMs)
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

        public static long Long(string s, string pattern)
        {
            long v = 0;
            if (s == null) return 0;
            Match m = Regex.Match(s, pattern);
            if (m.Success) long.TryParse(m.Groups[1].Value, out v);
            return v;
        }

        public static double Double(string s, string pattern)
        {
            double v = 0;
            if (s == null) return 0;
            Match m = Regex.Match(s, pattern);
            if (m.Success) double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            return v;
        }
    }

    // ================= 后端适配器接口（M2：换后端只换适配器，界面不动） =================
    public interface IBackendAdapter
    {
        string Id { get; }
        string DisplayName { get; }
        string DefaultProcess { get; }
        string DefaultPageKeyword { get; }
        string DefaultModelName { get; }
        // 探测服务并填充状态；在线返回 true
        bool Poll(Snapshot s);
    }

    // ---- Strata（Qwen4-35B-A3B / Control HTTP 网关）：/health /status /metrics ----
    public class StrataAdapter : IBackendAdapter
    {
        private string baseUrl;
        public StrataAdapter(string url) { baseUrl = url.TrimEnd('/'); }
        public string Id { get { return "strata"; } }
        public string DisplayName { get { return "Strata"; } }
        public string DefaultProcess { get { return "strata"; } }
        public string DefaultPageKeyword { get { return "Strata"; } }
        public string DefaultModelName { get { return "Qwen4-35B-A3B 本地模型"; } }

        public bool Poll(Snapshot s)
        {
            string h = J.Get(baseUrl + "/health", 700);
            if (h == null || !Regex.IsMatch(h, "\"status\"\\s*:\\s*\"ok\"")) return false;
            s.Online = true;
            s.Loaded = Regex.IsMatch(h, "\"loaded\"\\s*:\\s*true");
            string st = J.Get(baseUrl + "/status", 700);
            s.Busy = Regex.IsMatch(st ?? "", "\"busy\"\\s*:\\s*true");
            s.Queued = (int)J.Long(st, "\"queued\"\\s*:\\s*(\\d+)");
            string mt = J.Get(baseUrl + "/metrics", 900);
            if (mt != null)
            {
                Match ml = Regex.Match(mt, "\"live\"\\s*:\\s*\\{([^}]*)\\}");
                if (ml.Success)
                {
                    string lv = ml.Groups[1].Value;
                    Match ms = Regex.Match(lv, "\"state\"\\s*:\\s*\"([^\"]*)\"");
                    if (ms.Success) s.LiveState = ms.Groups[1].Value;
                    s.TokS = J.Double(lv, "\"tok_s\"\\s*:\\s*([0-9.]+)");
                }
                // hardware 对象里有嵌套对象（gpu_pcie_bottleneck），不能用 [^}]* 截取，直接在整段 JSON 里匹配各字段；
                // 这些值只作为 nvidia-smi / Windows API 取不到时的兜底
                s.GpuUtil = J.Double(mt, "\"gpu_util\"\\s*:\\s*([0-9.]+)");
                s.GpuUsed = J.Long(mt, "\"gpu_mem_used\"\\s*:\\s*(\\d+)");
                s.GpuTotal = J.Long(mt, "\"gpu_mem_total\"\\s*:\\s*(\\d+)");
                s.GpuTemp = J.Double(mt, "\"gpu_temp\"\\s*:\\s*([0-9.]+)");
                s.CpuUtil = J.Double(mt, "\"cpu\"\\s*:\\s*([0-9.]+)");
                s.RamUsed = J.Long(mt, "\"ram_used\"\\s*:\\s*(\\d+)");
                s.RamTotal = J.Long(mt, "\"ram_total\"\\s*:\\s*(\\d+)");
                s.ArenaMib = J.Long(mt, "\"arena_mib\"\\s*:\\s*(\\d+)");
                s.Slots = J.Long(mt, "\"expert_slots\"\\s*:\\s*(\\d+)");
                s.SlotsTotal = J.Long(mt, "\"experts\"\\s*:\\s*(\\d+)");
            }
            return true;
        }
    }

    // ---- Ollama：/api/ps 列出已加载模型及占用内存 ----
    public class OllamaAdapter : IBackendAdapter
    {
        private string baseUrl;
        public OllamaAdapter(string url) { baseUrl = url.TrimEnd('/'); }
        public string Id { get { return "ollama"; } }
        public string DisplayName { get { return "Ollama"; } }
        public string DefaultProcess { get { return "ollama"; } }
        public string DefaultPageKeyword { get { return "Ollama"; } }
        public string DefaultModelName { get { return "Ollama 本地模型"; } }

        public bool Poll(Snapshot s)
        {
            string ps = J.Get(baseUrl + "/api/ps", 900);
            if (ps == null)
            {
                // /api/ps 不可用：退一步用 /api/version 探活
                string v = J.Get(baseUrl + "/api/version", 600);
                if (v == null) return false;
                s.Online = true;
                return true;
            }
            s.Online = true;
            // models:[{ "name":"...", "size": 123456789, ... }]
            long total = 0;
            foreach (Match m in Regex.Matches(ps, "\"size\"\\s*:\\s*(\\d+)"))
            {
                long v;
                if (long.TryParse(m.Groups[1].Value, out v)) total += v;
            }
            s.ModelRam = total;
            s.Loaded = ps.IndexOf("\"name\"", StringComparison.Ordinal) >= 0;
            s.LiveState = s.Loaded ? "idle" : "none";
            // Ollama 没有 busy / token 速率接口：只显示在线 / 已加载 / 内存
            return true;
        }
    }

    // ---- llama.cpp server（llama-server）：/health + /slots + /metrics(Prometheus) ----
    public class LlamaCppAdapter : IBackendAdapter
    {
        private string baseUrl;
        private long lastPredTokens = -1;
        private DateTime lastPredAt = DateTime.MinValue;

        public LlamaCppAdapter(string url) { baseUrl = url.TrimEnd('/'); }
        public string Id { get { return "llamacpp"; } }
        public string DisplayName { get { return "llama.cpp server"; } }
        public string DefaultProcess { get { return "llama-server"; } }
        public string DefaultPageKeyword { get { return "llama.cpp"; } }
        public string DefaultModelName { get { return "llama.cpp 本地模型"; } }

        public bool Poll(Snapshot s)
        {
            string h = J.Get(baseUrl + "/health", 700);
            if (h == null || !Regex.IsMatch(h, "\"status\"\\s*:\\s*\"ok\"")) return false;
            s.Online = true;
            s.Loaded = true;

            int busySlots = 0, totalSlots = 0;
            string slots = J.Get(baseUrl + "/slots", 700);
            if (slots != null)
            {
                totalSlots = Regex.Matches(slots, "\"id\"\\s*:").Count;
                busySlots = Regex.Matches(slots, "\"is_processing\"\\s*:\\s*true").Count;
                s.Busy = busySlots > 0;
                s.Slots = busySlots;
                s.SlotsTotal = totalSlots;
            }

            string mt = J.Get(baseUrl + "/metrics", 900);
            if (mt != null)
            {
                // Prometheus 浮点文本：llamacpp:tokens_predicted_total 123.000000
                double pred = J.Double(mt, "llamacpp:tokens_predicted_total\\s+([0-9.eE+-]+)");
                long predNow = (long)pred;
                DateTime now = DateTime.Now;
                if (lastPredTokens >= 0 && predNow > lastPredTokens && lastPredAt != DateTime.MinValue)
                {
                    double dt = (now - lastPredAt).TotalSeconds;
                    if (dt > 0.2) s.TokS = (predNow - lastPredTokens) / dt;
                    s.Busy = true; // 计数增长也算忙（/slots 被禁用时的兜底）
                }
                lastPredTokens = predNow;
                lastPredAt = now;
            }
            s.LiveState = s.Busy ? "generating" : "idle";
            return true;
        }
    }

    // ---- LM Studio / vLLM / 任意 OpenAI 兼容服务：GET /v1/models 探活 ----
    public class OpenAiCompatAdapter : IBackendAdapter
    {
        private string id, display, baseUrl, proc, keyword, modelName;
        public OpenAiCompatAdapter(string id, string display, string url, string proc, string keyword, string modelName)
        {
            this.id = id; this.display = display; this.proc = proc; this.keyword = keyword; this.modelName = modelName;
            baseUrl = url.TrimEnd('/');
        }
        public string Id { get { return id; } }
        public string DisplayName { get { return display; } }
        public string DefaultProcess { get { return proc; } }
        public string DefaultPageKeyword { get { return keyword; } }
        public string DefaultModelName { get { return modelName; } }

        public bool Poll(Snapshot s)
        {
            string m = J.Get(baseUrl + "/v1/models", 800);
            if (m == null) return false;
            s.Online = true;
            // {"data":[{"id":"xxx",...}]}：有模型 id 视为已加载；空数组视为未加载
            int ids = Regex.Matches(m, "\"id\"\\s*:\\s*\"([^\"]+)\"").Count;
            s.Loaded = ids > 0;
            s.Busy = false;
            s.LiveState = ids > 0 ? "idle" : "none";
            return true;
        }
    }

    // ---- auto 模式：按 baseUrl 或常见默认端口识别后端 ----
    public static class BackendDetector
    {
        public static string DetectAt(string url)
        {
            url = (url ?? "").TrimEnd('/');
            if (url.Length == 0) return null;
            string h = J.Get(url + "/health", 600);
            if (h != null && Regex.IsMatch(h, "\"status\"\\s*:\\s*\"ok\""))
            {
                string mt = J.Get(url + "/metrics", 600);
                if (mt != null && Regex.IsMatch(mt, "\"live\"\\s*:")) return "strata";
                if (mt != null && mt.IndexOf("llamacpp:", StringComparison.OrdinalIgnoreCase) >= 0) return "llamacpp";
                string slots = J.Get(url + "/slots", 600);
                if (slots != null && slots.IndexOf("is_processing", StringComparison.OrdinalIgnoreCase) >= 0) return "llamacpp";
                return "strata";
            }
            string tags = J.Get(url + "/api/tags", 600);
            if (tags != null && tags.IndexOf("\"models\"", StringComparison.Ordinal) >= 0) return "ollama";
            string models = J.Get(url + "/v1/models", 600);
            if (models != null && models.IndexOf("\"data\"", StringComparison.Ordinal) >= 0) return "openai";
            return null;
        }

        public static IBackendAdapter Detect()
        {
            // 1) 用户显式写了 baseUrl：只在那个地址上识别
            if (!string.IsNullOrEmpty((Settings.BaseUrl ?? "").Trim()))
            {
                string b = DetectAt(Paths.BaseUrl);
                return b == null ? null : BackendCatalog.Create(b, Paths.BaseUrl);
            }
            // 2) 没写：按常见默认端口依次探测
            string[] candidates = new string[] { "http://127.0.0.1:8080", "http://127.0.0.1:11434", "http://127.0.0.1:1234", "http://127.0.0.1:8000" };
            foreach (string url in candidates)
            {
                string b = DetectAt(url);
                if (b != null) return BackendCatalog.Create(b, url);
            }
            return null;
        }
    }

    // ================= M3：系统指标不再依赖引擎 —— Windows API + nvidia-smi =================
    public static class SystemMetrics
    {
        [StructLayout(LayoutKind.Sequential)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME { public uint Low; public uint High; }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
        private static ulong ToUlong(FILETIME f) { return ((ulong)f.High << 32) | f.Low; }

        private static ulong prevIdle, prevKernel, prevUser;
        private static bool hasCpuPrev = false;
        private static double lastCpu = 0;

        // 物理内存：GlobalMemoryStatusEx，对所有后端通用
        public static void ReadRam(Snapshot s)
        {
            try
            {
                MEMORYSTATUSEX m = new MEMORYSTATUSEX();
                m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(m) && m.ullTotalPhys > 0)
                {
                    s.RamTotal = (long)m.ullTotalPhys;
                    s.RamUsed = (long)(m.ullTotalPhys - m.ullAvailPhys);
                }
            }
            catch { }
        }

        // CPU 占用率：两次 GetSystemTimes 的增量比
        public static void ReadCpu(Snapshot s)
        {
            try
            {
                FILETIME i, k, u;
                if (!GetSystemTimes(out i, out k, out u)) return;
                ulong idle = ToUlong(i), kernel = ToUlong(k), user = ToUlong(u);
                if (hasCpuPrev)
                {
                    ulong dIdle = idle - prevIdle, dKernel = kernel - prevKernel, dUser = user - prevUser;
                    ulong total = dKernel + dUser;
                    if (total > 0)
                    {
                        double busy = (double)(total - dIdle) * 100.0 / (double)total;
                        lastCpu = Math.Max(0.0, Math.Min(100.0, busy));
                    }
                }
                prevIdle = idle; prevKernel = kernel; prevUser = user; hasCpuPrev = true;
                s.CpuUtil = lastCpu;
            }
            catch { }
        }

        // GPU 温度 / 显存 / 利用率：nvidia-smi，每 3 秒最多查一次；查不到就 60 秒后再试
        private static DateTime lastGpuAt = DateTime.MinValue;
        private static DateTime gpuRetryAt = DateTime.MinValue;
        private static bool gpuOk = false;
        private static double gpuUtil = 0, gpuTemp = 0;
        private static long gpuUsed = 0, gpuTotal = 0;
        private static readonly object gpuLock = new object();

        public static void ReadGpu(Snapshot s)
        {
            try
            {
                lock (gpuLock)
                {
                    DateTime now = DateTime.Now;
                    if ((now - lastGpuAt).TotalMilliseconds >= 3000 && now >= gpuRetryAt)
                    {
                        lastGpuAt = now;
                        if (!QueryGpu()) gpuRetryAt = now.AddSeconds(60);
                    }
                }
            }
            catch { }
            if (gpuOk && gpuTotal > 0)
            {
                s.GpuUtil = gpuUtil;
                s.GpuTemp = gpuTemp;
                s.GpuUsed = gpuUsed;
                s.GpuTotal = gpuTotal;
            }
        }

        private static bool QueryGpu()
        {
            string line = RunNvidiaSmi("nvidia-smi");
            if (line == null)
            {
                string full = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
                if (File.Exists(full)) line = RunNvidiaSmi(full);
            }
            if (string.IsNullOrEmpty(line)) { gpuOk = false; return false; }
            try
            {
                // 多卡时取第一行（主显卡）
                string[] lines = line.Replace("\r", "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) { gpuOk = false; return false; }
                string[] parts = lines[0].Split(',');
                if (parts.Length < 4) { gpuOk = false; return false; }
                double util, memUsed, memTotal, temp;
                if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out util)) { gpuOk = false; return false; }
                if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out memUsed)) { gpuOk = false; return false; }
                if (!double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out memTotal)) { gpuOk = false; return false; }
                if (!double.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out temp)) { gpuOk = false; return false; }
                gpuUtil = util;
                gpuTemp = temp;
                gpuUsed = (long)(memUsed * 1024.0 * 1024.0);
                gpuTotal = (long)(memTotal * 1024.0 * 1024.0);
                gpuOk = true;
                return true;
            }
            catch { gpuOk = false; return false; }
        }

        private static string RunNvidiaSmi(string exe)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, "--query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return null;
                    Task<string> t = p.StandardOutput.ReadToEndAsync();
                    if (!t.Wait(1500))
                    {
                        try { p.Kill(); } catch { }
                        return null;
                    }
                    return t.Result;
                }
            }
            catch { return null; }
        }
    }

    // ================= 轮询器：适配器 + 系统指标 =================
    public class Poller
    {
        public volatile Snapshot Snap = new Snapshot();
        public volatile string ActiveBackend = "";
        public volatile string PageKeyword = "";
        public volatile string ModelTitle = "";
        private ManualResetEvent stop = new ManualResetEvent(false);
        private Thread th;
        private DateTime lastBusyAt = DateTime.MinValue;
        private DateTime lastDetectAt = DateTime.MinValue;

        public void Start()
        {
            th = new Thread(Loop);
            th.IsBackground = true;
            th.Start();
        }

        public void Stop() { stop.Set(); }

        private static long ProcessRam(string name)
        {
            long total = 0;
            if (string.IsNullOrEmpty(name)) return 0;
            try
            {
                foreach (Process p in Process.GetProcessesByName(name))
                {
                    try { total += p.WorkingSet64; } catch { }
                    try { p.Dispose(); } catch { }
                }
            }
            catch { }
            return total;
        }

        private void Loop()
        {
            IBackendAdapter cur = null;
            string curKey = "";
            while (!stop.WaitOne(0))
            {
                Snapshot s = new Snapshot();
                try
                {
                    string b = BackendCatalog.Normalize(Settings.Backend);
                    string baseUrl = Paths.BaseUrl;
                    string key = b + "|" + baseUrl;
                    if (cur != null && key != curKey) cur = null;
                    curKey = key;

                    if (b != "auto")
                    {
                        if (cur == null) cur = BackendCatalog.Create(b, baseUrl);
                    }
                    else if (cur == null && (DateTime.Now - lastDetectAt).TotalMilliseconds > 2500)
                    {
                        lastDetectAt = DateTime.Now;
                        cur = BackendDetector.Detect();
                    }

                    bool online = false;
                    if (cur != null) online = cur.Poll(s);
                    if (!online)
                    {
                        if (b == "auto") cur = null;
                        s.Online = false;
                        ActiveBackend = "";
                    }
                    else
                    {
                        ActiveBackend = cur.Id;

                        // M3：内存 / CPU 走 Windows API；GPU 走 nvidia-smi（失败则保留引擎自报的数值兜底）
                        SystemMetrics.ReadRam(s);
                        SystemMetrics.ReadCpu(s);
                        SystemMetrics.ReadGpu(s);

                        // 模型内存：引擎自报优先（Ollama /api/ps），否则按进程工作集
                        string pn = (Settings.ProcessName ?? "").Trim();
                        if (pn.Length == 0) pn = cur.DefaultProcess;
                        if (pn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) pn = pn.Substring(0, pn.Length - 4);
                        if (s.ModelRam <= 0) s.ModelRam = ProcessRam(pn);
                        if (s.ModelRam <= 0 && s.ArenaMib > 0) s.ModelRam = s.ArenaMib * 1024L * 1024L;

                        // 最后一次调用时间：日志文件修改时间 + 轮询观测到的忙碌时刻
                        if (s.Busy) lastBusyAt = DateTime.Now;
                        DateTime logAt = DateTime.MinValue;
                        try
                        {
                            // logPath 没写时按“当前实际识别到的后端”取默认日志（auto 模式下也能对）
                            string lp = Paths.Resolve(Settings.LogPath, BackendCatalog.DefaultLogPath(cur.Id));
                            if (!string.IsNullOrEmpty(lp) && File.Exists(lp)) logAt = File.GetLastWriteTime(lp);
                        }
                        catch { }
                        s.LastActivity = logAt > lastBusyAt ? logAt : lastBusyAt;

                        // 供界面使用的可配置文本（widget.ini 写了就用写的，没写用后端默认）
                        PageKeyword = !string.IsNullOrEmpty(Settings.PageTitleKeyword) ? Settings.PageTitleKeyword : cur.DefaultPageKeyword;
                        ModelTitle = !string.IsNullOrEmpty(Settings.ModelName) ? Settings.ModelName : cur.DefaultModelName;
                    }
                }
                catch { }
                s.Updated = DateTime.Now;
                Snap = s;
                stop.WaitOne(1000);
            }
        }
    }
}
