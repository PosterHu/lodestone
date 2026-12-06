# 交接任务书

你接手一个已完成的 VB.NET Minecraft 启动器项目 **Lodestone**。
功能层已完成并实测通过，**剩下唯一的主要任务是按 PCL2 的风格重写 UI**。

工作目录：**当前工作区内的 `Lodestone` 文件夹**（如
`C:\Users\Administrator\Desktop\Deepseek Harness工作区\Lodestone`）。
不需要提权，不需要写工作区外面。

> 早期版本要求放在 `C:\Lodestone` 这种纯 ASCII 路径，因为测试里有个 `.bat`
> 在中文路径下会失败。**这个限制已经修掉了**：那个测试改成用 cmd 内联命令，
> 已验证在含中文的路径下 157 项照样全过。所以**直接 clone 到工作区里就行**。

---

## 立刻要做的事

### 第 1 步：把项目取到工作区

```powershell
cd "<工作区>"
git clone https://github.com/PosterHu/lodestone.git Lodestone
cd Lodestone
```

TLS 报错就加 `-c http.schannelCheckRevoke=false`。

**不要用 `sandbox_permissions` 提权，不要往工作区外面写。** 工作区内完全够用。

### 第 2 步：确认基线是绿的（不要跳过）

```powershell
cd "<工作区>\Lodestone"

$mb = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$roslyn = "<工作区>\tools\roslyn"

& $mb Lodestone.Core.vbproj /p:Configuration=Release `
  /p:VbcToolPath="$roslyn" /p:VbcToolExe=vbc.exe /v:m /nologo
& $mb Lodestone.Launcher.vbproj /p:Configuration=Release `
  /p:VbcToolPath="$roslyn" /p:VbcToolExe=vbc.exe /v:m /nologo
```

然后跑 9 个离线套件，**期望 578 项全过**：

```powershell
cd "<工作区>\Lodestone\tests\bin\Release"
foreach ($e in @("Lodestone.SmokeTest.exe","Lodestone.VerifyExtra.exe",
                 "Lodestone.VerifyLaunch.exe","Lodestone.VerifyAccounts.exe",
                 "Lodestone.VerifyMods.exe","Lodestone.VerifyExport.exe",
                 "Lodestone.VerifyOptions.exe","Lodestone.VerifyAuthlib.exe",
                 "Lodestone.VerifyAttribution.exe")) {
  $out = & ".\$e" 2>&1 | Out-String
  $line = ($out -split "`n" | Where-Object { $_ -match "RESULT:" }) -join ""
  "$e  ->  $($line.Trim())"
}
```

期望值：

| 套件 | 期望 |
|---|---|
| SmokeTest | 101 passed |
| VerifyExtra | 157 passed |
| VerifyLaunch | 52 passed |
| VerifyAccounts | 62 passed |
| VerifyMods | 43 passed（需联网） |
| VerifyExport | 63 passed |
| VerifyOptions | 38 passed |
| VerifyAuthlib | 33 passed |
| VerifyAttribution | 29 passed |

**如果基线不绿，先修好再往下做。** 基线不绿时，后面每个失败都说不清是谁造成的。

### 第 2 步：读 UI 规格并实施

`C:\Lodestone\_handoff\HANDOFF-UI-PCL2.md`

里面写了：PCL2 的布局结构、配色表、控件细节、工程约束、功能入口清单、
离屏渲染脚本用法、建议的实施顺序、完成标准。

**关键要求：不要一次性替换 `MainWindow.xaml`（10 万字符）。**
按规格里的顺序逐块替换，每块都能编译能出图。

### 第 3 步：每改完一块就出图 + 跑测试

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File C:\Lodestone\tools\render-page.ps1 -Page launch
powershell -NoProfile -ExecutionPolicy Bypass -File C:\Lodestone\tools\render-crash.ps1
```

出图在 `C:\Lodestone\_shots\*.png`。

### 第 4 步：提交并推送

```powershell
cd C:\Lodestone
git -c http.schannelCheckRevoke=false add -A
git -c http.schannelCheckRevoke=false commit -m "<说明>"
git -c http.schannelCheckRevoke=false push origin master
```

---

## 项目现状（不要重复做的事）

**已经实测端到端可用的功能**，不要当成待办，也不要重写：

