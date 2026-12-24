<p align="center">
  <img src="assets/banner.svg" alt="本地模型悬浮控制球 banner" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6?logo=windows&logoColor=white" alt="platform">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.x-512BD4" alt=".NET Framework 4.x">
  <img src="https://img.shields.io/badge/C%23-WinForms%20%C2%B7%20single%20exe-239120?logo=csharp&logoColor=white" alt="C# WinForms">
  <img src="https://img.shields.io/badge/license-MIT-2ea44f" alt="MIT">
  <img src="https://img.shields.io/badge/PRs-welcome-ff69b4" alt="PRs welcome">
</p>

<h1 align="center">🐱 本地模型悬浮控制球 · Local LLM Widget</h1>
<p align="center">
  一个永远是 <b>106×106</b> 的卡通小猫控制球，替你盯着本地大模型服务：<br>
  <b>三色内存环 · 过热脸红流汗 · 空闲提醒省内存 · 一键启动 / 关闭 / 打开对话 · 多后端可配置</b>
</p>

---

## 🎯 为谁而做

**这是为内存、显存紧张的笔记本用户做的一个本地模型「控制球」。**

它**不能**减少内存占用（模型该占多少还是多少），但它能帮你**管理**：

- ⏰ **空闲时提醒关闭**：连续几分钟没被调用，光晕变枯叶黄 + 小气泡提醒——一键关掉模型，释放十几 GB 内存与显存
- 📊 **监控电脑状态**：三色内存环 + 悬停卡实时看系统内存、显存、GPU 温度 / 利用率、CPU 占用
- 🛡 **一定程度保护电脑**：温度 / 内存 / CPU 过高时小猫脸红流汗、光晕变橙变红，提醒你别把机器烤着
- 🔋 **减少老化与耗能**：模型不用时及时关闭，少一份常驻高负载与大内存占用，发热更低、耗电更少、硬件老化更慢

## ✨ 它是什么

跑本地大模型（Qwen4-35B-A3B、Ollama、llama.cpp、LM Studio、vLLM……）时，服务常驻后台一占就是十几 GB 内存，却经常忘了关；显存、温度、CPU 占用也看不见。
这个控制球常驻屏幕右下角，像个小宠物一样把这些事都管起来——**只用一只 106×106 的小球 + 一张悬停卡 + 一颗小气泡**，不占地方、不撑大界面。

> **v0.5（M4）起支持多引擎 / 多模型管理**：`widget.ini` 里可以写多个 `[model:名字]` 段，每段一套引擎（Strata / Ollama / llama.cpp / LM Studio / vLLM / OpenAI 兼容）；右键「模型 ▸」一键切换、自动拉起，启动控制球时也可用 `autoStart=1` 自动拉起当前模型；悬停卡会显示**接入的是哪家引擎的监控器**（右上角标签）+ 当前加载的模型 id + 数据来源（`Strata监控 · nvidia-smi`）。
>
> **v0.4（M1+M3）**：`backend` / `baseUrl` / `processName` / `startScript` / `stopScript` / `logPath` / `pageTitleKeyword` / `launcherExe` / `modelName` 全部移进 `widget.ini`，换模型只改配置不改代码；内存 / CPU / GPU 指标直接取 Windows API 与 `nvidia-smi`，不再依赖引擎自己的 `/metrics`。

<p align="center">
  <img src="assets/ring.svg" alt="三色内存环示意" width="90%">
</p>

## 🎁 功能特性

