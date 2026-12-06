# Lodestone 交接文档

> 生成时间：2026-10-23 22:20 (Asia/Shanghai)
> 用途：换设备继续开发。本文档是当前代码事实的快照，不是设计愿景。

---

## 一、项目是什么

一个独立实现的 Minecraft 启动器工程：数据驱动的版本解析、多源下载链、分层设置、Loader 式任务模型。
完全不包含第三方启动器的源代码；架构思路的出处见根目录 `ACKNOWLEDGEMENTS.md`。

**当前形态：一个类库（.dll），不是启动器。** 能下载文件、分析崩溃、拼命令行；不能启动游戏。

---

## 二、代码位置与规模

根目录：`C:\Users\Administrator\mcwork\Lodestone`

| 文件 | 行数 | 内容 |
| --- | --- | --- |
| `src\Core\ServiceHub.vb` | 123 | 服务定位器 + 类型化事件总线 |
| `src\Settings\SettingDef.vb` | 126 | 配置键定义、类型强转、注册表 |
| `src\Settings\LayeredSettings.vb` | 243 | 三层继承（全局→实例→临时）、覆盖追踪 |
| `src\Tasks\TaskEngine.vb` | 232 | 任务基类、加权进度、序列、后台运行器 |
| `src\Downloads\DownloadSource.vb` | 254 | 下载源、候选链、注册表 |
| `src\Downloads\Downloader.vb` | 497 | 下载执行器、限速、续传、校验、批量 |
| `src\Accounts\AccountProvider.vb` | 457 | 三种账号 Provider + 会话管理 |
| `src\Accounts\MicrosoftAuth.vb` | 394 | 设备码 + XBL/XSTS 全流程 |
| `src\Accounts\AuthlibAuth.vb` | 282 | 外置登录 |
| `src\Instances\InstanceService.vb` | 240 | 实例模型、目录隔离、加载器解析 |
| `src\Versioning\VersionJson.vb` | 533 | 版本 JSON 模型与解析 |
| `src\Versioning\VersionManifest.vb` | 212 | 版本清单拉取 |
| `src\Versioning\VersionResolver.vb` | 360 | 继承合并、规则过滤 |
| `src\Versioning\GameLayout.vb` | 273 | classpath 排序、参数展开 |
| `src\Installer\VanillaInstaller.vb` | 280 | 原版安装：client、libraries、assets |
| `src\Installer\LoaderInstaller.vb` | 1175 | Forge/NeoForge/Fabric/Quilt |
| `src\Installer\NativesExtractor.vb` | 101 | natives 解压 |
| `src\Launching\JavaLocator.vb` | 185 | JDK 扫描与选择 |
| `src\Launching\VersionBootstrap.vb` | 123 | 缺版本时自动拉取 |
| `src\Launching\LaunchService.vb` | 421 | 解析→安装→选 Java→启进程 |
| `src\Launching\GameProcessMonitor.vb` | 400 | stdout/stderr、退出码、崩溃报告 |
| `src\Mods\ModrinthClient.vb` | 393 | Modrinth v2 API |
| `src\Mods\ModInstaller.vb` | 385 | 依赖解析与安装 |
| `src\Modpacks\ModpackReader.vb` | 441 | 七种整合包格式识别 |
| `src\Modpacks\ModpackInstaller.vb` | 269 | 整合包安装 |
| `src\Crash\CrashAnalyzer.vb` | 400 | 三级崩溃判据 |
| **合计** | **9225** | 32 个文件 |

测试：10 个 .vb 文件共 2332 行。分五个自检工程，各自打印 `=== RESULT: n passed, 0 failed ===`：

| 工程 | 用例数 | 是否联网 |
| --- | --- | --- |
| `SmokeTest` | 100 | 否 |
| `VerifyExtra` | 65 | 否 |
| `VerifyLaunch` | 41 | 否 |
| `VerifyMods` | 43 | 是（Modrinth API） |
| `VerifyReal` | 19 | 是（真下载，约 120s） |

产物：
- `bin\Release\Lodestone.Core.dll` — 64,512 字节
- `tests\bin\Release\Lodestone.SmokeTest.exe` — 26,112 字节

---

## 三、怎么编译

### 环境前提

本机是「无 VS IDE、无完整 .NET Framework 开发包」的拼装环境，三样东西缺一不可：

