# Lodestone — 本机（20236 / DSH 主机）环境速记

> 2026-12-06 由接手会话整理。原机交接见 `交接说明.md` 与 `_handoff/AI-BRIEF.md`，本文只记**本机特有**的差异。

## 当前项目位置

```
C:\Lodestone          ← 主线（从 DSH 工作区搬出，原因见下）
```

**不要放回 `C:\Users\18236\Desktop\Deepseek Harness工作区\` 下编译**：那个工作区路径含中文
（"工作区"），测试里 cmd.exe 生成的 .bat 会按 GBK 解析 UTF-8 字节，非 ASCII 路径全部失效
（VerifyExtra 的 crash-capture 一组就挂在"系统找不到指定的路径"）。项目必须在纯 ASCII 路径下。

另外：DSH 沙箱里编译器子进程以 Low 完整性级别运行，`C:\Lodestone` 已打上
`(OI)(CI) Low:NW` 强制完整性标签——移动/复制目录后需要重打：

```powershell
icacls C:\Lodestone /setintegritylevel "(OI)(CI)L:NW"
```

缺这个标签时 vbc 报 BC2012（对 obj\Release\*.dll 拒绝访问），pwsh 自己却写得进，极易误判成杀软。

## 编译三件套（本机实际路径）

| 用途 | 本机路径 | 来源 |
|---|---|---|
| MSBuild | `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe` | in-box 4.8，自带 WPF WinFX targets |
| vbc（Roslyn 4.8） | `C:\Users\18236\Desktop\Deepseek Harness工作区\tools\roslyn\vbc.exe` | NuGet Roslyn toolset 解压；in-box vbc 是 VB11，不认 NameOf |
| v4.8 引用程序集 | `C:\Users\18236\Desktop\Deepseek Harness工作区\tools\refasm48` | NuGet `Microsoft.NETFramework.ReferenceAssemblies.net48` 1.0.3 解压 |

构建命令（顺序不能反，Launcher 嵌入 Core.dll）：

```powershell
$L = "C:\Lodestone"
$env:FrameworkPathOverride = "C:\Users\18236\Desktop\Deepseek Harness工作区\tools\refasm48"
$mb = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$vt = "/p:VbcToolPath=C:\Users\18236\Desktop\Deepseek Harness工作区\tools\roslyn"
$ve = "/p:VbcToolExe=vbc.exe"
& $mb "$L\Lodestone.Core.vbproj" /p:Configuration=Release /v:m /nologo $vt $ve
& $mb "$L\Lodestone.Launcher.vbproj" /p:Configuration=Release /v:m /nologo $vt $ve
```

不需要 MSBuildSDKsPath（in-box MSBuild 用自己的 4.0 targets 即可）。

## 网络

- `api.nuget.org` PowerShell 直连可用（TLS1.2）；`nuget.azure.cn` 已停。
- Adoptium API + 清华 TUNA 镜像可达，JavaProvisioner 的镜像链直接有效。

## Java 运行时（本机原本一个都没有）

```
C:\Lodestone\runtime\java-17   Temurin 17.0.21.1 JRE（SHA256 已对 Adoptium 校验）
C:\Lodestone\runtime\java-21   Temurin 21.0.13.1 JRE（同上）
```

测试的 FindJavaHome/FindJava 硬编码了原机路径，本机已改为指向这两个目录。

## 沙箱要点（child process 不能写 %TEMP%）

vbc/java/cmd 等子进程写 `%TEMP%` 一律 AccessDenied。测试套件的 scratch 目录已全部改为
exe 同级目录（`tests\bin\Release\` 下）；`LoaderInstaller.RunJava` 给安装器 JVM 加了
`-Djava.io.tmpdir=<游戏根目录>`。新写测试不要用 `Path.GetTempPath()`。

## 本机实测基线（2026-12-06 全部跑完）

| 套件 | 结果 | 实测耗时 | 说明 |
|---|---|---|---|
| SmokeTest | 101/101 | 1s | 离线，核心库单元 |
| VerifyExtra | 157/157 | 5s | 离线，含 SaveSettings 往返 |
| VerifyLaunch | 52/52 | 1s | 离线，命令行构建 |
| VerifyAccounts | 62/62 | 4s | 离线，DPAPI 往返 |
| VerifyMods | 43/43 | 16s | 联网，Modrinth 全链路 |
| VerifyReal | 20/20 | 103s | 联网，真实原版 1.20.1 安装（64 库 + 3600 资源） |
| VerifyLoader | 全通过 | ~30s | 联网，Fabric 真实安装 + Quilt/Forge 列表 |
| VerifyForge | 10/10 | 81s | 联网，真实 7.6MB 安装器 + Java 17 |
| VerifyNeoForge | 18/18 | 365s | 联网，真实 6.7MB 安装器 + Java 21 |
| VerifyOptiFine | 15/15 | 864s | 联网，真实 7.2MB 安装器 + 原版底包 |
| ProbeJavaAll | 51/51 | 24s | 联网，Java 8/17/21/25 真实下载+启动验证 |

**全绿，总计 8 分钟出头**（不含首次下载的一次性流量）。

## OptiFine 安装的三个坑（已修，勿回退）

现代 OptiFine 安装器（1.14+）是个 Swing 程序，launcher 要无头驱动它，必须同时满足：

1. **传字面量参数 `QUIET`** —— 这是它唯一的命令行模式。不传就打开 InstallerFrame 等鼠标点击，
   无头环境下永久挂起。
2. **重定向 `%APPDATA%`** —— 它按 `%APPDATA%\.minecraft` 找游戏目录，**不认** `-Duser.home`。
   不重定向就会写进真实用户目录，launcher 找不到产物。scratch 目录结构必须是
   `<appdata>\.minecraft\versions\<mc>\<mc>.{json,jar}`。
3. **不能给下载的 jar 设 SizeHint** —— 老版安装器约 300KB，现代版约 7MB，硬编码尺寸会把所有
   镜像都判成"大小不符"。

另外 `-Djava.awt.headless=true` 是必需的：`QUIET` 结束时仍会弹成功对话框。headless 模式把这个
对话框变成异常（在文件**已写入之后**），所以判定成功要看版本 json 是否落盘，不能只看退出码。

## LiteLoader

无 java 调用，纯 JSON 叠加。实测 1.12.2 真实安装成功（13 个构建的在线列表，overlay json 带
inheritsFrom / LiteLoaderTweaker / launchwrapper）。

## Java 8 解压偶发失败

ProbeJavaAll 首次全量跑时 Java 8 解压报 AccessDenied，同一套代码第二次跑就正常（175 个文件
齐全），单独连跑三次也全成功。属于一次性环境抖动（大概率是杀软扫描 38MB 解压），不是代码缺陷。
若再遇到，重跑即可。