| 功能 | 说明 |
|---|---|
| 🧠 **三色内存环** | 外圈按系统内存切三段：🟢 薄荷绿=模型占用（按 `processName` 进程工作集，Ollama 取 `/api/ps`）、🔵 天蓝=其他占用（已用−模型）、⚪ 淡灰蓝=空闲；从正上方顺时针排布，段间留 3° 空隙 |
| 🔄 **胶囊轮换** | 球底胶囊每 6 秒轮换一项，一次只显示一个不拥挤：`已用 25.2G` → `已用 79%` → `模型 16.8G` → `其他 9.6G` → `空闲 5.2G`；生成时显示 `72t/s`；离线显示 `未开` |
| 🧩 **多模型 / 多引擎管理（M4）** | `widget.ini` 支持多个 `[model:名字]` 段，每段一套引擎配置；右键「模型：当前名 ▸」列出全部配置（● 当前打勾），点一下即切换并自动启动；子菜单底部自动扫描本机已装的 Ollama（列出每个已下载的模型）、llama.cpp、LM Studio、Strata，「＋ 添加并启动」一键纳管。`autoStart=1` 时控制球启动会自动拉起当前模型 |
| 🛰 **接入引擎自带监控器（M4）** | 每个适配器从引擎自己的监控接口取数并标注来源：Strata `/health` `/status` `/metrics`（model、tok/s、queue、gpu_temp…）、Ollama `/api/ps`（name、size、size_vram）、llama.cpp `/health` `/slots` `/metrics`（Prometheus tokens_predicted）、LM Studio/vLLM `/v1/models`（模型 id）。悬停卡右上角显示引擎标签，最后一行显示 `监控 引擎 · nvidia-smi · 模型id`；Ollama 的「启动/关闭」直接走引擎 HTTP：`POST /api/generate` 预热 / `keep_alive:0` 卸载 |
| 🔌 **多后端支持（M1+M2）** | `widget.ini` 里改 `backend` 即可切换：`auto`（自动识别）/ `strata` / `ollama` / `llamacpp` / `lmstudio` / `vllm` / `openai`（任意 OpenAI 兼容）。端口、进程名、日志、标签关键词都有后端默认值，也可逐项覆盖 |
| 📊 **指标不依赖引擎（M3）** | 内存用 `GlobalMemoryStatusEx`、CPU 用 `GetSystemTimes`；GPU 温度 / 显存 / 利用率用 `nvidia-smi`（每 3 秒最多一次，查不到自动回退引擎 `/metrics`）。任何后端都能看内存 / CPU / GPU 监控 |
| 🖱 **悬停信息卡** | 鼠标移上去，球左侧滑出奶油卡通风小卡片（不遮挡、不用系统 ToolTip）：标题（`modelName`）+ 右上角引擎标签（Strata / Ollama / …）+ 状态与空闲时长、系统内存、显存/温度/利用率、CPU/模型内存、最后一行小字「监控 来源 · 模型 id」；超阈值的那一行文字变橙/红 |
| 🌡 **过热告警** | GPU ≥ 80°C 或 CPU ≥ 90% → 外圈光晕变橙、**小猫脸蒙红晕 + 右脸滴汗**、卡片显示「偏热」；GPU ≥ 88°C 更红。内存 ≥ 93% / 97% → 环里空闲段变橙/红。阈值都可在 `widget.ini` 改 |
| 🌿 **空闲提醒** | 连续 N 分钟（默认 3）无调用：光晕变**枯叶黄**（图标尺寸不变），球旁弹 356×120 小气泡写「已经空闲 N 分钟…要关闭它释放内存吗？」；「先留着」（10 分钟后再提）与「关闭模型」两个卡通按钮左右对称；点关闭→「正在关闭…」→「已关闭，内存已释放 ✓」→ 球变灰「未开」。拖动球时气泡跟着走 |
| 🚀 **一键启动 / 打开** | 左键单击：在线→按设置打开启动器（默认 DeepSeek Harness，可用 `launcherExe` 改成任意程序）或浏览器聊天页；离线→后台跑 `startScript`，等上线后自动打开目标。托盘双击同效 |
| 🪟 **浏览器标签复用** | 用 UI Automation 枚举 Edge/Chrome 的全部标签页，按 `pageTitleKeyword`（默认按后端，如 `Strata` / `Ollama` / `llama.cpp`）找已有标签并**选中切回**，不会新开页 |
| 🎨 **卡通 UI** | 奶油底+墨青描边+偏移阴影风格自绘控制球/气泡/右键菜单；吉祥物可替换成自己的图（PNG→ICO 脚本自带） |
| 📌 **始终置顶** | 每 0.8 秒重设 `HWND_TOPMOST`，不会被别的置顶窗口（如豆包桌面端）压到后面 |
| ⚙️ **精简右键菜单** | 一级只放常用项：打开 DeepSeek Harness / 打开聊天页 / 启动 / 关闭 / 设置 ▸ / 退出；不常用设置收进「设置」子菜单（左键行为、空闲提醒分钟数、开机自启） |

## 🗂 目录结构