| 用途 | 路径 | 状态 |
| --- | --- | --- |
| MSBuild | `C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe` | 已装 |
| SDK（供 MSBuild 找 targets） | `C:\Users\Administrator\dotnet9\sdk\9.0.319\Sdks` | 已装 |
| v4.8 引用程序集 | `C:\Users\Administrator\dotnet-local\refasm\build\.NETFramework\v4.8` | 已装 |

换设备时这三样要重新准备。v4.8 引用程序集可用 NuGet 包 `Microsoft.NETFramework.ReferenceAssemblies.net48` 解压得到，不必装完整 SDK。

### 编译命令（PowerShell）

```powershell
cd C:\Users\Administrator\mcwork\Lodestone
$env:MSBuildSDKsPath = "C:\Users\Administrator\dotnet9\sdk\9.0.319\Sdks"
$env:FrameworkPathOverride = "C:\Users\Administrator\dotnet-local\refasm\build\.NETFramework\v4.8"
$env:MSBuildEnableWorkloadResolver = "false"
& "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe" `
    Lodestone.Core.vbproj /p:Configuration=Release /v:m /nologo
```

测试工程同样方式，工程文件在 `tests\Lodestone.SmokeTest.vbproj`，编译后运行 `tests\bin\Release\Lodestone.SmokeTest.exe`。

**成功标志**：`exit=0`，且日志里 0 个 `error BC`。

---

## 四、已经能用的功能

### 4.1 下载执行器

- 多源自动回退：某个源失败自动换下一个，每源重试 2 次
- 断点续传：Range 请求；服务端忽略 Range（返回 200 而非 206）时自动从头重下
- SHA1 校验：不匹配删除坏文件并抛错
- 限速：令牌桶算法，0 表示不限速
- 并发批量下载：`Parallel.For` + 按文件大小加权的总进度
- 已存在文件跳过：路径存在且无哈希挑战时直接返回
- 失败必有原因字符串（此条是修过的缺陷，见第六节）

### 4.2 崩溃分析

三级判据，前一级命中就不再往下走：

| 层级 | 规则数 | 内容 | 置信度 |
| --- | --- | --- | --- |
| 一级 | 9 | Java 版本不匹配、找不到 Java、内存溢出、缺前置、重复模组、加载器不匹配、jar 损坏、OpenGL 不支持、访问违例 | 确定 |
| 二级 | 5 | Mixin 冲突、缺运行库、渲染错误、Forge 加载失败、配置损坏 | 很可能 |
| 三级 | 3 | 内存压力、模组异常，加退出码兜底 | 可能 |

输出包含：原因枚举、置信度、标题、建议、证据列表（含原始行号）。支持自定义规则注册。

### 4.3 配置系统

- 键注册表，值类型强转（Text/Whole/Flag/Fractional/Json）
- 三层继承：全局 → 实例 → 临时
- 覆盖追踪：`OverriddenKeys` 能列出被下层覆盖的键
- 快照导出

### 4.4 任务引擎

- 加权进度合并（子任务按权重折算到总进度）
- 任务序列嵌套
- 取消传播
- 失败即停，异常记录在任务状态上
- 后台线程执行，进度事件回调

### 4.5 Java 检测

- 扫描目录识别 JDK，读取主版本
- 版本需求表：1.17+ 要 17、1.20.5+ 要 21（注意：当前实现里 1.18-1.20 返回 17，1.17 返回 16，此表需要复核，见第七节）
- 选择策略：先可用性、后最小主版本
- 路径不存在的 JDK 仍注册，但在选择时降权（这是刻意的设计，见第六节）

### 4.6 实例管理

- 扫描版本目录
- 从目录名解析加载器（`1.20.1-fabric-0.15.0` → Fabric + 0.15.0）
- 隔离模式决定 mods/config/saves 目录位置：None / Mods / Full
- 支持 Vanilla、Forge、NeoForge、Fabric、Quilt、LiteLoader、OptiFine 七种加载器枚举

### 4.7 命令行拼装

`LaunchCommandBuilder.Build()` 输出完整 java 命令行：

```
"java.exe" -Xmx2048m -XX:+UseG1GC -cp "..." 主类 --username ... --uuid ... --accessToken ... --gameDir ... --width ... --height ...
```

含内存参数、GC 预设、额外 JVM/游戏参数、窗口尺寸、全屏开关。

### 4.8 离线登录

离线账号的 UUID 由用户名确定性生成，能直接用于启动。

---

## 五、不能用的功能

按补全难度排序：

| 缺失项 | 现状 | 难度 |
| --- | --- | --- |
| 联机 | 完全缺失（本次明确不做） | 高 |

**除联机外没有未完成项。** Prism BlockedMods 已实现：`ModpackInstaller` 在拿不到文件时把 `blockedmods.json` 写在实例目录旁，只保留未匹配上的条目，全部匹配时删掉文件；`VerifyExtra` 对写入、条目字段（URL / 原因 / 必需或可选）和删除都有断言。

**图形界面已完成**：`Lodestone.Launcher.vbproj` 产出单文件 `bin\Release\Lodestone.exe`，`Lodestone.Core.dll` 以嵌入资源 + `AssemblyResolve` 打进同一文件，单独拷到空目录也能启动。构建顺序必须 Core → Launcher；`RootNamespace` 必须留空（详见 `_HANDOFF.md`）。

**Java 8/17/21/25 选择与自动获取已完成并实测**：`tests\ProbeJavaAll.vb` 逐个从 Adoptium 真实下载、校验 SHA-256、解压，再执行 `java -version` 确认二进制自己报的就是该主版本。

剩下的只有联机这一项。旧版本这里列过的「版本 JSON 解析 / 原版安装 / natives 解压 / 微软登录 / 外置登录 / 整合包安装 / 进程监控」**全部已实现并有测试覆盖**，不要再照旧清单当成待办。

> 更正说明：旧版写的「全项目只有 `Downloader.vb` 一个文件含网络代码」是错的。`MicrosoftAuth.vb` 走设备码 + XBL/XSTS 全流程，`AuthlibAuth.vb` 也是真的 HTTP，另有 `HttpText.vb` 提供统一重试封装。

---

## 六、踩过的坑（换设备会再遇到）

这些不是猜测，是实际编译失败后定位的：

### 6.1 VB 工程配置导致的命名空间缺失

工程设了 `<MyType>Empty</MyType>`，不带 `Microsoft.VisualBasic` 的全局导入。后果：

- `Encoding` 不可用 → 必须写 `System.Text.Encoding`
- `vbCrLf`、`vbLf`、`vbCr` 不可用 → 必须用 `Convert.ToChar(10)`
- `ControlChars` 不可用 → 同上
- `Chr()` 不可用 → 必须用 `Convert.ToChar()`

如果需要这些，要么加 `<Import Include="Microsoft.VisualBasic" />`，要么按上面替换。当前代码采用后者。

### 6.2 `Error` 是 VB 关键字

不能作为属性名。`Public Property Error As String` 报 `BC30183`。已改为 `ErrorMessage`。

### 6.3 参数名遮蔽类型名

`InstanceService.AddRoot(path As String)` 里的 `path` 遮蔽了 `System.IO.Path`，导致 `Path.GetFullPath` 报 `BC30456`。修法：参数改名 `rootDir`，并写全 `System.IO.Path`。

### 6.4 VB 的 List.Contains 不吃 comparer

`List(Of String).Contains(x, comparer)` 报参数过多 `BC30057`。改用 `_roots.Exists(Function(x) String.Equals(x, full, StringComparison.OrdinalIgnoreCase))`。

### 6.5 ReadOnly 属性不能在 RunCore 里赋值

`Public ReadOnly Property Result` 在 `RunCore()` 里赋值报 `BC30526`。必须改成可写属性。

### 6.6 PowerShell 与中文编码

- 控制台中文可能乱码，不能用管道直接读，要先 `Out-File -Encoding utf8` 再用 Python 以 UTF-8 读
- PowerShell 不支持 `&&`，用 `;`
- Python 输出中文要先设 `$env:PYTHONIOENCODING="utf-8"`，否则 `UnicodeEncodeError`
- 内联 Python 的引号转义在 PowerShell 里极易出错，改用 here-string 写临时 `.py` 文件再执行

### 6.7 真实缺陷（已修）

**JavaSelector 过滤不存在路径导致进程崩溃**：原 `Register` 会静默丢弃路径不存在的 JDK，选择器返回 Nothing，调用方空引用 → 进程 exit=-1073741819。改为无条件注册 + 选择时降权，并加 null 防护断言。

**下载失败却无原因**：未知下载源 + 相对地址时，失败结果的 `ErrorMessage` 为空，调用方只看到「下载失败：」。已补明确说明。

### 6.8 设计取舍（刻意为之，别当成 bug 改掉）

- `OptionStrict` 保持 `Off`，便于隐式类型代码编译，与本项目的书写风格一致
- 二元引号用 `Convert.ToChar(34)`，因为 `System.Windows.Forms` 有同名成员遮蔽 `ChrW`
- 源码禁用中文弯引号 `""`，改用 `「」`（VB 解析问题）
- 文件保存 UTF-8 无 BOM

---

## 七、待办事项

### 优先级 1：版本 JSON 解析（启动的硬前提）

需要新建 `src\Versioning\` 模块：

1. 拉取版本清单 `version_manifest_v2.json`
2. 解析单个版本的 `version.json`：`mainClass`、`libraries`、`assetIndex`、`assets`、`arguments`
3. 实现规则求值：`rules` 里的 `os.name` / `os.arch` / `features` 条件筛选
4. 拼装 classpath：本地库路径 + 加载器注入的库
5. 把 `libraries` 转成 `DownloadItem` 列表喂给 `Downloader`

**验收标准**：给定一个版本 ID，能输出非空 mainClass 和非空 classpath，且 LaunchCommandBuilder.Build 不再需要外部传参。

### 优先级 2：原版安装

- 版本隔离目录结构（`versions\<id>\<id>.json`、`<id>.jar`）
- assets 索引下载 + objects 散列文件下载（走 `assets` 源链）
- natives 解压到隔离目录（`libraries` 里的 `natives-windows` classifier）
- 整体包装成 `TaskSequence`，进度加权

### 优先级 3：账号接真实 HTTP

- 微软：设备码流程，`https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode` 取码 → 轮询 token → Xbox Live 认证 → XSTS → Minecraft 认证换 accessToken
- 外置：`authserver` 的 `/authserver/authenticate` 和 `/authserver/refresh`
- 两者都要接进现有 `IAccountProvider` 接口，别改接口形状

### 优先级 4：整合包

- 格式：zip（modrinth/curseforge 导出）、`.mrpack`、CurseForge manifest、MultiMC/Prism 实例、HMCL 导出包、ATLauncher、Technic
- Prism 的 BlockedMods 机制（版权受限模组不自动下载，列给用户手动放）
- overrides 目录覆盖合并

### 优先级 5：进程监控

- 启动后捕获 stdout/stderr 到日志文件
- 进程退出码捕获 → 喂给 `CrashAnalyzer`
- 崩溃日志（`crash-reports` 目录）自动发现

### 优先级 6：图形界面（已完成）

- WPF 单窗口：版本列表 + 安装/启动按钮 + 设置页 + 下载进度条 —— 已完成
- 打包单文件 exe —— 已完成（Core 内嵌 + `AssemblyResolve`）
- 编译环境补齐不得改动系统全局环境 —— 已遵守

---

## 八、接口清单（照着写代码时用）

### 命名空间与类型

```
Lodestone.Core         ServiceHub, EventBus
Lodestone.Settings     SettingScope{GlobalOnly,InstanceOnly,Inherit}
                     SettingValueType{Text,Whole,Flag,Fractional,Json}
                     SettingDef, SettingRegistry, LayeredSettings, ISettingStore, MemorySettingStore