- 原版安装（官方清单 + 镜像回退 + SHA-1 校验）
- Forge 49.2.13 / NeoForge 26.1.2.130 / Fabric 0.20.1 / OptiFine HD_U_I7 / LiteLoader 1.12.2
- Java 8/17/21/25 自动获取（Adoptium + SHA-256 校验 + 解压）
- Modrinth mod 安装（含依赖链）
- 整合包导入：Modrinth `.mrpack` / CurseForge / MultiMC / HMCL
- 整合包导出 `.mrpack`
- LittleSkin 外置登录 + authlib-injector 注入
- 离线启动（从零 Java 开始）
- `options.txt` 注入（默认简体中文、关辅助功能、跳过首次引导）
- 崩溃归因到**具体 mod**（不只是崩溃类型）

**代码结构**（106 个文件，约 2.1 MB）：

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
src/Crash/         三级崩溃分析 + mod 归因
src/UI/            WPF 窗口与对话框  ← 你的工作范围
```

UI 文件：

| 文件 | 大小 | 说明 |
|---|---|---|
| `src/UI/MainWindow.xaml` | 100 KB | 主窗口，**最大最复杂，逐块改** |
| `src/UI/MainWindow.xaml.vb` | 146 KB | 代码后置，事件处理 |
| `src/UI/CrashDialog.vb` | 18 KB | 崩溃窗口（**只改外观，不改逻辑**） |
| `src/UI/PromptDialog.vb` | 5 KB | 输入对话框 |
| `src/UI/LauncherConfig.vb` | 8 KB | 配置读写（要加主题键） |

---

## 编译环境的坑（已踩过，别重复）

1. **必须先 Core 再 Launcher** —— Launcher 把 `Core.dll` 作为嵌入资源打包。
2. **`RootNamespace` 必须留空**（`Lodestone.Launcher.vbproj`）—— 否则 XAML 事件绑定全失效。
3. **不需要提权、不需要 `icacls`** —— 项目放工作区内即可。
   （早期版本因为一个 `.bat` 测试要求 ASCII 路径，那个测试已改成 cmd 内联命令。）
4. **测试进程不能写 `%TEMP%`**（沙箱）—— 临时目录放 exe 同级。
5. **PowerShell 脚本必须 UTF-8 带 BOM** —— 否则 PS 5.1 按 GBK 读中文，解析失败。
6. **渲染脚本用 `Assembly.Load` 按字节加载** —— 改回 `LoadFrom` 会因 `0x80131515` 被拒。
7. **VB 全角引号 `“ ”` 是字符串定界符** —— JSON 字面量里用 `「」`。
8. **不要动 `OptionStrict Off`**，不要改引号风格。
9. **`Chr` / `AscW` / `Encoding` / `vbCrLf` 在 `MyType=Empty` 下不可用。**
10. **局部变量名会遮蔽类型名**（`json`→`Json`、`path`→`Path`）；`sub` 是保留字。
11. **`cmd.exe` 打不开含非 ASCII 字符的 `.bat`** —— 要跑批处理就用内联 `/c "命令 & 命令"`。

---

## 不要做的事

- **不要实现联机** —— 用户明确排除。
- **不要重写功能层** —— 它已通过实测，重写只会引入回归。
- **不要一次性替换 `MainWindow.xaml`** —— 10 万字符，风险极高。
- **不要为了"更好"改 `OptionStrict Off` / 引号风格** —— 会引发大面积编译错误。
- **不要在 UI 里硬编码颜色** —— 全部走 `ResourceDictionary` 样式，否则深色主题做不了。

---

## 完成标准

- [ ] 浅色主题为默认，深色可切换
- [ ] 自绘标题栏（可拖动、可最小化/关闭）
- [ ] 首页三栏 + 版本卡片列表 + 大启动按钮
- [ ] 下载页卡片网格，已安装标记
- [ ] 更多页入口卡片网格
- [ ] 设置页二级导航
- [ ] `HANDOFF-UI-PCL2.md` 第五节功能清单逐条可用
- [ ] 9 个离线测试套件全绿（578 项）
- [ ] `_shots\` 下每个页面都有截图
- [ ] `README.md` / `README-EN.md` 更新 UI 截图与主题说明
- [ ] 提交并推送到 https://github.com/PosterHu/lodestone

---

## 如果你卡住了

- 编译报错 → 先看本文件"编译环境的坑"那一节。
- 测试失败 → 先确认是不是自己改坏的：`git stash` 后重跑。
- 渲染脚本报 `TYPES_NOT_FOUND` → 你改了控件的 `x:Name` 或构造函数签名，
  同步更新 `tools\render-*.ps1`。
- 不确定功能行为 → 看 `src/` 里对应模块，功能层有完整实现和注释。