```text
local-llm-widget/
├─ src/
│  ├─ Core.cs               # 数据模型 · 配置(widget.ini) · Win32/UIA 封装 · 配色/绘制工具
│  ├─ Adapters.cs           # 后端适配器（Strata/Ollama/llama.cpp/LM Studio/vLLM/OpenAI）+ 系统指标 + Poller
│  ├─ Bubble.cs             # 卡通小气泡（空闲提醒 / 提示）
│  ├─ Widget.cs             # 控制球窗体（绘制 · 菜单 · 提醒流程）
│  └─ widget.ini.example    # 配置示例（全量注释）
├─ scripts/
│  └─ build.cmd             # 一键编译（四份源码）
├─ assets/
│  ├─ banner.svg
│  └─ ring.svg
├─ LICENSE
└─ README.md
```

运行时的文件都放在 exe 同级/上级目录（相对路径，换盘符也能用）：

```text
<任意安装目录>/
├─ widget/
│  ├─ Qwen4Widget.exe          # 编译产物（内部名沿用 Qwen4Widget，界面显示为“本地模型悬浮控制球”）
│  ├─ widget.ini               # 配置（自动生成/保存）
│  ├─ mascot_256.png           # 球内吉祥物图（可换）
│  ├─ qwen4_mascot.ico         # exe / 快捷方式图标
│  └─ Qwen4Widget.cs
├─ start_qwen4.cmd             # 启动脚本（可在 widget.ini 里改 startScript）
├─ stop_qwen4.cmd              # 关闭脚本（可在 widget.ini 里改 stopScript）
└─ logs/serve_engine.log       # 引擎日志（可用 logPath 指定）
```

## 🚀 快速开始

### 1. 编译（需要 Windows 自带的 .NET Framework 4）

```bat
:: scripts\build.cmd
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /codepage:65001 ^
  /out:%~dp0..\widget\Qwen4Widget.exe /win32icon:%~dp0..\widget\qwen4_mascot.ico ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  /r:"%WPF%\UIAutomationClient.dll" /r:"%WPF%\UIAutomationTypes.dll" ^
  %~dp0..\src\Core.cs %~dp0..\src\Adapters.cs %~dp0..\src\Bubble.cs %~dp0..\src\Widget.cs
```

> 源码里有中文，必须带 `/codepage:65001`；重编前先从托盘右键退出正在运行的控制球。

### 2. 准备启动/关闭脚本与吉祥物

- `start_qwen4.cmd`：启动本地模型（示例：`strata serve ... --kv k8v4 --vram-reserve-mib 384 --prefill 4096 --spec 3`），并把服务日志写到 `logs\serve_engine.log`
- `stop_qwen4.cmd`：`netstat` 找 `127.0.0.1:8080` 的 LISTENING 进程 → `taskkill /PID /T /F`，再 `taskkill /IM strata.exe /F`
- 吉祥物：`mascot_256.png`（球内图，建议透明底 256²）、`qwen4_mascot.ico`（exe 图标，9 帧 16–256 BMP 帧）

### 3. 配置 `widget.ini`

配置分两层：**顶层**是全局设置，**每个 `[model:名字]` 段**是一套引擎 / 一个模型。完整带注释的示例见 [`src/widget.ini.example`](src/widget.ini.example)，修改后重启控制球生效。

**顶层（全局）**

| 键 | 默认 | 说明 |
|---|---|---|
| `activeModel` | 第一段的名字 | 当前选中的模型配置（右键「模型」切换时自动改写） |
| `autoStart` | `0` | `1` = 启动控制球时若当前模型离线，自动拉起它 |
| `idleMinutes` | `3` | 连续多少分钟没被调用触发空闲提醒；`0` = 不提醒 |
| `clickAction` | `harness` | 左键单击打开什么：`harness` = 启动器（默认 DeepSeek Harness），`web` = 浏览器聊天页 |
| `x` / `y` | `-1` | 控制球位置（`-1` = 默认右下角）；拖动后自动保存 |
| `ramWarnPct` / `ramCritPct` | `93` / `97` | 系统内存 ≥ 该值：空闲段变橙 / 变红 + 光晕变色 |
| `tempWarnC` / `tempCritC` | `80` / `88` | GPU 温度 ≥ 该值：脸红流汗「偏热」/ 红色告警 |
| `cpuWarnPct` | `90` | CPU 占用率 ≥ 该值：计入过热告警 |

**每个 `[model:名字]` 段（兼容老格式：不写段时顶层键就是「默认」这套）**

