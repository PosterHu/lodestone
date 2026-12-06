# Lodestone — 先读这个

> 本文件描述的是 **2026-12-07 的实际状态**。旧版 `README.md` 里写的
> "只是一个类库、没有 UI、启动器外壳还没写" 已经过时，那些内容不要再看。

## 一句话现状

**功能层已完成并实测**：能装原版和各类加载器、能装 mod 和整合包、能启动游戏、
能分析崩溃并指出具体是哪个 mod。产物是单文件 `bin\Release\Lodestone.exe`。

**剩下的是 UI**：界面能用但不好看，需要按 PCL2 的风格重写。
这是本次交接的**唯一主要任务**，规格见 `_handoff/HANDOFF-UI-PCL2.md`。

## 你要做的事

按优先级：

1. **读 `_handoff/HANDOFF-UI-PCL2.md`** —— UI 重写规格，含 PCL2 的布局、
   配色、控件细节、功能入口清单、编译命令、渲染脚本用法、实施顺序。
2. **先把基线跑绿** —— 编译 + 跑 9 个离线测试套件，确认 578 项全过，
   再动任何代码。基线不绿的话，后面每个失败都说不清是谁造成的。
3. **按规格逐块重写 UI** —— 不要一次性替换 `MainWindow.xaml`（10 万字符）。
4. **每步出图 + 跑测试**，最后提交并推送。

## 本机环境（已经配好，不用重装）

| 东西 | 位置 | 说明 |
|---|---|---|
| 项目 | 工作区内的 `Lodestone` 文件夹 | 不需要提权，放工作区内即可 |
| MSBuild | `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe` | 系统自带，含 WPF WinFX targets |
| VB 编译器 | `<工作区>\tools\roslyn\vbc.exe` | 系统自带的 vbc 是 VB11，不认 `NameOf` |
| 引用程序集 | `<工作区>\tools\refasm48\` | 可选；不指定也能编，会从 GAC 取 |

如果 `tools\roslyn` 不存在，用同目录下的 `lode-toolchain.zip` 解压到 `tools\roslyn`。

**不需要提权，也不需要 `icacls`** —— 项目放工作区内直接编译即可。
只有当 vbc 真的对 `obj\Release` 报 BC2012 Access Denied 时，才需要放宽完整性级别：

```powershell
icacls <项目路径> /setintegritylevel "(OI)(CI)L:NW"
```

## 编译

```powershell
$mb = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$roslyn = "<工作区>\tools\roslyn"

# 必须先 Core：Launcher 会把 Core.dll 嵌进 exe
& $mb Lodestone.Core.vbproj     /p:Configuration=Release `
  /p:VbcToolPath="$roslyn" /p:VbcToolExe=vbc.exe /v:m /nologo
& $mb Lodestone.Launcher.vbproj /p:Configuration=Release `
  /p:VbcToolPath="$roslyn" /p:VbcToolExe=vbc.exe /v:m /nologo
```

## 基线测试（改动前必须全绿，共 578 项）

```
tests\bin\Release\Lodestone.SmokeTest.exe          101 passed
tests\bin\Release\Lodestone.VerifyExtra.exe        157 passed
tests\bin\Release\Lodestone.VerifyLaunch.exe        52 passed
tests\bin\Release\Lodestone.VerifyAccounts.exe      62 passed
tests\bin\Release\Lodestone.VerifyMods.exe          43 passed   ← 需要联网
tests\bin\Release\Lodestone.VerifyExport.exe        63 passed
tests\bin\Release\Lodestone.VerifyOptions.exe       38 passed
tests\bin\Release\Lodestone.VerifyAuthlib.exe       33 passed
tests\bin\Release\Lodestone.VerifyAttribution.exe   29 passed
```

每个都打印 `=== RESULT: N passed, M failed ===`，失败时退出码非零。

## 已经实测可用的功能（不要再当成待办）

这些不是"写了没测"，是真的端到端跑通过：

- **原版安装**：官方清单 + 镜像回退 + SHA-1 校验
- **Forge 49.2.13**（Java 17）、**NeoForge 26.1.2.130**（Java 25）、**Fabric 0.20.1**
- **OptiFine HD_U_I7**、**LiteLoader 1.12.2**
- **Java 8 / 17 / 21 / 25 自动获取**：Adoptium 下载、SHA-256 校验、解压
- **Modrinth mod 安装**（含依赖链）
- **整合包导入**：Modrinth / CurseForge / MultiMC / HMCL
- **整合包导出**：`.mrpack`，632 字节就能表示一个 1.3 MB 的 mod
- **LittleSkin 外置登录** + authlib-injector 注入（游戏日志确认 `Setting user: PostHu`）
- **离线启动**（从零 Java 开始，启动器自己下）
- **options.txt 注入**：默认简体中文、关辅助功能、跳过首次引导弹窗
- **崩溃归因到具体 mod**（不是只判断崩溃类型）

## 已知缺口（除 UI 外）

| 缺口 | 现状 | 建议 |
|---|---|---|
| **UI 重写** | 能用但不好看 | **本次主任务**，见 `HANDOFF-UI-PCL2.md` |
| 微软正版登录 | 代码完整，但需要用户自己的 Azure Client ID 才能实测 | 等用户提供 ID |
| 启动器自更新 | 未实现 | 低优先级 |
| 公告 / 通知 | 未实现 | 低优先级 |
| 皮肤/披风上传 | 未实现 | 低优先级 |
| 存档 NBT 编辑 | 只做了浏览，没做编辑 | 低优先级 |
| 下载源切换 UI | 下载源逻辑已有多源回退，但界面上没有手动切换入口 | 中优先级 |
| 联机 | **用户明确不做，不要实现** | — |

## 这个项目上已经付过代价的坑

详见 `HANDOFF-UI-PCL2.md` 第三节。这里只列最容易再次踩到的：

1. **中文路径** → 测试里的 `.bat` 报"系统找不到指定的路径"。项目放 `C:\Lodestone`。
2. **先编 Launcher 不编 Core** → Launcher 把 Core 作为嵌入资源，顺序不能反。
3. **`RootNamespace` 非空** → XAML 事件绑定全部失效。
4. **沙箱下测试进程不能写 `%TEMP%`** → 所有临时目录放 exe 同级。
5. **PowerShell 脚本必须 UTF-8 带 BOM** → 否则 5.1 按 GBK 读中文，解析失败。
6. **渲染脚本用 `Assembly.Load` 按字节加载** → 改回 `LoadFrom` 会被
   `0x80131515`（远程位置）拒绝加载。
7. **VB 全角引号 `“ ”` 是字符串定界符** → JSON 里写字面量要用 `「」`。

## 关于交接包里的其他文件

- `AI-BRIEF.md` / `AI-BRIEF.pdf`、`HANDOFF-zh.md` / `HANDOFF-zh.pdf`：
  上一轮交接写的，**功能清单部分已经过时**（那时还没有 UI），
  但第六节"踩过的坑"和编译环境说明仍然有效。
- `LOCAL-ENV.md`：上一台机器的环境笔记。
- 以本文件 + `HANDOFF-UI-PCL2.md` 为准。

## 版权

`ACKNOWLEDGEMENTS.md` 必须保留。代码里没有其他启动器的源码，
但架构思路参考了它们，该文件是这份归属声明的形式。分发时不要删。

## 仓库

https://github.com/PosterHu/lodestone （公开，`master` 分支）

远端已配置好。推之前如果遇到 TLS 报错，加 `-c http.schannelCheckRevoke=false`。
