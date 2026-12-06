# Lodestone UI 重写规格（参考 PCL2）

本文件是**唯一权威的 UI 任务书**。功能层已完成并有测试覆盖，不要重写功能层；
本次工作范围是**把界面重写成 PCL2 的形态与观感**。

> 交接背景：原开发者被告知"先不做 UI，只先确认功能可以用就行"，因此 UI 一直停在
> "能用但不好看"的深色自定义布局。现在明确要求按 PCL2 重写。功能层不要再动，
> 除非重写 UI 时发现真实缺陷。

---

## 一、目标与判定标准

重写完成后应当达到：

1. 截图放在 PCL2 旁边，**普通用户能看出是同一类启动器**（布局语言、配色、控件圆角与间距、字号层级）。
2. 所有现有功能入口**不丢失**（见第五节清单，逐条勾掉）。
3. 每个页面都能用 `tools/render-*.ps1` 离屏渲染出 PNG，用于比对（见第六节）。
4. 现有 9 个离线测试套件仍然全绿（UI 改动不应触碰 Core）。

---

## 二、PCL2 的界面特征（要复刻的点）

不是抄像素，是抄这几条**设计语言**：

### 2.1 整体结构

```
┌────┬──────────────────────────────────────────────┐
│ 图 │  顶部标题栏（版本名 / 页面标题 + 右侧小按钮）   │
│ 标 ├──────────────────────────────────────────────┤
│ 导 │                                              │
│ 航 │   内容区（圆角卡片，卡片内留白较大）           │
│ 栏 │                                              │
└────┴──────────────────────────────────────────────┘
```

- **左侧窄导航栏**：图标 + 文字竖排，选中项有**左侧竖条高亮 + 背景色块**。
  PCL2 的导航项是「启动 / 下载 / 更多 / 设置」，当前项目已一致，保留。
- **右侧内容区**：不是一整块，而是**多个圆角卡片堆叠**，卡片间距 8~12px。
- **无系统标题栏**：PCL2 是自绘标题栏（`WindowStyle=None` + `WindowChrome`），
  顶部可拖动、右上角最小化/关闭。这一点对"像 PCL2"贡献最大，**必须做**。

### 2.2 配色

PCL2 默认是**浅色**主题，主色是它那个标志性的**青绿色**：

| 用途 | 颜色 | 说明 |
|---|---|---|
| 窗口背景 | `#F0F2F5` | 浅灰，不是纯白 |
| 卡片背景 | `#FFFFFF` | 纯白，靠圆角+浅边框区分 |
| 卡片边框 | `#E3E6EA` | 1px |
| 主色（强调） | `#0FBFA8` | PCL2 的青绿，用于主按钮、选中态、进度条 |
| 主色悬停 | `#12D3B9` | |
| 主色按下 | `#0AA793` | |
| 正文文字 | `#2C2F33` | |
| 次要文字 | `#7A828C` | |
| 危险/删除 | `#E5484D` | |
| 卡片圆角 | 8px | 按钮 6px |

字体：`Microsoft YaHei UI`，正文 13px，卡片标题 15px 半粗，页面大标题 20px 半粗。

**必须同时保留深色主题**：现有 `LauncherConfig` 已有配置项，加一个 `Theme` 键，
浅色为默认。深色配色按同样角色映射即可（背景 `#1B1D21`、卡片 `#24272C`、
主色不变，因为青绿在深色上更好看）。

### 2.3 首页（启动页）

PCL2 首页的骨架，从左到右三栏：

```
┌──────────────┬────────────────────────┬─────────────┐
│ 版本列表      │  当前版本大卡片          │  快捷入口    │
│ （可滚动）    │  - 版本名（大字）        │  - 版本设置  │
│ ┌──────────┐ │  - 加载器徽标            │  - 账号管理  │
│ │ 1.20.1   │ │  - [ 启动游戏 ] 主按钮   │  - 打开目录  │
│ │ Forge    │ │  - 内存/窗口/加载器 摘要  │  - 刷新      │
│ └──────────┘ │                        │             │
│ ┌──────────┐ │  下方：日志区（可折叠）   │             │
│ │ 26.1.2   │ │                        │             │
│ └──────────┘ │                        │             │
└──────────────┴────────────────────────┴─────────────┘
```

要点：
- 版本列表项是**卡片**，选中项有主色左边框 + 浅主色背景。
- 启动按钮**占满卡片宽度**，高约 48px，主色填充、白字、圆角 6px。
- 加载器显示为**小徽标**（Forge / NeoForge / Fabric / Quilt / OptiFine / 原版），
  用不同浅色底 + 深色字。
- 启动中时按钮变成「结束游戏」，背景转红；同时显示运行时长。
- 版本列表顶部有搜索框（PCL2 有），能按名字过滤。

### 2.4 下载页

PCL2 的下载页是**左侧分类 + 右侧内容**：