| 键 | 默认 | 说明 |
|---|---|---|
| `backend` | `auto` | 后端类型：`auto` / `strata` / `ollama` / `llamacpp` / `lmstudio` / `vllm` / `openai` |
| `baseUrl` | 按后端 | 服务地址，如 `http://127.0.0.1:11434`；`auto` 下不写会依次探测 8080 / 11434 / 1234 / 8000 |
| `processName` | 按后端 | 模型进程名，用于统计模型内存；`strata` / `ollama` / `llama-server` / `LM Studio` / `python` |
| `startScript` | 空 = 回退 `start_qwen4.cmd`（仅默认配置 / strata/auto） | 启动脚本；可写相对安装根目录的路径，支持 `%LOCALAPPDATA%` 这类环境变量 |
| `stopScript` | 空 = 回退 `stop_qwen4.cmd`（同上） | 关闭脚本，同上 |
| `startCommand` | 空 | 没有脚本的引擎直接跑的隐藏命令（`cmd /c`、无窗口），如 `"C:\...\ollama.exe" serve`；配了它就不走脚本 |
| `stopCommand` | 空 | 直接跑的关闭命令（如 `lms server stop`）；配了它就不走脚本 |
| `loadModel` | 空 | 该引擎内要加载的模型 id（如 Ollama 的 `qwen3:8b`）。Ollama 启动时自动 `POST /api/generate` 预热它（`keep_alive: 24h`），关闭时 `keep_alive: 0` 卸载 |
| `logPath` | 按后端 | 引擎日志（判断最后调用时间）；`strata` 默认 `logs\serve_engine.log`，`ollama` 默认 `%LOCALAPPDATA%\Ollama\server.log` |
| `pageTitleKeyword` | 按后端 | 浏览器聊天页标签关键词，用于复用已打开的标签；默认 `Strata` / `Ollama` / `llama.cpp` / `LM Studio` / `vLLM` |
| `launcherExe` | DeepSeek Harness | 左键「打开 DeepSeek Harness」实际启动的程序 |
| `modelName` | 按后端 | 悬停卡标题显示的模型名，如 `Qwen4-35B-A3B 本地模型` |

**写法示例（同一台电脑同时管 Strata 的 Qwen4 和 Ollama 的模型）**

```ini
activeModel=默认
autoStart=1

[model:默认]
backend=auto

[model:Ollama · qwen3:8b]
backend=ollama
loadModel=qwen3:8b
startCommand="%LOCALAPPDATA%\Programs\Ollama\ollama.exe" serve
modelName=Ollama · qwen3:8b
```

### 4. 桌面快捷方式与开机自启

- 桌面快捷方式「本地模型悬浮控制球」指向 `Qwen4Widget.exe`，图标选 `qwen4_mascot.ico`；另一个「本地模型悬浮控制球-启动模型」指向 `start_qwen4.cmd`，用同一个图标
- 开机自启：右键菜单 → 设置 ▸ 开机自动启动控制球（在 `Startup` 文件夹创建「本地模型悬浮控制球.lnk」）

## 🔌 后端支持矩阵（M2）

| backend | 默认 baseUrl | 探活 / 状态接口 | 默认进程 | 说明 |
|---|---|---|---|---|
| `auto` | 依次探测 8080 → 11434 → 1234 → 8000 | 自动识别 | 按识别结果 | 写了 `baseUrl` 就只在该地址识别 |
| `strata` | `http://127.0.0.1:8080` | `/health` `/status` `/metrics` | `strata` | Qwen4 默认后端，支持 tok/s 与排队数 |
| `ollama` | `http://127.0.0.1:11434` | `/api/ps`（退化 `/api/version`） | `ollama` | 模型内存取自 `/api/ps` 的 `size`；Ollama 无 busy/tok_s 接口 |
| `llamacpp` | `http://127.0.0.1:8080` | `/health` `/slots` `/metrics` | `llama-server` | busy 看 `/slots` 的 `is_processing`；tok/s 由 `llamacpp:tokens_predicted_total` 差分 |
| `lmstudio` | `http://127.0.0.1:1234` | `/v1/models` | `LM Studio` | OpenAI 兼容，返回模型 id 即在线 |
| `vllm` | `http://127.0.0.1:8000` | `/v1/models` | `python` | OpenAI 兼容 |
| `openai` | `http://127.0.0.1:8000` | `/v1/models` | 需自填 | 任意 OpenAI 兼容服务（llama.cpp / LM Studio / vLLM / text-generation-webui…） |

