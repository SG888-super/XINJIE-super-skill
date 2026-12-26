---
name: xinje-super-skill
description: Industrial-grade headless engineering workflow for Xinje PLC (XDPPro .xdp: XD/XDM/XDC/XDH/XL/XG across 3.8.x builds), TouchWin Pro HMI (TS series .xjp), and TouchWin HMI (TG/TD/TM/TH .txp). Covers guarded lossless editing of existing projects, real native control generation (never pasted images), offline visual PNG preview, text-clipping/layout auditing, and PLC<->HMI register cross-checking.
---

# XINJIE-super-skill — 信捷全栈工业工程技能（XDPPro + TS + TG/TD）

本技能把信捷 **PLC（`XDPPro` `.xdp`）**、新一代 **TS 系列触摸屏（`TouchWin Pro` `.xjp`）** 与经典 **TG/TD/TM/TH 系列触摸屏（`TouchWin` `.txp`）** 统一到一套严谨的工业级工程工作流中。

## 核心工程红线（不可违背）

1. **绝不直接破坏原工程**：修改任何已有 `.xdp` / `.xjp` / `.txp` 前，先只读检查并记录源 SHA-256；默认先做 **预检（`commit: false`）**，真正落盘时优先输出到**新文件路径（`outputPath`）**，若需就地覆盖必须提供**不存在的备份路径（`backupPath`）**。
2. **必须是结结实实的原生控件，严禁贴图糊弄**：所有触摸屏优化与新建必须生成或修改原厂真实控件（如 TS 系列的 `StaticStringControl`、`GRectangleControl`、`DigitalControl`、`KeypadControl`、`PilotLampCommonControl`、`FunctionKeyControl`；TG/TD 系列的原生 13 类控件），绝不把整页画面画成一张静态背景图片贴上去应付。
3. **100% 保留既有业务与未知字段**：优化老屏幕 UI（改布局、对齐、字体、配色、去裁切）时，不得丢失任何已有 PLC 寄存器绑定、权限、显示/使能条件、触发动作、公共层引用或未知厂商字段。
4. **先看图再交付（视觉闭环）**：任何 TS 触摸屏优化或新建后，必须运行 `twp_audit_layout` 与 `twp_render_preview` 生成 1:1 离线预览 PNG，用视觉核对无越界、无文字裁切、无重叠后再交付。
5. **跨版本自适应，不写死小版本白名单**：`xinje-xdppro` 通过 `XdpSymbolResolver` 动态解析 `.NET Reactor` 符号（已验证 `3.8.0a / 3.8.1a / 3.8.2 / 3.8.2a`）；`xinje-touchwinpro` 通过独立 `AppDomain` 挂载本机官方 `TouchWin Pro` 程序集与 `hmi.db`。
6. **分层如实记录验收范围**：严格区分“离线往返重开校验 / 原厂编译器检查 / 离线视觉预览 / 原厂软件打开重存 / 本机模拟 / 实体硬件下载”，未执行的环节明确标明待验，绝不把 `ok: true` 夸大为“已现场投运”。

---

## 第一步：环境自检与工程识别

动手前按目标产品调用对应自检工具：
- **PLC（`.xdp`）**：`xdp_doctor`（确认 `zeroGuiVerified: true`、`symbolBindingMode: "dynamic_structural_resolved"`、ARM GCC 工具链）
- **TS 系列 HMI（`.xjp`）**：`twp_doctor`（确认 `TouchWin Pro` 安装路径、`HMI\hmi.db` 寄存器库、可用分辨率模板）
- **TG/TD/TM/TH 系列 HMI（`.txp`）**：`tw_doctor`（确认 `TouchWin` 安装路径、61 款面板模板、串口/以太网驱动）

按扩展名分流：
- `.xdp` -> `xinje-xdppro`（14 个工具）
- `.xjp` -> `xinje-touchwinpro`（23 个工具，TS2/TS3/TS5 等 TouchWin Pro 工程；另配独立免依赖 `XinjeHmiStudio.exe` v4 可视化桌面工作台）
- `.txp` -> `xinje-touchwin`（9 个工具，TG/TD/TM/TH 等 TouchWin 工程）

---

## 第二步：标准工作流

