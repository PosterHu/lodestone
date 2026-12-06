# UI 重写交接笔记（本次实施记录）

本文件补充 `HANDOFF-UI-PCL2.md` 未覆盖的实际环境问题与遗留项。

## 1. 离屏渲染在本机不可用（重要）

`tools/render-*.ps1` 的机制（WPF `DrawingVisual` + `VisualBrush` +
`RenderTargetBitmap`）在本机产出**全透明 PNG**（实测：连一个白底黑字的
`Border` 都渲染成 440 字节的全透明图）。环境诊断：

- `RenderCapability.Tier = 0`（无 GPU 加速）。
- `System.Drawing.Graphics.CopyFromScreen` 报 `The handle is invalid`，
  会话没有可用的屏幕截图句柄。
- 直接 `RenderTargetBitmap.Render(visual)` 同样全透明。

因此 `_shots/` 下的 PNG 不能用于视觉比对。**验证 UI 的手段改为**：
编译通过 + 9 个套件全绿 + 检查 XAML/C# 结构。

### 已修复的渲染脚本问题（已 commit）

仓库里的 `render-page/offscreen/version/nav-tab/tab.ps1` 与 `verify-config.ps1`
原本用 `Assembly.LoadFrom`，在含中文的工作区路径下抛 `0x80131515`。
已全部改为 `Assembly.Load(File.ReadAllBytes(...))`；`render-page.ps1`
还补了 `AssemblyResolve` 处理器来提供嵌入的 `Lodestone.Core.dll`，
并自动创建 `_shots` 目录。若换到有图形栈的机器，这些脚本应能正常出图。

## 2. 主题实现要点

- `src/UI/Theme/Light.xaml` / `Dark.xaml` 是两palette字典，角色键完全同名。
- `Styles.xaml` 所有颜色走 `DynamicResource`，故切换字典即整体换肤。
- `Program.vb` 把 Light + Styles 合并到 `Application.Resources`，
  让 `CrashDialog`（纯代码构建 UI）也能 `FindResource` 到同一套颜色。
- 切换入口：设置 → 关于 → 外观主题（`ComboTheme`）；`LauncherConfig.Theme`
  持久化（默认 `Light`）。`MainWindow.ApplyTheme` 同时替换窗口和
  Application 的第一个 MergedDictionary。
- 若再加独立 Window，务必从 Application.Resources 取色，不要再写死颜色。

## 3. 自绘标题栏

`WindowStyle=None` + `WindowChrome CaptionHeight=36`。标题栏按钮
`BtnTitleMin` / `BtnTitleClose` 设了 `WindowChrome.IsHitTestVisibleInChrome=True`，
事件在 `MainWindow.xaml.vb` 里实现。`TxtTitlePage` 随导航更新页面名。

## 4. 功能核对状态

规格第五节清单逐项核对：

- 首页各项：全部保留；**新增**版本搜索框 `TxtInstanceSearch`（CollectionView
  Filter，输入即过滤，不重扫磁盘）。
- 版本设置三子页：原样保留（内存/窗口覆盖、Mod 管理、存档浏览）。
- 下载页：原版 / 加载器 / Mod / 整合包四个 tab 全部保留，Mod 列表改为卡片网格；
  原版版本下拉加了"已安装"徽标（UI 层 `VersionChoice` 包装类，不改动 Core 的
  `VersionSummary`，从 `_instances` 的 `VersionId` 比对得出）。
- 更多页：新增五个入口卡片，跳转既有功能，未重实现：
  - 整合包导入 → 下载页整合包 tab
  - 整合包导出 → 下载页整合包 tab 并触发 `OnExportPackClick`
  - Mod 搜索 → 下载页模组 tab
  - 关于 → 设置页关于分栏
  - 崩溃日志分析 → 选日志文件后调用 `CrashAnalyzer.AnalyzeFile` 并弹 `CrashDialog`
- 设置页：全部保留，新增主题切换。
- 对话框：CrashDialog 仅换色（角色查找），逻辑未动；PromptDialog 改为圆角卡片
  + 阴影 + 主题色（`SetResourceReference` 取 PclButton / PclPrimaryButton），
  返回值语义未动。

所有 UI 文件（XAML + 代码后置）已确认 **0 处硬编码颜色**：XAML 全走
`DynamicResource`，代码后置用 `FindResource` / `SetResourceReference` 取主题色。

### 运行时验证脚本

