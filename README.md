# Lodestone

一个用 VB.NET 编写的 Windows Minecraft 启动器，基于 .NET Framework 4.8。

> **当前版本：0.9.3-beta.4（测试版）** —— 功能可用，但仍可能有 bug。
> 下载：[Releases](https://github.com/PosterHu/lodestone/releases/latest)

Lodestone 可以解析版本清单、安装原版与带加载器的版本、管理 Mod 与整合包、启动游戏，
并在游戏崩溃时分析原因。它打包为单个 `Lodestone.exe` —— 核心库作为嵌入资源一起打包，
分发时不需要额外的 DLL。

界面参考 PCL2 重新设计：青绿色主色、圆角卡片、左侧窄导航、自绘标题栏，
支持浅色 / 深色主题切换。

> English version: [README-EN.md](README-EN.md)

## 功能

### 安装

- **原版**：从官方清单安装，支持镜像回退（Mojang → BMCLAPI 等）、断点续传与 SHA-1 校验。
- **Forge / NeoForge**：下载官方安装器并真实执行。
- **Fabric / Quilt**：拉取加载器 profile 并写入版本 JSON。
- **OptiFine**：现代版本无头运行真实安装器，旧版本写入 TweakClass 覆盖层。两条路径都已实测。
- **LiteLoader**：作为 JSON 覆盖层安装。
- **Java 自动获取**：从 Adoptium（Temurin）按需下载，SHA-256 校验后解压到
  `<游戏目录>\runtime`，国内走清华 / 华为镜像。

### Mod 与整合包

- **Modrinth 搜索**、按加载器与游戏版本过滤版本列表、安装时自动补齐依赖链。
- **整合包导入**：支持 Modrinth `.mrpack`、CurseForge、MultiMC / Prism 三种格式。
- **整合包导出**（`.mrpack`）：
  - Modrinth 能识别的 mod 只记录 CDN 地址与 SHA-1，一个装了 1.3 MB mod 的包只有 632 字节；
  - 识别不了的 mod 自动连同文件一起打包，不会静默丢失；
  - `config`、`resourcepacks`、`shaderpacks` 等目录随包带走，存档默认不收（可开启）；
  - 生成的包能被本启动器的导入器原样读回。
- **本地 Mod 管理**：列出、启用 / 禁用、删除、检查更新。

### 账号

- **加载器安装（并入原版页）**：在「下载 → 原版」里点选一个 Minecraft 版本后，
  同页直接展开 Forge / NeoForge / Fabric / Quilt / OptiFine / LiteLoader 六个可点整行的条目，
  状态实时显示「可以添加 / 获取中…… / N 个版本可选 / 没有可用版本 / 查询失败」；
  点整行展开版本下拉，选好后行内显示版本号，可再点更换。底部「开始下载」一次装完：
  没选加载器就只装原版，选了就先装原版再装加载器，加载器的 Minecraft 版本自动跟随所选版本。
- **微软正版登录**：设备码 → Xbox Live → XSTS → 档案。设备码出现时自动复制到剪贴板，
  并提供「在浏览器中打开」「复制代码」两个按钮；打开的地址已带 `?otc=<设备码>`，
  授权页无需手动输入。未配置 Client ID 时会说明需要自己的 Azure 应用 ID，
  并给出「如何获取 Client ID」的指引。
- **离线登录**：自动生成 UUID。
- **离线账户**：可以，而且能在「更多 → 账户」页直接改名（设置页的玩家名同步）。
  UUID 由名字确定性生成，改名后 UUID 随之更新，界面会提示新旧 UUID 及对存档的影响。
- **外置登录**：通过 authlib-injector 接入皮肤站。

账号令牌用 DPAPI 加密，按 Windows 用户隔离。

### 启动与诊断

- **命令行构建**：同时支持旧式 `minecraftArguments` 与新式带规则的 `arguments`，
  解压 natives、替换占位符、剔除离线账号下无值的参数。
- **启动设置**：每次启动前把语言与辅助功能开关写入 `options.txt`
  （游戏退出时会重写该文件，所以必须每次重新应用）。默认简体中文、关闭辅助功能，
  两项都可在设置页关闭。
- **进程监控**：捕获 stdout / stderr、退出码与 `crash-reports/`，交给三级崩溃分析器判因。
- **失败可见**：安装或下载前先确认游戏目录存在且**可写**；不可写时给出可操作的中文提示
  （写明原因、路径、下一步点哪里，并推荐一个具体目录），设置页的目录输入框下方会直接
  标红并提供「用推荐目录 / 打开父目录」。日志页有「复制日志 / 另存为」。全局异常处理器兜住
  界面线程与后台线程的未处理异常，任何错误都会显示出来并写入
  `%APPDATA%\Lodestone\crash.log`，窗口不会无声消失。
- **模组归因**：分析器不只判断“哪类崩溃”，还会读取 `mods/` 里每个 jar 的
  `neoforge.mods.toml` / `fabric.mod.json` 与包前缀，指出最可能是哪个模组导致的，
  并在崩溃窗口里列出判定依据与其他候选。共用的包前缀（例如 Sodium 与 Sodium Extra
  都在 `net.caffeinemc.mods` 下）不会被当成两个元凶。

### 界面

界面按 PCL2 的设计语言重写：左侧窄导航栏（启动 / 下载 / 更多 / 设置）+ 右侧圆角卡片内容区，
青绿色主色（`#0FBFA8`），自绘标题栏（可拖动、最小化、关闭，无系统标题栏）。

- **浅色主题为默认**，在「设置 → 关于 → 外观主题」可切换到深色；切换立即生效并保存到配置。
  所有颜色都定义在 `src/UI/Theme/Light.xaml` 与 `Dark.xaml` 的 `ResourceDictionary` 中，
  控件样式统一放在 `Styles.xaml`，界面里没有硬编码颜色。
- **启动页**：版本列表卡片 + 搜索框、当前版本大卡片、占满宽度的大启动按钮、加载器徽标、
  快捷入口卡片、实时日志、缺 Java 自动下载开关。
- **下载页**：子导航（原版 / 模组 / 整合包 / 加载器），其中「加载器」与「原版」是同一个页面。
  原版页是按年份折叠的版本列表（可搜索、可排序），点一个版本即锁定它并展开六个加载器行；
  已安装的版本标绿并显示「已安装」。Mod 页打开即按**下载量降序**加载 Modrinth 热门列表，
  卡片显示图标、作者和紧凑下载量（1.2M / 340K），顶部搜索框输入后改为按相关度排序，
  清空即回到热门列表；没有带加载器的实例时仍可浏览，只是安装前会提示并给「去装加载器」按钮。
- **更多页**：整合包导入 / 导出、Mod 搜索、关于、崩溃日志分析五个入口卡片。
- **设置页**：启动 / 目录与身份 / 关于三级二级导航，主题切换在「关于」分栏。
- 崩溃窗口（`CrashDialog`）跟随同一套浅色 / 深色配色，保留模组归因逻辑。

四个主页面之外，仍有版本设置（每实例内存 / 窗口覆盖、Mod 管理、存档浏览）、账号管理、
Mod 搜索安装、整合包导入导出、加载器查询安装等全部功能入口。

## 编译

工程直接用 MSBuild 编译，不需要 Visual Studio IDE，也没有 `.sln`。

| 用途 | 需要什么 |
|---|---|
| MSBuild | Visual Studio Build Tools，或 .NET Framework 4.8 自带的 `MSBuild.exe` |
| VB 编译器 | Roslyn（`vbc.exe`）——若要使用 `NameOf` 等新语法；系统自带的 VB 11 太旧 |
| 引用程序集 | .NET Framework 4.8 targeting pack，或 NuGet 包 `Microsoft.NETFramework.ReferenceAssemblies.net48` 解压到任意目录 |

```powershell
$env:FrameworkPathOverride = "<v4.8 引用程序集目录>"
$mb = "<MSBuild.exe>"

# 必须先编译 Core：Launcher 会把 Core.dll 嵌进 exe。
& $mb Lodestone.Core.vbproj     /p:Configuration=Release /v:m /nologo
& $mb Lodestone.Launcher.vbproj /p:Configuration=Release /v:m /nologo
```

如果 MSBuild 找到的是系统自带的旧 VB 编译器，需要指向 Roslyn：

```powershell
& $mb Lodestone.Core.vbproj /p:Configuration=Release `
  /p:VbcToolPath="<含 vbc.exe 的目录>" /p:VbcToolExe=vbc.exe
```

产物是 `bin\Release\Lodestone.exe`，单文件，无额外依赖。

## 测试

每个测试都是自检式控制台程序，打印 `=== RESULT: N passed, M failed ===`，
失败时返回非零退出码。

| 套件 | 覆盖内容 | 联网 |
|---|---|---|
| `SmokeTest` | 核心单元：设置、任务、下载、崩溃规则、账号、Java | 否 |
| `VerifyExtra` | 整合包格式、实例扫描 / 重命名、每实例设置、进程监控 | 否 |
| `VerifyLaunch` | 新旧两种版本的命令行构建 | 否 |
| `VerifyAccounts` | DPAPI 账号存储往返 | 否 |
| `VerifyOptions` | `options.txt` 语言与辅助功能写入 | 否 |
| `VerifyExport` | 整合包导出两种模式与往返读取 | 否 |
| `VerifyAuthlib` | 外置登录、档案绑定、令牌刷新 | 否 |
| `VerifyAttribution` | 崩溃日志到具体模组的归因 | 否 |
| `VerifyMods` | Modrinth 搜索、列表、安装、依赖链 | 是 |
| `VerifyReal` | 完整原版安装与真实命令行 | 是 |
| `VerifyLoader` | Fabric 安装、Quilt / Forge 列表 | 是 |
| `VerifyForge` | 真实 Forge 安装器端到端 | 是 |
| `VerifyNeoForge` | 真实 NeoForge 安装器端到端 | 是 |
| `VerifyOptiFine` | 原版安装后接真实 OptiFine 安装器端到端 | 是 |
| `ProbeJavaAll` | Java 8 / 17 / 21 / 25 的获取与选择 | 是 |

在 `tests\bin\Release` 下运行对应的 exe。联网套件首次运行会下载几百 MB。

## 目录结构

```
src/Core/          服务定位器、JSON 读写
src/Settings/      扁平配置键与每实例分层
src/Tasks/         带权重的进度序列
src/Downloads/     多源下载引擎、HTTP 辅助
src/Accounts/      微软 / 离线 / 外置登录，DPAPI 存储
src/Versioning/    版本 JSON、清单、解析器、目录布局
src/Installer/     原版与各加载器
src/Launching/     Java 发现与获取、命令行、进程监控、启动设置
src/Mods/          Modrinth 客户端、Mod 安装器、本地 Mod 服务
src/Modpacks/      整合包读取、安装与导出
src/Crash/         三级崩溃分析
src/UI/            WPF 窗口与对话框
```

## 说明

- `local-secrets/` 存放可选的编译期微软应用 ID，用于个人构建。该目录被 git 忽略；
  没有它时编译公开版本，运行时再要求填写。见 `local-secrets/README.txt`。
- `local-libs/` 是手工补件目录：当所有可达的 Maven 源都缺少某个依赖时，
  把 jar 放进去，安装流程会优先使用。见 `local-libs/README.txt`。
- 本项目的行为参考了其他启动器，版权归属声明见 `ACKNOWLEDGEMENTS.md`，
  分发时必须保留。

## 许可

见 `LICENSE`。
