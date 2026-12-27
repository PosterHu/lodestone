# Lodestone 0.9.4-beta.6（测试版）

这一版把下载页的加载器版本列表改成了 **行内抽屉**，选中 Minecraft 版本后
**六个加载器并行自动获取**，模组卡片点开后有 **PCL2 式的详情抽屉**；
另外修掉 4 个界面 bug 和 3 个外置登录 bug。

---

## 这版改了什么

### 1. 加载器：选中 MC 版本后，六个加载器全部自动获取

以前点「下载 → 原版」里某个版本后，六个加载器行只会显示「可以添加」，
要逐个点开才会查询版本。PCL2 的做法是**选定版本就立刻把每个加载器的版本列表取回来**。

现在选中 MC 版本后并行发起六个查询，各行分别更新为
「N 个版本可选」/「没有可用版本」/「查询失败」，互不阻塞：

- 实测 Minecraft 26.3：Forge **24**、NeoForge **115**、Fabric **255**、
  Quilt **313**、OptiFine **9**、LiteLoader 无可用版本（该项目已停更）。
- 查询仍然有 45 秒看门狗；但现在会清楚区分「超时」和「确实没有版本」，
  不会再像以前那样把超时误报成「没有可用版本」。

### 2. 加载器版本列表改为行内抽屉

点某一行加载器，版本列表就在**该行正下方**展开（不再使用页面底部那个共用面板）；
再点一次收起。每个版本是一行可点的按钮，首项「最新版」高亮。
点中某个版本后抽屉收起、行内显示选中版本、底部「当前选择：Minecraft X + 加载器 Y」。

选中一个加载器后，其余五行显示「与 X 不兼容」（本启动器一个实例只能装一个加载器），
点其它行仍可展开并改选。同时补上了 **OptiFine / LiteLoader 的查询与安装接线**：
以前这两行点开后永远是空的，`GetLoaderBuilds` 和 `Install` 都没有它们的分支，
现在走的是已有的 `OptiFineInstaller` / `LiteLoaderInstaller`。

### 3. 模组详情抽屉（仿 PCL2）

点击模组卡片不再只是右边一个下拉框，而是打开详情面板：

- 标题、作者、下载量、简介，按钮「前往 Modrinth」「复制名称」
- 全部版本**按 Minecraft 版本分组**（最新正式版在前，如 26.4.1 / 26.4 / 26.3 …），
  点组展开，点版本行选中
- 左上「← 返回列表」回到卡片列表；重新搜索也会回到列表

### 4. 设置保存失败不再谎报成功

`LauncherConfig.Save()` 以前吞噬所有异常并返回 void，设置页无条件显示
「设置已保存」。现在 `Save()` 返回成功与否和原因：
失败时红色提示「设置保存失败：<原因>」并写进日志。

### 5. 安装日志现在能在「更多 → 日志」看到

`AppendDownloadLog` 只写进了一个零尺寸的隐藏控件 `DownloadLog`，
可见的日志页一直是空的。现在会同时写进可见日志、启动页日志与日志抽屉。

### 6. 离线玩家名的校验提示现在会显示

`TxtOfflineHint` 在 XAML 里默认 `Collapsed`，而 `SetOfflineHint` 从不把它设为可见，
所以「名字不能为空」「至少 3 个字符」等提示以及改名后的 UUID 说明**一直不可见**。
现在会正常显示。

### 7. 外置登录

- 面板原本只有「服务器地址」和「密码」两个框，账号实际读的是设置页的离线玩家名。
  现在面板上有独立的 **「账号（邮箱）」** 输入框，不再借用离线名。
- **密码可以保存在本地**（新增「记住密码」复选框，默认勾选），
  和令牌一起存在 DPAPI 加密的 `accounts.dat` 里；下次选中该账户会回填。
- **修了外置登录进游戏不生效的主因**：`_authlibServer` 只在登录时赋值，
  重启启动器后从账户列表恢复会话时没有恢复它，于是启动时不会注入
  `-javaagent:...authlib-injector.jar=<server>`，游戏就用不上皮肤站。
  现在恢复已保存账户和切换账户时都会恢复服务器地址。
- **令牌文件现在可用了**：按钮从「拖入令牌文件…」（只弹一句提示）改为
  「选择令牌文件…」，真正的打开文件对话框；拖放仍然保留，两者共用同一段导入逻辑。
- 退出登录时清掉 `_authlibServer` / `_authlibClientToken`，
  避免退出后下一次离线启动仍指向旧皮肤站。

### 8. Fabric 版本列表的获取顺序与超时语义

- 实测：`meta.fabricmc.net` 本次 **110 秒**才返回，而 BMCLAPI 的 fabric-meta
  镜像 **1.3 秒**；原来的顺序把官方源放前面，`HttpText` 每个源要试 3 次，
  页面 45 秒看门狗一到就取消并显示「没有可用版本」。现在 **镜像在前、官方兜底**，
  Fabric 查询从 272 秒降到 **0.8 秒**。
- `HttpText.TryGet` 在取消时不再把空字符串当「没有数据」，而是抛出
  `OperationCanceledException`，调用方才能显示「查询超时」。
- 每加载器的看门狗从 45 秒放宽到 120 秒。

---

## 测试

- 离线套件 **542 项**全部通过（SmokeTest / VerifyExtra / VerifyLaunch / VerifyAccounts /
  VerifyExport / VerifyOptions / VerifyAuthlib / VerifyAttribution）。
- UI 反射验证脚本：`verify-loader-panel`、`verify-loader-clicks`、`verify-loader-row-click`、
  `verify-merged-download`、`verify-download-sections`、`verify-download-page`、
  `verify-no-overlap`、`verify-theme`、`verify-offline-name`、`verify-launch-ui`、
  `verify-root-warning` 全部通过；新增 `verify-drawers.ps1` 覆盖行内抽屉与模组详情。
- 实际窗口操作：选中 26.3 → 六个加载器自动出结果 → 点 Forge 行展开抽屉 →
  点 66.0.2 选中 → 行变为「66.0.2」且底部显示「Minecraft 26.3 + Forge 66.0.2」；
  模组页点 Fabric API 卡片 → 详情面板 → 展开 26.4.1 → 点 0.170.1+26.4.1 选中。

## 尚未验证 / 已知限制

- 这只证明了版本列表能查出来、能选中、能进入「当前选择」；
  **没有重新跑一次安装**（比如真实装一个 Forge 66.0.2 / OptiFine / LiteLoader）。
- 外置登录的密码保存、`_authlibServer` 恢复：代码路径已改，但**没有用真实皮肤站账号
  做一次完整登录 → 重启 → 启动游戏**的端到端验证。
- 模组详情的「按 MC 版本分组」把每个版本归到它的第一个 game version 下，
  多目标版本只出现一次。
- 本启动器一个实例只能装一个加载器，所以选中后其余行显示「不兼容」，
  不支持 PCL2 里 Fabric + Fabric API 那种附加组件行。