> Ollama 与 OpenAI 兼容服务没有统一的 busy / 速度接口，控制球对它们显示「在线 / 已加载 / 内存」，不显示 tok/s；空闲提醒的「最后调用时间」优先看 `logPath` 日志修改时间，其次看轮询观测到的忙碌时刻。

## 📊 数据从哪来（M3：不依赖引擎）

**系统指标（与后端无关，所有后端通用）**

| 指标 | 来源 | 频率 |
|---|---|---|
| 物理内存（已用 / 总量） | `GlobalMemoryStatusEx` | 每秒 |
| CPU 占用率 | `GetSystemTimes` 两次采样差分 | 每秒 |
| GPU 温度 / 显存 / 利用率 | `nvidia-smi --query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu` | 每 3 秒最多一次；不可用时 60 秒后重试，并回退引擎自报值 |
| 模型占用内存 | 引擎自报优先（Ollama `/api/ps`），否则按 `processName` 进程工作集 | 每秒 |
| 最后一次调用时间 | `logPath` 文件修改时间，与轮询观测到的忙碌时刻取较晚者 | 每秒 |

**服务状态（由各后端适配器提供）**

| 后端 | 在线判定 | 忙碌判定 | 速度 |
|---|---|---|---|
| Strata | `/health` 返回 `"status":"ok"` | `/status` 的 `busy` / `queued` 或 `/metrics` 的 `live.state` | `live.tok_s` |
| Ollama | `/api/ps` 有响应 | — | — |
| llama.cpp server | `/health` 返回 `status: ok` | `/slots` 任一 `is_processing: true` | `tokens_predicted_total` 差分 |
| LM Studio / vLLM / OpenAI 兼容 | `/v1/models` 有响应 | — | — |

**各引擎自带监控器的接入（M4）**

| 引擎 | 监控器接口 | 引擎自报的数据 | 控制球怎么用 |
|---|---|---|---|
| Strata | `/health` `/status` `/metrics` | model、loaded、busy、queued、live.state、tok_s、gpu_temp、gpu_mem_used/total、gpu_util、cpu、ram_used/total、arena_mib、expert_slots | `ModelId`=model；tok/s 与忙碌状态；GPU/内存数值在 nvidia-smi / Windows API 取不到时兜底 |
| Ollama | `/api/ps` `/api/version` `/api/generate` | name、size、size_vram | `ModelId`=name；`ModelRam`=size（引擎自报优先）；启动走 `POST /api/generate` 预热 `loadModel`，关闭走 `keep_alive:0` 卸载；未加载模型显示「未运行」 |
| llama.cpp server | `/health` `/slots` `/metrics` `/v1/models` | 模型 id、is_processing、tokens_predicted_total | `ModelId`=id；busy 看 slots；tok/s 由 tokens_predicted 差分 |
| LM Studio / vLLM / OpenAI 兼容 | `/v1/models` | 模型 id 列表 | `ModelId`=第一个 id；`Loaded`=列表非空 |

悬停卡右上角的引擎标签 + 最后一行 `监控 Strata监控 · nvidia-smi · qwen4-35b-a3b-ud-iq4_xs` 就是这一轮实际用到的监控器来源。

## 🗺 Roadmap：通用型本地模型控制器

**结论：完全可以做成通用的本地模型悬浮窗控制器。** UI 层（三色环、轮换胶囊、悬停卡、告警、提醒气泡、菜单）本来就是通用的，只需要把“状态/指标采集”抽象成 Adapter。目前 M1 ~ M4 已完成：

```text
               ┌─────────────────────────────────────────┐
               │           Widget UI（已完成·通用）        │
               │  三色环 · 轮换胶囊 · 悬停卡 · 告警 · 气泡  │
               └────────────────────┬────────────────────┘
                                    │ IBackendAdapter
        ┌──────────────┬────────────┼──────────────┬──────────────┐
        ▼              ▼            ▼              ▼              ▼
   StrataAdapter   OllamaAdapter  LlamaCppAdapter  LMStudioAdapter  GenericOpenAI
   /health /metrics /api/ps      /health /metrics   /v1/models      /v1/models
```