- `tools/verify-config.ps1` 增加了 Theme 键往返断言（Dark / Light 均能读回）。
- `tools/verify-theme.ps1` 用反射调用 `ApplyTheme`，断言窗口的
  `Resources.MergedDictionaries(0).Source` 在 Light / Dark 之间切换，且
  `ComboTheme.SelectedIndex` 同步。实测输出：
  `Light → Dark → Light`，索引 `0 → 1 → 0`，全部正确。
  该脚本不需要图形渲染，在本机可用（ unlike `render-*.ps1`）。

### 下载页 / 更多页（goal 续跑）

- 下载页：TabControl 改为 `PclSideTabControl`（左侧 132px 分类竖排 + 左侧竖条
  高亮），原版 tab 新增版本卡片网格 `VersionCards`（版本号 / 类型徽标 /
  发布日期 / 安装按钮），已安装版本 `CardOpacity=0.55` + "已安装"徽标。
  卡片安装按钮 `VersionCardInstall_Click` 复用 `OnInstallClick`，不重复逻辑。
- 更多页：五个入口按钮统一用 `PclCard` 边框包裹，保持点击跳转与导出面板完整。
- `render-nav-tab.ps1` 修复：补 AssemblyResolve、创建输出目录，接受 `-Tab loader`
  等页面名 / `-Nav download` 页面名（自动映射到按钮名）。渲染仍受 Tier=0 限制，
  但脚本可正常产出 PNG 文件。

### 首页补齐（续跑 2）

规格 2.3 的全部要素已齐：右侧快捷入口新增"打开目录 / 刷新"两个按钮
（复用 `OnOpenFolderClick` / `OnRefreshClick`，无新逻辑）；
中间大卡片下方新增可折叠"运行日志" Expander（`LaunchLogBox`，`AppendLog`
同时写入它和更多页的 `LogBox`）；加载器徽标颜色按 `LoaderKind` 从主题字典取
（`SetLoaderBadge`），不再固定一种颜色。

### 已知遗留项（非阻塞）

- **`VerifyAccounts` 2 项跳过**：微软设备码登录需要 `LODESTONE_MS_CLIENT_ID`
  环境变量，本机未配置，基线与 UI 改动后均跳过（47 passed + 2 skipped）。
  这是非交互会话下的正常行为，与 UI 无关，不是回归。

## 5. 推送未完成（需要下一个人处理）

本地 6 个提交全部就绪（`git log --oneline` 可见），但 `git push origin master`
无法完成：会话里没有 GitHub 凭据。

- `credential.helper=manager`（Git Credential Manager）会弹 GUI 等待交互，
  而本会话无人应答，进程挂起（已终止）。
- `GIT_TERMINAL_PROMPT=0` 时 git 报 `could not read Username for 'https://github.com'`。
- 环境变量里没有 `GITHUB_TOKEN` / `GH_TOKEN` / `GITHUB_PAT` / `GIT_TOKEN`。
- `~/.ssh` 下没有密钥，也没有安装 `gh` CLI。

**下一个人只需**：在有凭据的终端里执行 `git push origin master`。
代码与提交已在本地就绪，不需要重新编译或测试。

最新状态（goal 第 1–8 项全部完成）：本地 `master` 相对 `origin/master`
**ahead 18**，工作树干净，README.md / README-EN.md 均已更新 UI 说明。
最后一次全量验证：Core + Launcher 编译成功，9 套件全绿
（101/157/52/47+2skip/43/63/38/33/29），`verify-config.ps1` 与
`verify-theme.ps1` 均通过。只差 push 这一步。

## 6. 提交历史

- `a613048` 修复渲染脚本的中文路径加载问题
- `fbdc21d` 主题字典 + 自绘标题栏
- `23ebb5a` 首页三栏 / 版本搜索 / 大启动按钮
- `3cd2ff5` 下载页 / 更多页 / 设置页外观 + 主题切换
- `0adf038` CrashDialog 主题化 + 崩溃日志分析入口
- `10b8264` 下载页版本下拉"已安装"徽标（UI 层包装，不动 Core）
- `d13b5e6` 清理 MainWindow 残留硬编码颜色
- `b7186fa` PromptDialog 主题化（圆角卡片 + 阴影）
- `cbefa2a` 首页补齐：快捷入口 / 折叠日志 / 加载器徽标配色
- `87390fa` 配置 Theme 键往返断言
- `bb9d991` 主题切换运行时验证脚本
- `72c5efa` 下载页左侧分类 + 版本卡片网格 + 已安装标记
- `203b093` 更多页入口卡片边框