- 分类：游戏本体 / 加载器（Forge、NeoForge、Fabric、Quilt、OptiFine、LiteLoader）/ Mod / 整合包
- 右侧是**卡片网格**：每张卡显示版本号、类型徽标、发布日期，右上角「安装」按钮。
- 已安装的版本要标灰并显示「已安装」。
- 顶部有 Minecraft 版本下拉 + 加载器版本下拉（现有 `DownloadTabs` 已有此结构，改造外观即可）。

### 2.5 更多页

PCL2 的"更多"是**入口卡片网格**，每张卡一个功能：
当前项目对应：整合包导入 / 整合包导出 / Mod 搜索 / 崩溃日志分析 / 关于。

### 2.6 设置页

PCL2 设置是**左侧二级导航 + 右侧表单**，表单是「标签在上、控件在下」的竖排，
分组之间有分隔线和分组标题。当前项目已有三个分组（启动 / 目录 / 关于），
改成二级导航即可。

### 2.7 控件细节（决定"像不像"的部分）

- **按钮**：圆角 6px，无边框，悬停变亮 8%，按下变暗。主按钮青绿填充，次按钮白底+浅边框。
- **输入框**：圆角 6px，1px 边框，聚焦时边框变主色 + 外发光 2px 半透明。
- **下拉框**：同输入框，右侧有 chevron。
- **复选框**：PCL2 是方形圆角 3px，选中填主色 + 白色对勾（不是系统默认样式）。
- **列表项**：悬停浅灰，选中浅主色。
- **滚动条**：细（6px），圆角，半透明灰，悬停加深。
- **对话框**：居中、圆角、有阴影、遮罩层半透明黑。

这些都要做成 `ResourceDictionary` 里的**样式（Style）**，不要在每个控件上写内联属性。

---

## 三、工程约束（务必遵守，否则编译不过）

1. **必须先编译 Core，再编译 Launcher**：Launcher 把 `Core.dll` 作为嵌入资源打包。
2. `Lodestone.Launcher.vbproj` 的 `RootNamespace` **必须留空**，否则 XAML 里的事件绑定全部失效。
3. **不要动** `OptionStrict Off`，不要改引号风格，不要引入 `ChrW`。
4. **项目放在工作区内即可**，不需要提权。早期版本因为一个 `.bat` 测试要求纯
   ASCII 路径，那个测试已改成 cmd 内联命令，含中文的路径已验证 157 项全过。
5. 如果确实遇到 vbc 对 `obj\Release` 报 BC2012 Access Denied（完整性级别问题），
   才需要：
   ```powershell
   icacls <项目路径> /setintegritylevel "(OI)(CI)L:NW"
   ```
6. 测试进程**不能写 `%TEMP%`**（沙箱限制），所有测试临时目录都在 exe 同级。
7. VB 陷阱（已踩过，别重复）：
   - 全角引号 `“ ”` 会被当成字符串定界符
   - `Chr` / `AscW` / `Encoding` / `vbCrLf` 在 `MyType=Empty` 下不可用
   - 局部变量名会遮蔽类型名（`json`→`Json`、`path`→`Path`）
   - `dir` 与 `Dir()` 冲突
   - `sub` 是保留字，不能当变量名

---

## 四、编译与验证命令

```powershell
$mb = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$roslyn = "<工作区>\tools\roslyn"
$ref = "<工作区>\tools\refasm48"

# 先 Core
& $mb Lodestone.Core.vbproj /p:Configuration=Release `
  /p:VbcToolPath="$roslyn" /p:VbcToolExe=vbc.exe /v:m /nologo

# 再 Launcher
& $mb Lodestone.Launcher.vbproj /p:Configuration=Release `
  /p:VbcToolPath="$roslyn" /p:VbcToolExe=vbc.exe /v:m /nologo
```

产物：`bin\Release\Lodestone.exe`（单文件，无额外依赖）。

**每次改完 UI 必须跑离线测试**（9 个套件，共 578 项，改动前基线全绿）：

```
tests\bin\Release\Lodestone.SmokeTest.exe          101 passed
tests\bin\Release\Lodestone.VerifyExtra.exe        157 passed
tests\bin\Release\Lodestone.VerifyLaunch.exe        52 passed
tests\bin\Release\Lodestone.VerifyAccounts.exe      62 passed
tests\bin\Release\Lodestone.VerifyMods.exe          43 passed
tests\bin\Release\Lodestone.VerifyExport.exe        63 passed
tests\bin\Release\Lodestone.VerifyOptions.exe       38 passed
tests\bin\Release\Lodestone.VerifyAuthlib.exe       33 passed
tests\bin\Release\Lodestone.VerifyAttribution.exe   29 passed
```

`VerifyMods` 需要联网（Modrinth）。其余全部离线。

---

## 五、功能入口清单（重写后逐条核对，不许丢）