- [x] **M0 初版**：Strata/Qwen4 单后端，实机验证（RTX 4070 Laptop 8G + 32G RAM）
- [x] **M1 配置外置**：`backend`、`baseUrl`、`processName`、`startScript`、`stopScript`、`logPath`、`pageTitleKeyword`、`launcherExe`、`modelName` 全部移进 `widget.ini`，换模型不改代码
- [x] **M2 后端适配器**：`src/Adapters.cs` 里的 `IBackendAdapter`，已提供 Strata / Ollama / llama.cpp server / LM Studio / vLLM / OpenAI 兼容，并由 `BackendDetector` 支持 `auto` 自动识别
- [x] **M3 指标来源不再依赖引擎**：
  - 内存 / CPU：Windows API `GlobalMemoryStatusEx` + `GetSystemTimes`
  - GPU 温度 / 显存 / 利用率：`nvidia-smi`（失败回退引擎自报值）
  - 模型内存：引擎自报（Ollama）或按进程名反查工作集
- [x] **M4 多引擎 / 多模型管理**：
  - 配置升级为多段 `[model:名字]` + `activeModel` + `autoStart`（老版单段 ini 自动兼容成「默认」）
  - 右键「模型：当前名 ▸」：列出全部配置一键切换（离线自动启动）；子菜单底部 `EngineDetector` 扫描本机已装引擎——Ollama（扫 `~/.ollama/models/manifests` 列出每个已下载模型）、llama.cpp（`llama-server.exe`）、LM Studio（`lms.exe`）、Strata（`engine\*\strata.exe`），「＋ 添加并启动」一键纳管
  - 接入各引擎自带监控器数据：`ModelId`（当前加载的模型）、`EngineName`、`DataSource`（悬停卡右上角引擎标签 + 最后一行「监控 来源 · 模型id」）、Ollama `size_vram`；指标缺失时回退引擎自报值
  - `EngineHub` 启停：脚本 / 隐藏命令 / Ollama HTTP（`ollama serve` → `POST /api/generate` 预热 `loadModel`；关闭 → `keep_alive: 0` 卸载）；Ollama 未加载模型视为「未运行」，可再次点击启动
- [ ] **M5 打磨**：托盘多服务切换、首次运行向导（选后端→填端口→生成脚本）、安装包/便携 zip、设置面板（GUI 改 widget.ini）、浅色主题
- [ ] **M6 众测**：欢迎在 Issues 里贴你的后端 & 截图，帮忙验证 Ollama / llama.cpp / vLLM 实机表现

## 🩺 常见问题

| 现象 | 原因 / 解决 |
|---|---|
| 球被其他软件盖住 | 本程序已每 0.8s 重新置顶；若仍有遮挡可尝试把对方窗口取消置顶或把球拖到别处 |
| 显存 / 温度一直是 0 | 没有 N 卡或 `nvidia-smi` 不在 PATH；控制球每 60 秒重试一次，期间回退引擎自报值（未开引擎时为 0）。非 N 卡用户仍可正常看内存与 CPU |
| 挂了 Ollama 却显示未开 | 确认 `baseUrl`（默认 `http://127.0.0.1:11434`）或直接把 `backend=ollama`；`auto` 模式只在没写 `baseUrl` 时才扫其它端口 |
| 关闭模型时没反应 | 控制球调用的是 `startScript` / `stopScript` 指向的脚本，不写就是安装根目录的 `start_qwen4.cmd` / `stop_qwen4.cmd`；其它引擎请在对应 `[model:]` 段写 `stopCommand` |
| 提示里「系统内存 0.0/0.0」 | 已改用 Windows API 取内存；Strata 引擎的 `/metrics` 里 `hardware` 嵌套了 `gpu_pcie_bottleneck`，代码也改为整段 JSON 正则匹配作为兜底 |
| 提醒里文字被按钮压住 | 气泡文字设置了 `NoWrap`，只用 `\n` 换行；改文案请自己控制每行长度（约 16 个汉字以内） |
| 关闭模型后立刻重启偶发 cuBLAS status 14 | 显存未完全释放；等几秒显存归零后重试即可（与控制球无关） |
| 浏览器又开了新标签 | 本版用 UIAutomation 枚举标签页并选中包含 `pageTitleKeyword` 的已有标签；若之前已重复开过多个，手动关掉多余的即可 |

## 📄 License

[MIT](LICENSE) © 2026 周嘉伟 (jackzhou6)

<p align="center"><sub>如果这只小猫帮到了你，点个 ⭐ Star 吧～</sub></p>
