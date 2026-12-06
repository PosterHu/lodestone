# Lodestone 交接摘要（_HANDOFF.md）

> 自动生成的上下文压缩交接。新会话从这里恢复。

## 项目位置

`C:\Users\Administrator\mcwork\Lodestone`

- 核心库工程：`Lodestone.Core.vbproj`（.NET Framework 4.8，VB.NET，根命名空间 `Lodestone`）
- 源码：`src\` 下 27 个 `.vb` 文件，全部已加入工程（每次新增文件后必须同步 `<Compile Include>`）
- 测试：`tests\*.vbproj`，各自独立可执行工程

## 编译环境（必须设的 4 个变量）

```powershell
$env:MSBuildSDKsPath = "C:\Users\Administrator\dotnet9\sdk\9.0.319\Sdks"
$env:FrameworkPathOverride = "C:\Users\Administrator\dotnet-local\refasm\build\.NETFramework\v4.8"
$env:MSBuildEnableWorkloadResolver = "false"
$mb = "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe"
& $mb Lodestone.Core.vbproj /p:Configuration=Release /v:m /nologo
```

测试工程需要 `<Reference Include="Lodestone.Core"><HintPath>..\bin\Release\Lodestone.Core.dll</HintPath>`。

## VB.NET 陷阱（都踩过，别再踩）

1. **`vbLf` / `vbCrLf` / `Chr()` 不可用** —— 该工程 `MyType=Empty` 且未引用 `Microsoft.VisualBasic`。用 `Convert.ToChar(10).ToString()` 代替。
2. **局部变量名遮蔽类型会报 BC30456/BC30980** —— 例如 `Dim json = ...` 遮蔽 `Json` 辅助类、`Dim path` 遮蔽 `System.IO.Path`。改名（`jsonText` / `zipPath`）。
3. 测试工程用 `OptionStrict Off` + `OptionInfer On`，但 `StartupObject` 必须显式写。
4. PowerShell 里内联 `python -c "..."` 含引号/方括号极易解析失败 —— **一律写 `.py` 脚本文件再执行**。

## 关键 API 签名（已确认可用）

```vb
' 版本 / 目录
New GameLayout(rootPath)
layout.Root / layout.VersionDir(id) / layout.VersionJsonPath(id)

' Java
New JavaRuntime(path, majorVersion, Optional arch, Optional vendor)
rt.IsUsable() / rt.ExePath
New JavaSelector() : Register(rt) / SelectRuntime(mcVersion, Optional preferredMajor)
JavaSelector.GetRequirement("1.20.4") = 17

' 加载器
New LoaderInstaller(layout, Optional downloader, Optional javaSelector)
.GetLoaderBuilds(LoaderKind.Forge, "1.20.4", ct) As List(Of LoaderBuild)
.Install(build, ct, Optional onProgress) As LoaderInstallReport
'   report: Success / Message / VersionId / VersionJsonPath / InstallerLog / FailedItems
'   Install() 前置条件：versions\<mc>\<mc>.json 必须已存在，否则直接返回失败
LoaderInstaller.NeoForgeMatchesMinecraft(ver, mcVer)

' JSON
Json.Parse(text) / Json.ParseObject(text)
JsonAccess.Obj / .Arr / .Str / .Num / .Bool
JsonAccess.Path(node, ParamArray keys) / .StrPath / .ObjPath / .ArrPath / .BoolPath

' HTTP
HttpPost.PostJson(url, body, Optional headers, Optional ct) / .PostForm / .Get
HttpText.TryGet(String(), ct) / .TryGetWithHeaders(...)
结果字段：Success / StatusCode / Body / ErrorMessage

' 账户
MicrosoftAuth.RequestDeviceCode(ct) / .PollForToken(prompt, ct) / .RefreshOAuth(tok, ct)
MicrosoftAuth.CompleteChain(oauthToken, refreshToken, ct)
AuthlibAuth.Authenticate / .Refresh / .Validate / .Invalidate / .LookupProfile / .GetMetadata
AuthlibAuth.NormalizeServer(s) / .ResolveApiRoot(s, ct)