### 首页
- [ ] 版本列表（扫描已安装实例，显示名字 + 加载器徽标）
- [ ] 搜索 / 过滤版本
- [ ] 新建实例、重命名、删除实例
- [ ] 刷新、打开游戏目录
- [ ] 启动游戏（含"启动中/结束游戏"状态切换、运行时长）
- [ ] 内存 / 窗口尺寸 / 加载器 摘要显示
- [ ] 日志区（实时 stdout/stderr）
- [ ] 缺 Java 时自动下载的开关（现有 `ChkAutoJava`）
- [ ] 当前账号显示

### 版本设置（每实例）
- [ ] 内存覆盖、窗口尺寸覆盖
- [ ] Mod 管理（列出 / 启用禁用 / 删除 / 检查更新）
- [ ] 存档浏览
- [ ] 该实例的专属设置页（三个子页：设置 / Mod / 存档）

### 下载
- [ ] 原版安装（含镜像回退）
- [ ] Forge / NeoForge / Fabric / Quilt / OptiFine / LiteLoader 查询与安装
- [ ] Modrinth Mod 搜索与安装
- [ ] 整合包导入（Modrinth / CurseForge / MultiMC / HMCL）
- [ ] 已安装标记

### 更多
- [ ] 整合包导出（名称 / 版本 / 是否打包文件 / 是否含存档）
- [ ] 崩溃日志分析入口
- [ ] 关于页

### 设置
- [ ] 全局最大内存
- [ ] 语言强制中文开关（`ChkForceChinese`）
- [ ] 辅助功能关闭开关（`ChkAccessibilityOff`）
- [ ] 游戏目录设置
- [ ] 离线玩家名
- [ ] 微软 Client ID
- [ ] 外置登录（服务器地址 / 密码 / 档案选择器 `ComboAuthlibProfile`）
- [ ] 已保存账户列表、切换、删除
- [ ] 主题切换（本次新增：浅色 / 深色）

### 对话框
- [ ] 崩溃窗口（`CrashDialog`，已实现模组归因，**只改外观不改逻辑**）
- [ ] 输入框对话框（`PromptDialog`，改名等用）

---

## 六、离屏渲染（验证 UI 的手段）

`tools\` 下已有渲染脚本，改完 UI 用它们出图比对：

```powershell
# 首页
powershell -NoProfile -ExecutionPolicy Bypass -File tools\render-page.ps1 -Page launch
# 指定导航 + 标签页
powershell -NoProfile -ExecutionPolicy Bypass -File tools\render-nav-tab.ps1 -Nav download -Tab loader
# 崩溃窗口
powershell -NoProfile -ExecutionPolicy Bypass -File tools\render-crash.ps1
# 任意页面
powershell -NoProfile -ExecutionPolicy Bypass -File tools\render-tab.ps1 -Name <PageName>
```

出图在 `_shots\*.png`（该目录被 git 忽略）。

**重要**：渲染脚本用 `Assembly.Load` 按字节加载程序集，**不要改回 `LoadFrom`** ——
在这个工作区 `LoadFrom` 会因 `0x80131515`（远程位置）拒绝加载。

**PowerShell 脚本必须是 UTF-8 带 BOM**，否则 PowerShell 5.1 按 GBK 读中文会解析失败。

渲染脚本通过反射构造窗口。如果重写 UI 时**改了控件的 `x:Name` 或构造函数签名**，
必须同步更新 `tools\render-*.ps1`，否则脚本会报 `TYPES_NOT_FOUND` / `CTOR_NOT_FOUND`。

---

## 七、建议的实施顺序

1. **先做样式层**：新建 `src\UI\Theme\Light.xaml` + `Dark.xaml`（`ResourceDictionary`），
   把按钮/输入框/复选框/下拉框/滚动条/卡片的样式写全。这一步做完，
   即使布局没改，界面也会立刻"像样"。
2. **自绘标题栏**：`WindowChrome` + 拖动 + 最小化/关闭。这一步最提"像 PCL2"。
3. **首页三栏布局**。
4. **下载页卡片网格**。
5. **更多页入口网格**。
6. **设置页二级导航**。
7. **主题切换**接进 `LauncherConfig`。
8. 每步之后出图 + 跑测试。

**不要一次性重写 `MainWindow.xaml`（10 万字符）**。它是最大的文件，
一次性替换风险极高且难以定位回归。按上面顺序**逐块替换**，
每块都能编译能出图。

---

## 八、完成标准

- [ ] 浅色主题为默认，深色可切换
- [ ] 自绘标题栏，可拖动、可最小化/关闭
- [ ] 首页三栏 + 版本卡片列表 + 大启动按钮
- [ ] 下载页卡片网格，已安装标记
- [ ] 更多页入口卡片网格
- [ ] 设置页二级导航
- [ ] 第五节清单逐条可用
- [ ] 9 个离线测试套件全绿（578 项）
- [ ] `_shots\` 下每个页面都有对比截图
- [ ] `README.md` / `README-EN.md` 更新 UI 截图与主题说明
- [ ] 提交并推送到 `https://github.com/PosterHu/lodestone`
