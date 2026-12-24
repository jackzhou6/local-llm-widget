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
            // 引擎监控器自报：当前加载的模型 id（如 qwen4-35b-a3b-ud-iq4_xs）
            Match mm = Regex.Match(h, "\"model\"\\s*:\\s*\"([^\"]+)\"");
            if (mm.Success) s.ModelId = mm.Groups[1].Value;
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
                // /api/ps 不可用（老版本 / 被占用）：退一步用 /api/version 探活
                string v = J.Get(baseUrl + "/api/version", 600);
                if (v == null) return false;
                s.Online = true;
                s.Loaded = true; // 老版本拿不到已加载列表，只能当“在线且已加载”
                return true;
            }
            s.Online = true;
            // models:[{ "name":"qwen3:8b", "size": 123456789, "size_vram": 123456789, ... }]
            long total = 0, vram = 0;
            foreach (Match m in Regex.Matches(ps, "\"size\"\\s*:\\s*(\\d+)"))
            {
                long v;
                if (long.TryParse(m.Groups[1].Value, out v)) total += v;
            }
            foreach (Match m in Regex.Matches(ps, "\"size_vram\"\\s*:\\s*(\\d+)"))
            {
                long v;
                if (long.TryParse(m.Groups[1].Value, out v)) vram += v;
            }
            s.ModelRam = total;
            s.ModelVram = vram;
            Match nm = Regex.Match(ps, "\"name\"\\s*:\\s*\"([^\"]+)\"");
            if (nm.Success) s.ModelId = nm.Groups[1].Value;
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

            // llama.cpp 的 /v1/models 里带当前加载的模型 id
            string vm = J.Get(baseUrl + "/v1/models", 500);
            if (vm != null)
            {
                Match mm = Regex.Match(vm, "\"id\"\\s*:\\s*\"([^\"]+)\"");
                if (mm.Success) s.ModelId = mm.Groups[1].Value;
            }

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
            // {"data":[{"id":"xxx",...}]}：有模型 id 视为已加载；空数组视为空闲（未加载）
            MatchCollection ids2 = Regex.Matches(m, "\"id\"\\s*:\\s*\"([^\"]+)\"");
            s.Loaded = ids2.Count > 0;
            if (s.Loaded) s.ModelId = ids2[0].Groups[1].Value;
            s.Busy = false;
            s.LiveState = ids2.Count > 0 ? "idle" : "none";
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

        // configuredBaseUrl：当前模型配置里 hand-written 的 baseUrl（空 = 没写，才去扫常见端口）
        public static IBackendAdapter Detect(string configuredBaseUrl)
        {
            // 1) 用户显式写了 baseUrl：只在那个地址上识别
            if (!string.IsNullOrEmpty((configuredBaseUrl ?? "").Trim()))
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

        public static bool ReadGpu(Snapshot s)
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
                return true;
            }
            return false;   // 没取到：保留引擎监控器自报的数值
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
            lastDetectAt = DateTime.MinValue;
            lastBusyAt = DateTime.MinValue;
            while (!stop.WaitOne(0))
            {
                Snapshot s = new Snapshot();
                try
                {
                    // M4：每次都看当前选中的是哪套模型配置（菜单里切换后 1 秒内生效）
                    EngineProfile p = Settings.ActiveProfile;
                    string b = BackendCatalog.Normalize(p.Backend);
                    string baseUrl = Paths.BaseUrlFor(p);
                    string key = p.Name + "|" + b + "|" + baseUrl;
                    if (cur != null && key != curKey) { cur = null; lastBusyAt = DateTime.MinValue; lastDetectAt = DateTime.MinValue; }
                    curKey = key;

                    if (b != "auto")
                    {
                        if (cur == null) cur = BackendCatalog.Create(b, baseUrl);
                    }
                    else if (cur == null && (DateTime.Now - lastDetectAt).TotalMilliseconds > 2500)
                    {
                        lastDetectAt = DateTime.Now;
                        cur = BackendDetector.Detect(p.BaseUrl);
                    }

                    bool online = false;
                    if (cur != null) online = cur.Poll(s);
                    // 界面用的文本：当前配置写了就用写的，没写用引擎默认（离线时也要有）
                    PageKeyword = !string.IsNullOrEmpty((p.PageTitleKeyword ?? "").Trim()) ? p.PageTitleKeyword.Trim()
                                : (online && cur != null ? cur.DefaultPageKeyword : BackendCatalog.DefaultPageKeyword(p.Backend));
                    ModelTitle = !string.IsNullOrEmpty((p.ModelName ?? "").Trim()) ? p.ModelName.Trim()
                                : (online && cur != null ? cur.DefaultModelName : BackendCatalog.DefaultModelName(p.Backend));

                    if (!online)
                    {
                        if (b == "auto") cur = null;
                        s.Online = false;
                        ActiveBackend = "";
                    }
                    else
                    {
                        ActiveBackend = cur.Id;

                        // M3：内存 / CPU 走 Windows API；GPU 走 nvidia-smi（失败则保留引擎监控器自报的数值兜底）
                        SystemMetrics.ReadRam(s);
                        SystemMetrics.ReadCpu(s);
                        bool smi = SystemMetrics.ReadGpu(s);

                        // 模型内存：引擎自报优先（Ollama /api/ps），否则按进程工作集（processName 按当前配置）
                        string pn = Paths.ProcessNameFor(p);
                        if (pn.Length == 0) pn = cur.DefaultProcess;
                        if (s.ModelRam <= 0) s.ModelRam = ProcessRam(pn);
                        if (s.ModelRam <= 0 && s.ArenaMib > 0) s.ModelRam = s.ArenaMib * 1024L * 1024L;

                        // 最后一次调用时间：日志文件修改时间 + 轮询观测到的忙碌时刻
                        if (s.Busy) lastBusyAt = DateTime.Now;
                        DateTime logAt = DateTime.MinValue;
                        try
                        {
                            // logPath 没写时按“当前实际识别到的后端”取默认日志（auto 模式下也能对）
                            string lp = Paths.Resolve(p.LogPath, BackendCatalog.DefaultLogPath(cur.Id));
                            if (!string.IsNullOrEmpty(lp) && File.Exists(lp)) logAt = File.GetLastWriteTime(lp);
                        }
                        catch { }
                        s.LastActivity = logAt > lastBusyAt ? logAt : lastBusyAt;

                        // M4：标注这一轮指标来自哪家监控器 —— 悬停卡最后一行显示
                        s.EngineName = cur.DisplayName;
                        string src = cur.DisplayName + "监控";
                        if (smi) src += " · nvidia-smi";
                        else if (s.GpuTemp > 0 || s.GpuTotal > 0) src += " · 引擎温度";
                        else src += " · Windows";
                        s.DataSource = src;
                    }
                }
                catch { }
                s.Updated = DateTime.Now;
                Snap = s;
                stop.WaitOne(1000);
            }
        }
    }

    // ================= M4：多引擎管理 —— 扫描本机已安装的引擎（Ollama / llama.cpp / LM Studio / Strata） =================
    public static class EngineDetector
    {
        private static string FindOnPath(string exeName)
        {
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string d in path.Split(';'))
                {
                    string dd = d.Trim().Trim('"');
                    if (dd.Length == 0) continue;
                    try { string f = Path.Combine(dd, exeName); if (File.Exists(f)) return f; } catch { }
                }
            }
            catch { }
            return "";
        }

        public static string FindOllamaExe()
        {
            try
            {
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Ollama\ollama.exe");
                if (File.Exists(local)) return local;
                string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Ollama\ollama.exe");
                if (File.Exists(pf)) return pf;
            }
            catch { }
            return FindOnPath("ollama.exe");
        }

        private static string FindLlamaCppExe()
        {
            return FindOnPath("llama-server.exe");
        }

        private static string FindLmsExe()
        {
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string a = Path.Combine(home, @".lmstudio\bin\lms.exe");
                if (File.Exists(a)) return a;
                string b = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"LM-Studio\lms.exe");
                if (File.Exists(b)) return b;
                string c = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"LM-Studio\LM Studio.exe");
                if (File.Exists(c)) return c;
            }
            catch { }
            return FindOnPath("lms.exe");
        }

        // Ollama 本机已下载的模型（扫 manifests 目录：纯文件系统操作，不启动进程、不联网）
        public static List<string> ListOllamaModels()
        {
            List<string> list = new List<string>();
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string root = Path.Combine(home, @".ollama\models\manifests\registry.ollama.ai\library");
                if (!Directory.Exists(root)) return list;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string name = Path.GetFileName(dir);
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        string tag = Path.GetFileName(f);
                        if (tag.StartsWith(".")) continue;
                        string full = (tag == "latest") ? name : name + ":" + tag;
                        if (!list.Contains(full)) list.Add(full);
                    }
                }
            }
            catch { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        // 扫描本机已安装、但还没写进 widget.ini 的引擎 / 模型，返回可直接添加的候选配置
        public static List<EngineProfile> DetectNew()
        {
            List<EngineProfile> found = new List<EngineProfile>();
            HashSet<string> have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (EngineProfile p in Settings.Profiles)
                have.Add(BackendCatalog.Normalize(p.Backend) + "|" + (p.LoadModel ?? "").Trim().ToLowerInvariant());

            // ---- Ollama：每个已下载模型一条配置（loading 时会自动 ollama serve + 预热该模型）----
            string ollama = FindOllamaExe();
            if (ollama.Length > 0)
            {
                List<string> models = ListOllamaModels();
                if (models.Count == 0)
                {
                    if (have.Add("ollama|"))
                    {
                        EngineProfile p = new EngineProfile();
                        p.Name = "Ollama（本机）";
                        p.Backend = "ollama";
                        p.ModelName = "Ollama 本地模型";
                        p.StartCommand = "\"" + ollama + "\" serve";
                        found.Add(p);
                    }
                }
                else
                {
                    foreach (string m in models)
                    {
                        if (!have.Add("ollama|" + m.ToLowerInvariant())) continue;
                        EngineProfile p = new EngineProfile();
                        p.Name = "Ollama · " + m;
                        p.Backend = "ollama";
                        p.LoadModel = m;
                        p.ModelName = "Ollama · " + m;
                        p.StartCommand = "\"" + ollama + "\" serve";
                        found.Add(p);
                    }
                }
            }

            // ---- llama.cpp server：有 llama-server.exe 就给个配置（启动命令要带模型路径，留给用户在 ini 里补）----
            string llama = FindLlamaCppExe();
            if (llama.Length > 0 && have.Add("llamacpp|"))
            {
                EngineProfile p = new EngineProfile();
                p.Name = "llama.cpp（本机）";
                p.Backend = "llamacpp";
                p.ModelName = "llama.cpp 本地模型";
                found.Add(p);
            }

            // ---- LM Studio：有 lms.exe 就能 lms server start ----
            string lms = FindLmsExe();
            if (lms.Length > 0 && have.Add("lmstudio|"))
            {
                EngineProfile p = new EngineProfile();
                p.Name = "LM Studio（本机）";
                p.Backend = "lmstudio";
                p.ModelName = "LM Studio 本地模型";
                if (lms.EndsWith("lms.exe", StringComparison.OrdinalIgnoreCase)) p.StartCommand = "\"" + lms + "\" server start";
                found.Add(p);
            }

            // ---- Strata：安装根目录 engine\*\strata.exe ----
            try
            {
                string eng = Path.Combine(Paths.Root, "engine");
                bool hasStrata = false;
                if (Directory.Exists(eng))
                {
                    if (File.Exists(Path.Combine(eng, "strata.exe"))) hasStrata = true;
                    else
                    {
                        foreach (string d in Directory.GetDirectories(eng))
                        {
                            try { if (File.Exists(Path.Combine(d, "strata.exe"))) { hasStrata = true; break; } } catch { }
                        }
                    }
                }
                if (hasStrata && have.Add("strata|"))
                {
                    EngineProfile p = new EngineProfile();
                    p.Name = "Strata（本机）";
                    p.Backend = "strata";
                    p.ModelName = "Qwen4-35B-A3B 本地模型";
                    found.Add(p);
                }
            }
            catch { }

            return found;
        }
    }

    // ================= M4：引擎启停（脚本 / 命令行 / Ollama HTTP 预热与卸载） =================
    public static class EngineHub
    {
        // 无窗口执行一条命令行：必须带 /c，否则 cmd.exe 会当成交互式 shell 卡住不执行；
        // 外层再包一层引号，命令行里第一个词本身带引号（如 "C:\...\app.exe" serve）时也能正确解析
        private static void RunHidden(string cmdLine)
        {
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmdLine + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            psi.WorkingDirectory = Paths.Root;
            Process.Start(psi);
        }

        private static string EscapeJson(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        public static string PostJson(string url, string body, int timeoutMs)
        {
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(body);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Proxy = null;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = false;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return null; }
        }

        // 启动：① 配置了脚本 → 跑脚本；② 配置了 startCommand → 隐藏执行；③ 后端是 Ollama 且本机能找到 ollama.exe → ollama serve
        // 返回 false = 这套配置没有任何可用的启动方式（需要用户在 widget.ini 里补 startScript / startCommand）
        public static bool Start(EngineProfile p)
        {
            if (p == null) return false;
            try
            {
                string b = BackendCatalog.Normalize(p.Backend);
                string sc = Paths.StartCmdFor(p);
                if (sc.Length > 0 && File.Exists(sc))
                {
                    RunHidden("start \"\" /min \"" + sc + "\"");
                }
                else if (!string.IsNullOrEmpty((p.StartCommand ?? "").Trim()))
                {
                    RunHidden(p.StartCommand);
                }
                else if (b == "ollama")
                {
                    string exe = EngineDetector.FindOllamaExe();
                    if (exe.Length == 0) return false;
                    RunHidden("\"" + exe + "\" serve");
                }
                else return false;

                // Ollama：服务起来后把 loadModel 指定的模型预热进内存（保持 24h）；之后 /api/ps 就能看到它
                if (b == "ollama" && !string.IsNullOrEmpty((p.LoadModel ?? "").Trim()))
                    PreloadOllamaAsync(Paths.BaseUrlFor(p), p.LoadModel.Trim());
                return true;
            }
            catch { return false; }
        }

        // 关闭：① 脚本；② stopCommand；③ Ollama → 调 /api/generate keep_alive:0 把模型从内存卸载（Ollama 服务本身保留）
        public static bool Stop(EngineProfile p, string currentModelId)
        {
            if (p == null) return false;
            try
            {
                string b = BackendCatalog.Normalize(p.Backend);
                string sc = Paths.StopCmdFor(p);
                if (sc.Length > 0 && File.Exists(sc))
                {
                    RunHidden("\"" + sc + "\"");
                    return true;
                }
                if (!string.IsNullOrEmpty((p.StopCommand ?? "").Trim()))
                {
                    RunHidden(p.StopCommand);
                    return true;
                }
                if (b == "ollama")
                {
                    string model = !string.IsNullOrEmpty(currentModelId) ? currentModelId : (p.LoadModel ?? "").Trim();
                    if (model.Length == 0) return false;
                    string url = Paths.BaseUrlFor(p) + "/api/generate";
                    string body = "{\"model\":\"" + EscapeJson(model) + "\",\"prompt\":\"\",\"keep_alive\":0}";
                    ThreadPool.QueueUserWorkItem(delegate { PostJson(url, body, 8000); });
                    return true;
                }
                return false;
            }
            catch { return false; }
        }

        // 后台预热 Ollama 模型：等 /api/version 通（最多 20 秒）→ POST /api/generate（空 prompt，只加载不生成）
        private static void PreloadOllamaAsync(string baseUrl, string model)
        {
            if (string.IsNullOrEmpty(model)) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    for (int i = 0; i < 40; i++)
                    {
                        if (!stopPreload && J.Get(baseUrl + "/api/version", 500) != null) break;
                        Thread.Sleep(500);
                    }
                    string body = "{\"model\":\"" + EscapeJson(model) + "\",\"prompt\":\"\",\"keep_alive\":\"24h\"}";
                    PostJson(baseUrl + "/api/generate", body, 180000);
                }
                catch { }
            });
        }

        private static volatile bool stopPreload = false;
        public static void CancelPreload() { stopPreload = true; }
    }
}