' 整合包 / 进程
New ModpackReader() : .Read(path)
New ModpackInstaller() : .Install(pack, target, ct)（属性 ResolveCurseForgeUrls）
New GameProcessMonitor()
.Start(exe, args, workDir) / .WaitForExit(ms) / 事件 OutputLine、Exited
'   Exited 参数：ExitCode / LooksNormal / RanFor / LogPath / CrashReportPath / CrashReport

' 其它
OptiFineInstaller.IsModern("1.20.1") = True（>= 1.14）
LiteLoaderInstaller.IsModern / New LiteLoaderInstaller(layout).Install(build)
```

## 已完成并验证

| 模块 | 状态 |
|---|---|
| 原版安装、natives 解压、版本 JSON 解析 | 完成 |
| Fabric / Quilt / Forge / NeoForge 版本列表与安装 | 完成（Forge 列表实测 79 个构建） |
| 下载器、启动命令行、Java 选择 | 完成 |
| 账户骨架、实例、崩溃分析、设置、任务引擎 | 完成 |
| LiteLoader / OptiFine 安装 | 完成，65 项验证通过 |
| 7 种整合包格式识别 + 安装 | 完成 |
| 进程监控 + crash-reports 自动捕获 | 完成 |
| 微软设备码真实流程 | 完成，36 项验证通过 |
| authlib 真实 HTTP | 完成 |

**测试基线**：冒烟 100/100、加载器全过（含真实联网）、新模块 65/65、账户 36/36。
核心库 27 源文件，`Lodestone.Core.dll` 约 176640 字节，0 错误 0 警告。

## 修复过的真实缺陷（勿回退）

1. `GameProcessMonitor` 原先只认绝对路径（`File.Exists("java")` 恒假）→ 改为「工作目录 → PATH」逐级解析（`ResolveExecutable`）。
2. `authlib` API 根路径原先硬拼站点根 → 改为 `ResolveApiRoot` 自动探测（候选：原地址 → +`/api/yggdrasil` → 站点根；必须返回带 `signaturePublickey` 的 JSON 才算命中，结果按进程缓存）。LittleSkin 实测：`/authserver/*` 是 404，只有 `/api/yggdrasil/authserver/*` 有效。
3. `AuthlibAuth.LookupProfile` 原用 `GET /api/profiles/minecraft/<name>`（LittleSkin 404）→ 改为 `POST` 传名字数组，空数组解释为「未找到该玩家」。
4. `HttpText` 原先无法加请求头（CurseForge 的 `x-api-key` 发不出去）→ 补 `TryGetWithHeaders`。
5. `CrashAnalyzer` 缺 `CreateDefault()` → 已补。

## 剩余待做

**图形界面已完成**（`Lodestone.Launcher.vbproj` → 单文件 `Lodestone.exe`）。下一个待办回到加载器实测：

**Forge / NeoForge 端到端实测** —— 真实下载安装器（约 8MB）并用本机 Java 实际执行一次安装。

- 本机 Java：`C:\Program Files\Microsoft\jdk-25.0.4.101-hotspot`（仅 JDK 25）
- 已知风险：Forge 49.0.3 安装器面向 Java 17，JDK 25 可能因 API 移除而失败；若失败需先补 Java 运行时下载能力，或用 JDK 17 重测
- 测试要点：先写最小原版 `versions\1.20.4\1.20.4.json`（含 `id`/`mainClass`），否则 `Install()` 会因前置检查直接返回失败

## 约束

- **图形界面与单文件 exe 已完成**：`Lodestone.Launcher.vbproj` 产出 `bin\Release\Lodestone.exe`，`Lodestone.Core.dll` 以嵌入资源 + `AssemblyResolve` 打入同一文件，单独拷走也能启动
- 构建顺序：先 `Lodestone.Core.vbproj` 再 `Lodestone.Launcher.vbproj`（Launcher 把 Core 的 dll 作为嵌入资源，需要它先在 `bin\Release`）
- **`RootNamespace` 必须留空**：WPF 按 `x:Class`（`Lodestone.UI`）生成代码，VB 会给每个 `Namespace` 块再加 RootNamespace 前缀，设成 `Lodestone` 就会出现两个不同的类，报 `BC30451 InitializeComponent` 且窗口不继承 `Window`
- 不做破坏性操作；临时目录用 `%TEMP%`，测试结束清理
- 外部写操作（发邮件、公开发布）必须先问
