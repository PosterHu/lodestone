# Lodestone 0.9.4-beta.7（测试版）

这一版根据 beta.6 录屏反馈，重做了 **模组详情页**：改成 PCL2 那样的整页
版本列表，修掉了字体发虚、分组错误、版本选中后无法安装、返回列表后状态
残留等一串问题。

---

## 这版改了什么

### 1. 模组详情页整页化（对标 PCL2）

- 点模组卡片后，**搜索框和搜索计数让位**，详情页占满内容区；左上「← 返回列表」
  回到搜索列表并恢复搜索框和计数。
- 顶部卡片：返回按钮 + **18px 加粗标题** + 作者/下载量；下面是简介和
  前往 Modrinth / 复制名称两个按钮。
- 新增 **版本系列筛选条**（全部 / 26.4 / 26.3 / 26.2 / 26.1 / 1.21 … / 快照版）。
  先前实现没有筛选条，版本一多只能从 26.4.1 开始一路往下翻。
  系列超过 10 个时只显示最新 10 个 + 快照版 + 被选中的系列，其余收在
  「更多…」里，避免 800×500 窗口把版本列表挤出屏幕。
- 版本分组标题 **14px 加粗** + 展开/收起箭头（先前是 13px 普通字重、没有箭头）；
  首次打开自动展开最新一组，**用户手动收起后不会被重绘强行展开**。
- 版本卡片改为 PCL2 式双行：`[26.4.1] Fabric API 0.170.1+26.4.1` 加粗为主行，
  副行是 `fabric-api-….jar · 下载 1.1M · 更新于 2026-12-22`；左侧有 release/beta
  类型徽标。**选中的版本卡片有强调色背景和边框**（先前没有任何选中反馈）。
- 底部固定安装条：显示当前目标实例（如 `26.3 / Fabric`）和选中版本，
  带主色「安装到实例」按钮。先前安装按钮藏在被隐藏的列表里，详情页
  **根本点不到安装**；现已补齐。
- 小窗口（高度 < 600px，默认 800×500 就是）会收起简介、收紧卡片间距，
  给版本列表留出空间；拉高窗口后简介恢复。
- 全局开启 `TextOptions.TextFormattingMode="Display"` 和 ClearType，
  改善 WPF 默认理想排版在小字号下笔画发虚的问题。

### 2. 逻辑修复

- **版本数量 / 分组**：Fabric API 的 1255 个版本按「最新正式版标签」分组，
  原先把 26.4-snapshot-8、18w50a、26.4.1-rc-1 这类快照单独分组，得到 377 组；
  现在正式版各自成组、快照统一归入「快照版」，共 50 组，顶部状态能如实
  显示「共 1255 个版本，50 个 Minecraft 版本分组」。计数仍是每个版本只出现
  一次（不重复计入所有兼容版本）。
- **返回列表后状态残留**：先前返回列表后，顶部仍写着「已选择 0.170.0+26.3，
  点安装」，右侧版本框仍显示选中值，再点另一张模组卡片会带着旧选中版本；
  现在返回会清空选中版本、详情 slug 和分组状态，恢复列表计数文案。
- **正在读取永不消失**：先前版本请求成功后面板底部状态仍显示「正在读取版本列表…」，
  现在加载完成即改为「共 N 个版本…点选一个版本后安装」。
- **网络失败误报「没有版本」**：新增 `ModrinthClient.TryGetVersions`，网络失败 /
  非 200 / 响应无效返回 `Nothing`，页面显示「版本列表加载失败」并出现「重试加载」
  按钮；只有 API 明确返回空数组才显示「还没有发布版本」。
- **按用户点选的版本安装**：先前没有选中版本会回退到最新兼容版本；现在
  必须先点选版本，装的就是该版本。
- **安装前兼容性校验**：选中的版本不支持目标实例的 MC 版本 / 加载器时，
  在状态行说明「已选版本 X 不支持 26.3 / Fabric」并拒绝开始安装；
  原版实例仍禁用按钮并提示先装加载器。
- **安装进度在详情底部显示**：解析、下载进度、成功 / 失败结果都写到详情页
  底部状态行，不再只写到已隐藏的搜索区。
