# 第三轮实施记录（TASK-3）

六项反馈全部完成。本文件记录**根因**与**验证方式**，便于下一个接手的人。

## 1. 加载器联动面板

`src/UI/MainWindow.xaml` 的「加载器」页改成 PCL2 结构：

- 顶部：Minecraft 版本输入行（`TxtLoaderMc`）
- 中部：六个加载器行（`BtnLoaderRowForge` … `BtnLoaderRowLiteLoader`），
  整行是 `Button`（`PclLoaderRow` 样式，`HorizontalContentAlignment=Stretch`），
  点整行有反应
- 每行中间的状态文字（`TxtLoaderStateForge` …）实时变化：
  `可以添加` / `获取中……` / 具体版本号 / `没有可用版本` / `查询失败`
- 点击行 → 查询该加载器在当前 MC 版本下的可用构建 → 展开 `PanelLoaderBuilds`
  版本选择器 → 「使用此版本」后行内显示版本号
- 底部居中「开始下载」（`BtnLoaderInstall`），安装时若原版尚未安装会先自动装原版
- 保留旧的隐藏控件 `LoaderKindCombo` / `BtnLoaderQuery`，避免破坏既有绑定

### 一个真实缺陷（本轮抓出来的）

初版用 `_loaderQuerying` 布尔量做全局互斥：一行在查询时，其余五行全部点不动；
若那个请求永不返回，整个面板会永久失效。改成 `_loaderQueryToken` 计数器：
每次点击自增，回调里 token 不匹配就丢弃结果。既允许切换行，也避免旧回复覆盖新面板。

`tools/verify-loader-clicks.ps1` 会真的 `RaiseEvent(ClickEvent)` 并断言状态变成
`获取中……`——只检查"控件存在"是上一轮漏掉点击 bug 的原因。

## 2. 下载页抽屉点不动

根因：自制的 `PclDrawer` 模板替换了 `Expander` 的整个 `ControlTemplate`，
而 **`Expander` 本身不处理点击**——它的默认模板里有一个 `ToggleButton` 负责翻转
`IsExpanded`。模板重建时漏掉它，于是抽屉"看着对、点不动"。

修法：窗口在 `Expander` 上挂 `PreviewMouseLeftButtonUp`，只响应标题区
（`IsDrawerHeaderPoint`，y ∈ [0, 40]），避免点内容时误折叠；箭头用
`DoubleAnimation` + `CubicEase` 做 180° 翻转动画。

## 3. 账户页改离线名

- `更多 → 账户` 新增 `TxtOfflineName` + `BtnSaveOfflineName` + `TxtOfflineUuid` + `TxtOfflineHint`
- 与「设置 → 目录与身份」的 `playerName` 共用同一个配置键，改一处两处同步
- UUID 由名字确定性生成（vanilla 的 OfflinePlayer 方案），改名后 UUID 变，
  界面显示新旧 UUID 并提示 `saves/` 下按 UUID 存的旧存档不会被自动认领
- 校验：3–16 字符、仅 ASCII 字母数字下划线，非法输入给中文原因

> 注意：`AscW` 在 `MyType=Empty` 下不可用，这里用 `Convert.ToInt32(ch)`。

## 4. 正版登录浏览器跳转

- `MicrosoftAuth.DeviceCodePrompt` 新增 `VerificationUriComplete`，
  `BrowserLink()` 优先用它；没有则给 `verification_uri` 追加 `?otc=<code>`
  （已有 query 时用 `&`）
- `Process.Start` 显式设 `UseShellExecute = True`
- 面板：地址框改为星号宽度（长 URL 不被截断）+ 「复制地址」按钮，
  浏览器打不开时用户仍能手动复制完整链接

## 5. 结束游戏仅在运行时显示

`BtnStop` 包进 `PanelRunning`，默认 `Visibility=Collapsed`；
`ShowRunningPanel(True/False)` 在启动成功 / 游戏退出时切换，
同时用 `DispatcherTimer` 在 `TxtRunTime` 显示 `已运行 mm:ss`。
所在行是 `Auto` 高度，收起后空间自然回收，不会留空档。

## 6. 自动下载 Java 移入设置 + 可操作的目录错误

- 首页移除 `ChkAutoJava`；设置页「启动设置」新增 `ChkAutoJavaSetting`，
  默认勾选；`LauncherConfig.AutoDownloadJava` 默认 `True`，
  配置键 `autoDownloadJava`
- 启动路径改为读 `_config.AutoDownloadJava`（不再读控件）
- 目录错误信息重写：`DescribeUnwritableRoot` 给出原因 + 路径 + 下一步 +
  推荐目录（`SuggestedGameRoot`，默认 `D:\Minecraft`，刻意避开 AppData）
- 设置页在目录框正下方标红（`PanelRootWarning`），并给
  「用推荐目录」「打开父目录」两个快捷按钮

## 顺手清理

`MainWindow.xaml` 里还残留 39 处旧深色主题的硬编码颜色（`FlatButton` /
`DarkCombo` / 隐式 `TabItem` 等已无人使用的定义）。已全部删除，
控件统一走 `src/UI/Theme/*.xaml` 的 `DynamicResource`。现在该文件中
**没有任何十六进制颜色字面量**。

## 验证手段

七个 `tools/verify-*.ps1`，都用 `Assembly.Load` 按字节加载 exe/core，
反射构造窗口后断言控件与行为：

| 脚本 | 覆盖 |
|---|---|
| `verify-drawers.ps1` | 标题区判定边界、四抽屉开合、最新版按钮可点 |
| `verify-loader-panel.ps1` | 六行存在且可点、四种状态文案、选择器、主按钮 |
| `verify-loader-clicks.ps1` | 真的 RaiseEvent(Click)，断言六行各自进入「获取中……」 |
| `verify-device-link.ps1` | `?otc=` 五种情况 |
| `verify-offline-name.ps1` | 控件、9 条命名规则、UUID 确定性、设置页同步 |
| `verify-launch-ui.ps1` | 结束游戏显隐、Java 开关默认开、旧控件已移除、设备码面板 |
| `verify-root-warning.ps1` | 设置页标红、消息含路径/设置/建议/原因 |

离线套件 9 个全绿：101 / 157 / 52 / 47+2skip / 43 / 63 / 38 / 33 / 29。

## 未做（明确记录）

- **加载器多选**：功能层 `LoaderInstaller.Install` 一次只接受一个 `LoaderBuild`，
  叠加（如 Forge + OptiFine）没有实现路径。做成单选并在界面说明，未假装支持。
- **抽屉内搜索框**：每个抽屉用独立 `ScrollViewer`（最大 240px）解决长列表，
  未加抽屉内搜索。若实测觉得预览版 400+ 条难找，可在抽屉头加过滤框，
  改动仅限 `CardsPreview` 等 `ItemsControl` 外层，不影响逻辑。