Lodestone.Tasks        TaskState{Waiting,Running,Succeeded,Failed,Canceled}
                     GameTask, ActionTask, TaskSequence, TaskRunner, TaskProgressEventArgs
Lodestone.Downloads    SourceKind{Official,Bmclapi,Mirror,Custom}
                     DownloadSource, SourceChain, DownloadSourceRegistry
                     DownloadItem, DownloadResult, Downloader, DownloadFileTask, DownloadBatchTask
Lodestone.Accounts     AccountKind{Offline,Microsoft,AuthlibInjector,Nide}
                     SessionState{Valid,Expired,RequiresLogin,Broken}
                     AccountSession, IAccountProvider, OfflineAccountProvider,
                     MicrosoftAccountProvider, AuthlibAccountProvider, AccountManager
Lodestone.Instances    LoaderKind{Vanilla,Forge,NeoForge,Fabric,Quilt,LiteLoader,OptiFine}
                     IsolationKind{None,Mods,Full}
                     GameInstance, InstanceService
Lodestone.Launching    JavaRuntime, JavaSelector, LaunchRequest, LaunchCommandBuilder
Lodestone.Crash        CrashCause{Unknown,JavaVersion,JavaMissing,OutOfMemory,ModConflict,
                     ModMissingDependency,WrongModLoader,MissingLibrary,GraphicsDriver,
                     OpenGlNotSupported,AccessViolation,DuplicateMod,CorruptJar,ForgeFailed,ConfigBroken}
                     Confidence{Guess,Likely,Certain}
                     CrashEvidence, CrashRule, CrashReport, CrashAnalyzer