- **复制名称 / 前往 Modrinth 失效**：改为通过详情 slug 找当前模组，不依赖
  已被清空的列表选中项。
- **ComboBox 显示类型名**：`PclComboBox` 模板的 ContentPresenter 没有绑定
  `ItemTemplateSelector`，导致有 `DisplayMemberPath` 时仍显示
  `Lodestone.Mods.ModVersion`；补上绑定。同时把列表右侧这个已不可达的旧版本
  下拉框和安装按钮隐藏（整页详情已接管选版本 / 安装），原位给提示文字。
- **切换主题后详情文字不变色**：运行时生成的筛选条、分组标题、版本卡片
  原先用 `FindResource` 一次性取色，切到暗色主题后仍是浅色主题的深色字；
  现改用 `SetResourceReference` 动态跟随主题。

---

## 改了哪些文件

- `src/UI/MainWindow.xaml`：详情页四行布局（头卡 / 筛选条 / 版本滚动区 /
  底部安装条）、`ModSearchHeader`、`TxtModDetailStatus`、`BtnModDetailRetry`、
  全局 Display/ClearType 文本选项、隐藏旧版本下拉框和安装按钮。
- `src/UI/MainWindow.xaml.vb`：整页详情的加载 / 重试 / 分组 / 筛选 / 卡片 /
  选中 / 安装校验 / 返回清理逻辑；`ApplyDetailDynamicResources` 让运行时文本
  跟随主题；小窗口紧凑模式。
- `src/Mods/ModrinthClient.vb`：新增 `TryGetVersions`，`GetVersions` 行为不变。
- `src/UI/Theme/Styles.xaml`：`PclComboBox` 模板补 `ItemTemplateSelector` 绑定。
- `src/UI/AssemblyInfo.vb`：版本号 `0.9.4-beta.7`。
- `tools/verify-mod-detail.ps1`：新增的 UI 验证脚本（见下）。

---

## 验证

- 离线套件 **542 项全部通过**（8 个可执行测试程序）。
- `verify-mod-detail.ps1`：**26 项通过**，覆盖筛选条、分组折叠保持、选中高亮、
  兼容性校验（合成 Fabric 26.3 实例 + 兼容 / 不兼容版本）、未选版本拒绝安装、
  不兼容版本拒绝安装、原版实例禁用、返回列表后状态清理、`TryGetVersions`
  真 API（fabric-api → 1255 条；不存在的项目 → 空 / Nothing），以及版本请求失败时
  显示「版本列表加载失败」与「重试加载」按钮、不会误报「没有可列出的版本」。
- 原有 UI 验证脚本回归：`verify-drawers`、`verify-loader-panel`、
  `verify-loader-clicks`、`verify-loader-row-click`、`verify-merged-download`、
  `verify-download-sections`、`verify-download-page`、`verify-no-overlap`、
  `verify-theme`、`verify-offline-name`、`verify-launch-ui`、`verify-root-warning`、
  `verify-command-palette`、`verify-device-link`、`verify-config` 全部通过。
  （`verify-prototype-parts.ps1` 的 `signal repaints per state` 在 beta.6
  基线同样失败，与本次改动无关。）
- 实机运行 `bin\Release\Lodestone.exe` 于默认 800×500 窗口点击验证：
  Fabric API 详情 → 26.3 筛选 → 选中 0.170.0+26.3（高亮 + 底部「已选版本…」）
  → 返回列表恢复搜索区 → 点 Sodium 进入新详情（无旧选中状态）。
  Sodium 详情实测 308 个版本、27 个分组；Fabric API 1255 个版本、50 个分组。

## 未做 / 限制

- 详情页暂未显示模组图标、页面正文（Modrinth body）、MC 百科跳转；
  这些是 PCL2 有而本版仍缺的展示项。
- 安装只针对当前选中实例，不能像 PCL2 那样另选保存目录。
- 安装的真实下载落盘没有在这次验证里做一条端到端测试（不替用户改
  真实实例的 mods）；路径与兼容性校验、安装参数传递已在代码和 UI 层验证。
- 旧的列表右侧版本下拉框 / 安装按钮已隐藏，但保留为兼容宿主；README 中
  若提及应从详情页操作，未改 README。
