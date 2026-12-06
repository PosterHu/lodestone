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

## 本机实测基线（2026-12-06）

| 套件 | 结果 |
|---|---|
| SmokeTest | 101/101 |
| VerifyExtra | 142/142 |
| VerifyLaunch | 52/52 |
| VerifyAccounts | 62/62 |
| VerifyForge（真下载 7.6MB 安装器 + Java 17 实跑） | 10/10 |
| VerifyNeoForge 1.21.1（真安装器 + Java 21 实跑） | 18/18 |

NeoForge 的 JarJarFileSystems:0.4.0 在本机不再是阻塞：官方 maven.neoforged.net 可直连，
21.1.268 全程在线装完。`local-libs` 补件方案没有用到。

## 代码改动（相对交接包，均为本机环境适配 + 两个真 bug 修复）

1. `tests\SmokeTest.vb` / `VerifyExtra.vb` / `VerifyLaunch.vb` / `VerifyAccounts.vb` /
   `VerifyForge.vb` / `VerifyNeoForge.vb` / `VerifyLoader.vb` — scratch 目录 exe 化。
2. `tests\VerifyForge.vb` / `VerifyNeoForge.vb` — FindJavaHome 指向本机 runtime。
3. `tests\VerifyNeoForge.vb` ProbeLaunch — 传 MC 版本而非 loader 版本 id（SelectRuntime 解析
   "neoforge-21.1.268" 前导整数得 0，永远匹配不到 Java 21）。
4. `src\Installer\LoaderInstaller.vb` — 安装器 JVM 加 `-Djava.io.tmpdir=<游戏根目录>`，
   修 Forge/NeoForge 安装在沙箱主机上 100% 失败的问题（对原机无影响）。