### ★ 铁律：TS 画面优化 / 口述新建前的「多风格版本」确认
每次用户要求优化已有 TS 触摸屏（`.xjp`）或口述新建 TS 模板时，**动手生成前先主动询问用户**：
1. **生成几个风格对比版本**（默认推荐 **3 个或全部 5 个版本**，也可按需指定 1~5 个）；
2. **偏好哪些工业视觉风格**（内置 **5 套**可跨工程复用的原生控件+底图+顶部运行状态灯带风格库，支持自定义配色/元素）：
   - **风格 A：`nordic-scada-teal`（北欧青绿极简白）** — 浅灰点阵底 `#F1F5F9` + 深石墨通栏 `#1E293B` + 青绿主强调 `#0F766E` + 纯平 `button_34` & 细边 `data_11` + 圆角卡片。
   - **风格 B：`cyber-dark-cockpit`（深空暗夜智控舱）** — 午夜蓝黑网格底 `#0B1120` + 炭黑导航 `#020617` + 磨砂深蓝卡 `#131D31` + 电光青 `#06B6D4`/`#22D3EE` + HUD 角标与荧光数据框。
   - **风格 C：`siemens-precision-steel`（德系精工冷钢）** — 冷钢毫米网格底 `#DCE3EC` + 海军深蓝顶栏 `#0F2942` + 工业安全橙 `#EA580C` + 立体微凸 `button_18` & 凹槽仪表 `data_17` + 刚性 2px 钢边。
   - **风格 D：`apple-porcelain-light`（极简瓷白轻奢风）** — 全浅色通透无压迫感：纯净云白顶栏 `#FFFFFF` + 柔雾浅灰左侧导轨 `#EFF3F8` + 苹果蓝高亮 `#2563EB` + 12px 大圆角纯白卡片。
   - **风格 E：`obsidian-gold-luxury`（黑曜熔金旗舰风）** — 温暖黑曜炭底 `#111216` + 哑光黑导轨 `#090A0D` + 香槟熔金 `#D97706`/`#FBBF24` + 立体金属按键 `button_18` + 暖金数值框。
3. **交付后直连 `XinjeHmiStudio.exe` v4 省 Token 闭环**：多版本生成并视觉验收后，拉起独立桌面程序 `XinjeHmiStudio.exe`（默认零模板纯净启动，传入文件即自动进入多版本对比），工程师可在顶部「多版本对比栏」同页秒切对比、**拉框 / `Ctrl+点击` 多选批量改字体/字号/颜色、一键对齐/等距/同宽高/框适配字/字适配框**、新增 9 类原生真控件（含实时/历史报警表）、`+ 新建画面`、**`Ctrl+F` 全工程寄存器检索锁定与 `Ctrl+R` 多选勾选/一键切换全部批量替换**、**一键 CSV 批量导入报警并同步双语多语言库**，且全操作支持 **`Ctrl+Z` / `Ctrl+Y` 60 步无损撤销重做**，满意后 `Ctrl+S` 直接导出 `.xjp`，小改动无需再消耗 AI Token。

### ★ 铁律：功能区间与参数用途说明必配（旧工程缺漏也要主动补齐）
无论是**优化已有旧工程**还是**口述新建 TS 模板**，每个功能区间（卡片/参数块/工艺设定区）上方必须配备清晰简洁的**功能用途/参数说明条**（中文 + 英文双语同步写入 `StrLabelDT`），明确告知现场操作员“这一组参数是干嘛的、调大/调小有什么影响”。即使客户发来的旧工程原本没有写说明，也应结合画面上下文或 `.xdp` PLC 注释主动补上，提升易读性与防误操作安全性。

### ★ 原生报警批量导入与多语言联动（`twp_list_alarms` / `twp_import_alarms`）
- 信捷 TS 报警登录表原生存储在 `PagesGroup\Pages -> Pages.GlobalWindow.AlarmLogin.AlarmConfigProperty.ConfigInfoLst`，且每条报警文本（`Res`）与画面控件共用 `ContextGroup\Context -> DataTables.StrLabelDT` 多语言库。
- 支持通过标准 CSV 表格或用户口述（触发地址、触发条件、中文/英文报警内容、报警等级 0~7、组别 0~254、蜂鸣器/背光/弹窗画面号）调用 `twp_import_alarms` 一键写入并自动同步中英双语，全程经官方 `Hmi.Project.ProjectAlarmLogin` 反序列化强校验（0 错）。

