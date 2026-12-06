# 致谢与独立性声明 / Acknowledgements and Independence Statement

## 中文

### 本项目是独立实现

Lodestone 是独立编写的 Minecraft 启动器核心库，**不包含任何 PCL（Plain Craft Launcher）的源代码**。

这一点经过 token 级比对验证（2026-10-24，对照 `Meloong-Git/PCL` 全部 113 个 `.vb` 文件）：

| 指标 | 结果 |
| --- | --- |
| 精确 token 覆盖率 | 0.131% |
| 最长连续重合片段 | 18 tokens |
| 同语言无关代码底噪（对照组） | 4.713% / 206 tokens |
| 共有字符串常量 | 均为外部规范强制（OAuth 端点、Maven 坐标、生态文件名等） |

检测脚本见 `_pcl_ref/`，可复跑。相似度低于同语言无关代码的固有底噪 36 倍。

### 设计与架构致谢

本项目的架构思路受益于以下项目，**仅借鉴公开的设计思想，不含其代码**：

- **[Plain Craft Launcher (PCL)](https://github.com/Meloong-Git/PCL)** — 作者 **龙腾猫跃**
  借鉴了任务模型（每个耗时操作带进度与取消）、扁平配置键风格、崩溃分析的分级判定思路。
  项目主页：<https://meloong.com/pcl>
  作者赞助页：<https://meloong.com/afd/a/LTCat>

- **[HMCL](https://github.com/HMCL-dev/HMCL)**
  借鉴了设置继承分层、服务定位、数据驱动下载源回退的工程化拆分。

### 无隶属关系声明

Lodestone 与 PCL 的开发者**无任何隶属、合作、授权或背书关系**。

- 本项目名称不使用 "Plain Craft Launcher"、"PCL" 或其任何变体
- 本项目不代表 PCL 官方，也不应被理解为 PCL 的后续版本、分支或衍生发行版
- 本项目的界面、配色、赞助机制均与 PCL 无关（界面为独立设计的深色单窗口，不使用 PCL 的布局、配色或视觉元素）

### 关于 PCL《存储库合理使用指南》

PCL 的《存储库合理使用指南》将「参考极小部分内容开发启动器」列为**轻度使用**，其要求为：给出署名，且不得与 PCL 混淆或暗示关联。

本文件即为对第一条要求的履行；第二条由上述「无隶属关系声明」履行。

原指南：<https://github.com/Meloong-Git/PCL/blob/main/LICENCE>

---

## English

### Independent implementation

Lodestone is an independently written Minecraft launcher core library. It contains
**no source code from PCL (Plain Craft Launcher)**.

Verified by token-level comparison on 2026-10-24 against all 113 `.vb` files in
`Meloong-Git/PCL`: 0.131% exact token coverage, longest contiguous shared run of
18 tokens — below the 4.713% / 206-token baseline measured between unrelated files
of the same language. The detection scripts live in `_pcl_ref/` and can be re-run.

### Design credits

Architectural ideas — not code — were informed by:

- **Plain Craft Launcher (PCL)** by **龙腾猫跃** — task model with per-operation
  progress and cancellation, flat configuration keys, tiered crash analysis.
- **HMCL** — layered settings inheritance, service location, data-driven
  download-source fallback.

### No affiliation

Lodestone is not affiliated with, endorsed by, or derived from PCL. It does not
use the "Plain Craft Launcher" or "PCL" name in any form, and must not be read as
an official version, fork, or redistributed variant of PCL.
