# Lodestone 0.9.4-beta.5（测试版）

**加载器安装真的能用了** —— 之前从界面装 Forge / NeoForge / Fabric 会卡在 72% 然后无声失败。
另外下载改成了最多 8 路并发。

---

## beta.4 → beta.5 修了什么

### 1. 加载器安装找得到 Java 了（关键修复）

在「下载 → 原版」选一个版本、选一个加载器、点「开始下载」后：

- 原版装完（进度到 72%）
- **加载器那一步直接失败，界面却没有任何提示**，状态停在「正在安装原版…」

根因是 `LoaderInstaller` 在界面里被创建时没有收到注册过运行时的 `JavaSelector`，
`SelectRuntime()` 永远返回 Nothing，于是「选择 Java 运行环境」这一步就失败了。
测试代码是显式传了 selector 的，所以单元测试一直过，从界面走就挂。

现在没传 selector 时会自动用启动路径同一套 `JavaLocator.Discover` 补齐。
另外 `JavaLocator` 也能看到 exe 旁边的 `runtime/`（便携布局）。

**实测通过**：26.4.1 + NeoForge 26.4.1.0-beta 一次装完，产出
`versions\neoforge-26.4.1.0-beta\` 和 `libraries\net\neoforged\*`。

### 2. 安装状态不再停在「正在安装…」

安装成功/失败后，行内状态文字都会更新为最终结果（之前成功后还一直显示「正在安装原版…」，
看起来像卡住了）。

### 3. 下载真正的 8 路并发

- `.NET Framework` 默认每个主机只有 **2 个连接**（`ServicePointManager.DefaultConnectionLimit`），
  所以虽然有 8 个 worker，实际只跑了 2 路。现在设成 8。
- `Download()` 也加了信号量，直接并发调用同样不超过 8
- `MaxConcurrency` 限制在 1–8，设成 64 也会被压回 8
- 实测：8 个文件 / 32 个文件批量，峰值并发都达到 8，且从不超过 8

### 4. 加载器选择并入原版下载页（上轮一起来的）

选一个 Minecraft 版本后，下方直接列出六个加载器（Forge / NeoForge / Fabric / Quilt /
OptiFine / LiteLoader），点一行可展开选择版本，底部「开始下载」一次装完原版 + 加载器。

### 5. 文字重叠修复

首页两行快捷入口、设置页标签、下载页底部一句话……之前多处文字压在一起，已修。

---

## 验证

- Core + Launcher 编译 0 错误
- **离线测试套件 542 项全过**（新增 7 条并发断言）
- 实机验证：NeoForge 安装完整成功（643 MB / 5515 文件）
- 实机验证：并发峰值 8（本地 HTTP 服务器测）

---

## 已知问题

1. **微软正版登录需要你自己的 Azure 应用 ID**。
2. **整合包只测过 Modrinth 格式**。CurseForge 需要 API Key。
3. **崩溃归因是启发式的**，不保证百分之百准确。
4. **联机功能没有**，也不打算做。
5. 模组页在选中原版实例时会提示先装加载器；选带加载器的实例才有列表。

---

## 下载哪个

**`Lodestone.exe`** —— 单文件，双击即用。

需要 **.NET Framework 4.8**（Windows 10 1803 及以上自带）。

---

**测试版，用之前建议备份存档。**
