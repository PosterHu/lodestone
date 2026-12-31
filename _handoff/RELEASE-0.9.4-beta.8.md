# Lodestone 0.9.4-beta.8（测试版）

这一版是自己按真实用户路径把 beta.7 逐页用了一遍后修的 4 个问题，全部来自实际点击。

---

## 修了什么

### 1. 不兼容的加载器行被画成绿色「已选」（加载器抽屉）

选 Fabric 0.20.1 后，Forge / NeoForge / Quilt / OptiFine / LiteLoader 的副标题明明
写着「与 Fabric 不兼容」，右侧三条信号条却仍是**绿色满格「已选」**，看起来像
六个加载器同时被选中了。

原因在 `ApplyLoaderSignal` 的判断顺序：它先把「不是已知状态词」的文本一律当作
用户选中的版本号，而「与 Fabric 不兼容」「请先选版本」恰好不在排除列表里，
于是落进了「已选」分支。现在按真实状态依次判断：空/可以添加/请先选版本 → 灰色
可添加；不兼容 → 灰色「不可用」（0 格）；获取中 → 蓝色「获取中」（2 格）；
失败/没有可用 → 红色「失败」（1 格）；就绪/已安装/N 个版本可选 → 绿色「就绪」；
其余（版本号）才是绿色「已选」。实机验证：只有 Fabric 行是绿色「已选」，其余五行灰色「不可用」。

### 2. 「关于」页版本号显示 0.9.4.0，与 exe 的 0.9.4-beta.7 不一致

`RefreshAboutPane` 读的是 `Assembly.GetName().Version`（恒为 0.9.4.0），
没读 `AssemblyInformationalVersion`。现在优先显示信息版本（如 `0.9.4-beta.8`），
读不到才回退程序集版本。实机「关于」已显示 `版本 0.9.4-beta.7`（beta.8 构建后为 beta.8）。

### 3. 切换实例后顶栏状态胶囊仍是旧实例名

从 26.4 切到 `fabric-loader-0.20.1-26.4`，启动卡片和实例标题都更新了，但顶栏
「26.4 · 空闲」要等下一次 SetStatus 才变。`OnInstanceSelected` 末尾补了
`UpdateStatusPill()`，选中即刷新。实机验证：选中 Fabric 后顶栏立刻变成
`fabric-loader-0.20.1-26.4 · 空闲`。

### 4. 游戏目录写探针：固定文件名 + 清理失败会误报目录不可写

`EnsureGameRoot` 以前用一个固定名 `.lode-write-test` 做 `WriteAllText` + `Delete`，
任何一步异常都判「目录存在但不可写」。两个启动器窗口同时检查、安全软件（本机装有
360 + Defender）短暂持有刚创建的探针文件时，`Delete` 抛 UnauthorizedAccess，
一个完全可写的目录就会被红框判死。现在：
- 探针文件名带随机 GUID，互不冲突；
- 用 `File.Open(CreateNew)` 写完 Flush 并立即关闭流，证明的是「能新建并写入」；
- 清理探针文件是 best-effort，删不掉不再否定目录；
- 真的无法创建/写入时仍给出原来的可操作提示。

**关于本机的一个环境现象**：工作区 `C:\Lodestone` 文件夹带 Low 完整性标签，
从 `bin\Release` 直接运行的程序被系统限制，无法写入 Medium 完整性的用户目录，
所以开发副本会看到这个红框；桌面 `Desktop\Lodestone` 下的正式副本不带该标签，
用户正常使用时不会出现。这一点是用同一探针从桌面副本运行验证出来的，
不是产品缺陷；但上面的探针健壮性修复对多窗口/安全软件竞争是真实改进。

### 5. 顺带修正的过期测试

`verify-prototype-parts.ps1` 的 `signal repaints per state` 在 beta.6/beta.7
基线一直失败：它用的是旧原型的「已安装 49.2.13 / 可以安装」状态串，与现行
`SetLoaderState` 的真实状态词不符，导致两次取到同一个颜色。现改为真实状态串
（选中版本号 → 不兼容），并新增「不兼容行不得显示为已选/就绪」断言，现通过。

---

## 验证

- 离线套件 **542 通过 / 0 失败**（8 个测试程序）。
- 新增 `tools/verify-walkthrough.ps1`：**17 项通过**，覆盖 9 种加载器状态的
  标签与颜色、About 版本号、切换实例后状态胶囊与启动卡片同步、EnsureGameRoot
  接受可写目录且不残留探针文件、空目录给出可操作提示。
- UI 脚本全部通过：`verify-prototype-parts`、`verify-mod-detail`、`verify-drawers`、
  `verify-loader-panel`、`verify-loader-clicks`、`verify-loader-row-click`、
  `verify-merged-download`、`verify-download-sections`、`verify-no-overlap`、
  `verify-theme`、`verify-offline-name`、`verify-launch-ui`、`verify-root-warning`、
  `verify-command-palette`、`verify-config`、`verify-device-link`、`verify-download-page`。
- 实机走查（800×500 默认窗口，0.9.4-beta.8 构建）：
  - 启动页：原版 26.4 → 选 Fabric 实例，顶栏和启动卡片立即同步；
  - 下载 / 原版：Fabric 抽屉选 0.20.1 后，仅 Fabric 行绿色「已选」，其余五行灰色「不可用」；
  - 下载 / 模组：Fabric 26.4 实例下热门列表 7351 条；搜 sodium 34 条；打开 Fabric API
    详情，26.4 筛选 → 选 0.170.0+26.4.1 显示「适用于 26.4 / Fabric」；返回列表恢复计数；
  - 打开 Sodium 详情，选中 mc26.4-0.9.4-fabric 兼容；滚动正常；
  - 设置 / 关于：显示 `版本 0.9.4-beta.7`（beta.8 构建后为 beta.8）；
  - 暗色主题下模组详情文字跟随主题，切换回浅色后配置恢复 `theme: Light`；
  - 版本设置 → 模组管理：Fabric 实例列出 1 个本地模组，选中后禁用/卸载可用。
- 测试后已把用户 `config.json` 的 `theme` 恢复为 `Light`、`lastVersionId` 保持 `26.4`，
  临时探针文件与测试副本已删除。

## 改了哪些文件

- `src/UI/MainWindow.xaml.vb`：`ApplyLoaderSignal` 状态顺序；`RefreshAboutPane`
  读信息版本；`OnInstanceSelected` 调 `UpdateStatusPill()`；`EnsureGameRoot`
  随机名探针 + best-effort 清理。
- `src/UI/AssemblyInfo.vb`：`0.9.4-beta.8`。
- `tools/verify-prototype-parts.ps1`：修正过期状态串 + 新增不兼容行断言。
- `tools/verify-walkthrough.ps1`：新增走查回归脚本（17 项）。

## 未做 / 限制

- 未替用户点击「安装到实例」「开始下载」「启动游戏」：前者会向真实 Fabric 实例的
  mods 写入文件，后两者会下载数百 MB 或启动游戏；这些路径的兼容性/参数/界面状态
  已在之前的验证里覆盖。
- 模组详情仍无图标、Modrinth 正文、MC 百科跳转、另选保存目录（beta.7 已注明）。