### 场景 A：优化已有 TS 触摸屏工程（`.xjp`）
1. `twp_inspect_project` + `twp_audit_texts` 获取 `sourceSha256`、分辨率、全部画面清单、布局错误与多语言防丢字基线。
2. 按用户确认的版本数，调用 `twp_batch_optimize` 分别指定 `theme`（`nordic-scada-teal` / `cyber-dark-cockpit` / `siemens-precision-steel` / `apple-porcelain-light` / `obsidian-gold-luxury`）+ `generateThemeBackdrop: true` + `addTopStatusBar: true` 生成多套风格版本 `.xjp`（含防左移越界裁边 + GDI+ 密度自适应字号 + 原生中英双语零空白兜底 + 动态状态 `● 中文 / ● EN` 语言切换键 + 首页顶部 PLC 运行/暂停/报警三联状态灯 + 官方 DLL 三重强校验）。
3. 局部画面精修调用 `twp_edit_controls`（带 `expectedSourceSha256`）或 `twp_add_controls`，先 `commit: false` 预检再落盘，**绝不改动任何 `ReadVar`/`WriteVar`/`StatusVar`/`Perm` 业务绑定**。
4. 完成后运行 `twp_audit_texts`（确认 `blankRiskEn == 0`）+ `twp_render_preview`（分别检查 `previewLang: 0` 中文与 `previewLang: 1` 英文 PNG）完成视觉闭环，再交由 `XinjeHmiStudio.exe` 多版本对比与自由微调。

### 场景 B：从零生成可直接使用的 TS / TG 触摸屏工程
- **TS 系列（`.xjp`）**：`twp_create_project`（基于官方分辨率模板） → `twp_add_controls`（批量添加真实原生控件与 `hmi.db` 解析的 PLC 寄存器绑定） → `twp_clone_screen`（按工位/通道批量复制并替换文字） → `twp_audit_layout` + `twp_render_preview` 视觉收口。
- **TG/TD 系列（`.txp`）**：`tw_list_panels` → `tw_build_project`（声明式生成多画面与 13 类真实控件） → `tw_verify_project`（三层校验和 + 往返校验）。

### 场景 C：PLC + HMI 联动开发与地址核对
1. 用 `xdp_inspect_project` 导出 PLC 工程（机型、全局变量表、掉电保持 `HD`、7000+ 软元件注释、梯形图 IL）。
2. 用 `twp_cross_check_plc` 自动交叉比对 `.xjp` 画面里的全部 PLC 绑定寄存器与 `.xdp` 全局变量/注释/梯形图，定位未匹配或漏注释地址。
3. 修改 PLC 后必须调用 `xdp_compile_project` 确认 `ok: true`、`ladderCheck: "OK"` 及全部 C/ST POU 交叉编译通过。

---

## 按需查阅的工程参考手册

- [HMI 设计、配色与无损优化手册](references/hmi-design-and-optimization.md) — TS5 画布坐标系、Win32 `COLORREF` 颜色、工业推荐配色、防裁切标准与 `UsedCtrls` 公共层规则。
- [PLC/HMI 联动合同与分层验收规范](references/plc-hmi-contract-and-validation.md) — XDPPro 跨版本机制、16 位字对齐、GBK 编码、地址核对规则及开源脱敏与分层验证模板。

---

## 实测视觉效果与工作台截图预览

| 改造前（传统旧版 TS 屏幕） | 改造后（5 大工业风格之一 · 原生真控件） |
| :---: | :---: |
| ![改造前 W1](../../docs/images/before_w1_legacy.png) | ![改造后 W1](../../docs/images/after_styleA_nordic.png) |

| `XinjeHmiStudio v4` 多选批量改字体与放大 | `Ctrl+F / Ctrl+R` 跨页检索跳页锁定与一键替换 |
| :---: | :---: |
| ![多选文字改字体放大](../../docs/images/studio_02_multiselect_font.png) | ![寄存器检索与一键替换](../../docs/images/studio_04_reg_replaced.png) |

![MCP 全栈架构全景](../../docs/images/mcp_architecture_summary.png)