```

### 关键调用方式

```vb
' 下载
Dim dl As New Downloader(DownloadSourceRegistry.CreateDefault(), speedLimitBytesPerSecond:=0)
Dim item As New DownloadItem(url, targetPath) With {.ExpectedSha1 = sha1, .SizeHint = size, .SourceChainKey = "libraries"}
Dim result = dl.Download(item, cancellationToken, Sub(pct, msg) Console.WriteLine(pct & "% " & msg))

' 崩溃分析
Dim analyzer As New CrashAnalyzer()
Dim report = analyzer.AnalyzeFile(logPath, exitCode)
Console.WriteLine(report.Summary())

' 拼命令
Dim req As New LaunchRequest With {.Instance = inst, .Session = session, .Java = java, .MaxMemoryMb = 4096}
Dim cmd = New LaunchCommandBuilder().Build(req, mainClass, classPath)
```

---

## 九、验证现状

五个自检工程，每个自己打印结论并以 exit code 表达结果：

```
SmokeTest      === RESULT: 100 passed, 0 failed ===   不联网
VerifyExtra    === RESULT: 65 passed, 0 failed ===    整合包/加载器/进程监控
VerifyLaunch   === RESULT: 41 passed, 0 failed ===    启动命令行组装
VerifyMods     === RESULT: 43 passed, 0 failed ===    Modrinth（真实 API）
VerifyReal     === RESULT: 19 passed, 0 failed ===    真实下载后验证（约 120s，几百 MB）
```

前四个跑起来很快；`VerifyReal` 要带版本号参数，且会真的下载原版文件，放最后跑。

```powershell
cd C:\Users\Administrator\mcwork\Lodestone
& ".\tests\bin\Release\Lodestone.SmokeTest.exe"
& ".\tests\bin\Release\Lodestone.VerifyExtra.exe"
& ".\tests\bin\Release\Lodestone.VerifyLaunch.exe"
& ".\tests\bin\Release\Lodestone.VerifyMods.exe" 1.21.1 neoforge
& ".\tests\bin\Release\Lodestone.VerifyReal.exe" "$env:LOCALAPPDATA\LodestoneE2E" 1.20.6
```

`VerifyReal` 最近的实测输出：70 个库、3885 个资源、0 失败，耗时 122 秒；生成的命令行 71 个 classpath 条目全部在盘上，`mainClass` 为 `net.minecraft.client.main.Main`，assetIndex 16 的对象 3862 个齐全。

测试覆盖：配置注册与三层继承、任务加权进度与取消、下载源回退与优胜记忆、账号 Provider（含微软设备码流程的状态机部分）、Java 需求表与选择、命令行拼接（含引号与空占位符处理）、实例隔离与加载器解析、下载器传输（SHA1 对照、`.part` 边车、按哈希跳过）、崩溃三级判据、七种整合包格式识别与安装、Modrinth 搜索/版本筛选/依赖递归、真实版本安装。

---

## 十、换设备后第一步做什么

1. 装 .NET Framework 4.8 引用程序集（NuGet 解压即可，不必装完整 SDK）
2. 装 MSBuild（VS Build Tools 或独立 Build Tools）
3. 复制整个 `C:\Users\Administrator\mcwork\Lodestone` 目录
4. 改编译命令里的三个路径环境变量
5. 跑一次编译 + 测试，确认 100 项仍全绿
6. 从优先级 1（版本 JSON 解析）开始

如果第 5 步失败，先查第七节 6.1 的命名空间问题和 6.3 的路径遮蔽问题，这两个最容易在换环境后复发。
