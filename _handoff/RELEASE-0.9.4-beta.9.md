# Lodestone 0.9.4-beta.9（测试版）

这一版给界面加上了一套**克制、可关闭的过渡动效**，并顺手修掉了接线时
发现的 3 个导航 bug（顶栏激活态从未显示、更多页入口卡片跳错子页、
「账号管理」落到日志页）。

---

## 一、界面动效

统一的 `Motion` 辅助类（`src/UI/Motion.vb`）只做两件事：**淡入**（透明度 0→1）
和**轻微位移滑入**（用渲染层 `TranslateTransform`，不触发布局、不改变控件尺寸）。
所有时长 140–180ms、`CubicEase EaseOut`，只在新元素**首次出现**时播放。

| 交互 | 动效 |
| --- | --- |
| 顶栏切换页面（启动/下载/更多/设置/版本设置） | 页面淡入 + 自下 10px 轻微滑入，180ms；重复点当前页不重播 |
| 下载页子标签（原版/模组/整合包） | 子面板淡入 + 8px 滑入，160ms |
| 模组列表 ↔ 模组详情 | 进详情：淡入 + 10px 滑入，180ms；返回列表：浏览网格淡入 + 8px，160ms；搜索重置回列表同样淡入 |
| 加载器版本抽屉（Forge/NeoForge/Fabric/Quilt/OptiFine/LiteLoader） | 展开：淡入 + 自上 6px 滑入，150ms；行尾的 `›` 箭头**旋转 90° 指向下方**，收起时转回 0° |
| Ctrl+K 命令面板 | 遮罩淡入 140ms，面板自上方 8px 淡入滑入 150ms |
| 运行日志抽屉 | 遮罩淡入 140ms，抽屉从右侧 28px 滑入 180ms |
| Toast 提示 | 淡入 + 自下 8px 滑入，160ms |
| 顶栏激活项 | 激活页的标签变为主题强调色，底部出现 2px 强调色下划线 |

所有动画元素在关闭/重置时都会清掉动画并回到静止态（透明度 1、位移 0），
不残留半透明或偏移。`Motion.Enabled = False` 时所有切换立即完成，没有延迟。

### 「界面动效」开关

- 设置 → 启动设置 → **外观 · 主题** 卡片里新增复选框「界面动效（淡入 / 滑入 / 箭头旋转）」，默认勾选。
- 取消勾选**立即生效**（并把正在播放的动画复位）；保存设置后写入 `config.json` 的 `animateUi` 键。
- 老配置文件没有该键时默认开启（与主题等默认值一致的处理方式）。
- `LauncherConfig.AnimateUi` 默认 `True`；`verify-config` 增加三条往返断言（默认开 / 关可读回 / 开可读回）。

### 顺带修掉的 3 个导航 bug（beta.8 及更早就有）

1. **顶栏激活态从未显示**：`HighlightRail` 给激活项设 `Tag="on"`，代码注释说样式会据此画
   青色下划线，但 `PclTopNavButton` 模板里**根本没有 `Tag="on"` 的触发器**——四个标签
   永远同一副灰色样子。已在 `Styles.xaml` 补上 `Tag=on` → 前景色/下划线用 `AccentBrush`。
   实机验证：切到「更多」后该按钮前景 `#FF17978F`、下划线背景 `#FF17978F`，未激活项下划线透明。
2. **更多页入口卡片跳错子页**：点「Mod 搜索」「整合包导入 / 导出」时只改了隐藏的
   `DownloadTabs.SelectedIndex`，可见的 `PanelDlVanilla/PanelDlMod/PanelDlPack` 并未切换——
   从启动页点「Mod 搜索」实际落在原版下载页。已改为调用 `ShowDownloadSection("mod"/"pack")`。
3. **「账号管理」落到日志页**：`ShowAccountPage` 只设隐藏的 `MoreTabs.SelectedItem`，
   可见的 `PanelTabLog / PanelTabAccount` 没切。已改为调用 `ShowMoreTab("account")`
   并同步 `SetTitlePage("更多")`。

---

## 二、验证

- 离线套件 **542 通过 / 0 失败**（8 个测试程序）。
- 新增 `tools/verify-animations.ps1`：**29 项通过**，覆盖：
  - 顶栏激活项强调色 + 下划线、未激活项无下划线；
  - 更多页入口卡片（模组 / 整合包）真正切到可见子面板；
  - 「账号管理」显示可见账户面板并高亮分段按钮；
  - 动效默认开；页面切换装上了动画并收敛到透明度 1、位移 0；
  - 加载器抽屉展开有滑入、`›` 旋转动画、收起后归零；抽屉二次点击收起；
  - 命令面板淡入并收敛、关闭立即隐藏；Toast 淡入并收敛；
  - 取消勾选「界面动效」后 `Motion.Enabled=False` 且页面切换瞬时完成，重新勾选恢复。
- `verify-config`：**新增 3 条** AnimateUi 往返断言，全部通过。
- 其余 UI 脚本回归：`verify-walkthrough`、`verify-prototype-parts`、`verify-mod-detail`、
  `verify-drawers`、`verify-loader-panel`、`verify-loader-clicks`、`verify-loader-row-click`、
  `verify-merged-download`、`verify-download-sections`、`verify-no-overlap`、`verify-theme`、
  `verify-offline-name`、`verify-launch-ui`、`verify-root-warning`、`verify-command-palette`、
  `verify-device-link`、`verify-download-page` 全部通过。

---

## 三、改了哪些文件

- `src/UI/Motion.vb`（新增）：`Motion.Enabled`、`AnimateIn(el, offsetX, offsetY, ms)`、`Reset(el)`。
- `src/UI/MainWindow.xaml.vb`：页面 / 子页 / 模组详情 / 加载器抽屉 / 遮罩 / 命令面板 /
  日志抽屉 / Toast 接入 `Motion`；加载器抽屉开合统一走 `ShowLoaderDrawer` / `HideLoaderDrawer`
  + `RotateLoaderChevron`；三个导航 bug 修复；`OnAnimateUiChanged` 开关处理；启动加载偏好。
- `src/UI/MainWindow.xaml`：设置页新增 `ChkAnimateUi` 复选框及提示；六个加载器箭头加名
  `TxtChevron<Loader>`。
- `src/UI/Theme/Styles.xaml`：`PclTopNavButton` 补 `Tag="on"` 触发器。
- `src/UI/LauncherConfig.vb`：新增 `AnimateUi`（默认 True），Load/Save 读写 `animateUi`。
- `src/UI/AssemblyInfo.vb`：版本号 `0.9.4-beta.9`。
- `Lodestone.Launcher.vbproj`：编译 `src/UI/Motion.vb`。
- `tools/verify-animations.ps1`（新增）、`tools/verify-config.ps1`（+3 条）。

## 四、未做 / 限制

- 动效只在「新元素首次出现」时播放，没有做退出动画（元素立即隐藏，避免等待造成卡顿感）。
- 没有做全局窗口/控件悬停缩放、列表项逐个错峰等更花哨的效果，保持克制。
- 模组详情仍无图标、Modrinth 正文、MC 百科跳转、另选保存目录（beta.7 起已注明）。
- 未替用户实际启动游戏或向真实实例安装模组。
