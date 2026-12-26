# XINJIE-super-skill

**工业级信捷全栈无头工程套件（XDPPro PLC `.xdp` + TouchWin Pro TS `.xjp` + TouchWin TG/TD `.txp` + `XinjeHmiStudio v4` 独立工作台）**

> **制作 / 开源维护**：**不凡的豪** · **MIT License** · **纯 BYOI（不含任何信捷官方 DLL 与私有工程模板）**
>
> 让 AI Agent（Antigravity、Claude Code、Codex、Cursor 等）安全地**新建与重构**信捷 PLC 程序与触摸屏工程——**所有屏幕控件均为 100% 真实原生控件，绝非贴图，全部经官方 `Hmi.Project.dll` 强校验 0 报错！**

![AI Agent + XINJIE-super-skill 全流程示意图](docs/images/mcp_workflow_overview.png)

---

## 一、优化前 vs 优化后（真实工程 1:1 渲染对比）

无需贴图、不丢任何 PLC 绑定地址，老旧刺眼的工业界面一键蜕变为现代化高对比 SCADA 风格，并自动补全参数用途说明与原生中英双语（零空白）：

| 画面对比 | 改造前（传统老旧 TS 工程） | 改造后（XINJIE-super-skill 原生重构） |
| :---: | :---: | :---: |
| **W1 主页** | ![改造前 W1](docs/images/before_w1_legacy.png) | ![改造后 W1 风格A](docs/images/after_styleA_nordic.png) |
| **W4 参数设置** | ![改造前 W4](docs/images/before_w4_legacy.png) | ![改造后 W4 风格B](docs/images/after_w4_dark.png) |
| **W5 I/O 监控** | ![改造前 W5](docs/images/before_w5_legacy.png) | ![改造后 W5 风格C](docs/images/after_w5_steel.png) |

---

## 二、一套工程 · 一键生成 5 大工业旗舰风格 + 中英双语零空白

每次重构或新建工程时，Skill 可一次并行生成最多 **5 套**跨工程工业视觉风格供选择，并自动写入原生多语言表（`StrLabelDT` / `StrStatusDT` + `PFW260` 切换胶囊）：

| 风格 A · 北欧青绿极简白 | 风格 B · 深空暗夜智控舱 | 风格 C · 德系精工冷钢 |
| :---: | :---: | :---: |
| ![风格 A](docs/images/after_styleA_nordic.png) | ![风格 B](docs/images/after_styleB_dark.png) | ![风格 C](docs/images/after_styleC_steel.png) |

| 风格 D · 极简瓷白轻奢风 | 风格 E · 黑曜熔金旗舰风 | 原生英文界面（EN 零空白） |
| :---: | :---: | :---: |
| ![风格 D](docs/images/after_styleD_porcelain.png) | ![风格 E](docs/images/after_styleE_gold.png) | ![英文模式 EN](docs/images/after_styleE_en.png) |

---

## 三、独立实时矢量桌面工作台 `XinjeHmiStudio.exe` v4（实拍截图）

AI 生成多套风格后，日常小改动**完全无需反复消耗 AI Token**！直接打开配套免安装桌面软件 `XinjeHmiStudio.exe`，自己微调完按 `Ctrl+S` 原生导出 `.xjp`，丢进官方 TouchWin Pro 零报错编译下载：

### 1. 顶部多版本对比栏 · 5 套风格同页秒切对比
> 默认**零模板纯净启动**，拖入多套风格 `.xjp` 即可在顶部同页秒切对比，未导出修改切换时自动暂存不丢失。

![XinjeHmiStudio 多版本对比切换](docs/images/studio_01_5styles_switch.png)

### 2. 原版软件没有的王牌功效 ①：多选多个文字批量改字体 / 增大字号 / 变色 / 框适配字
> 支持空白处拖框 / `Shift+拖框` / `Ctrl+点击` / `Ctrl+A` 一次选中多个文字或输入框，右侧一次性批量改**字体类型（微软雅黑/楷体/黑体等）、字号、`A-/A+`、文字色/填充色/边框色**，配合顶部 6 向对齐、等距分布与 **「框适配字 / 字适配框」**，彻底告别逐个双击改属性的煎熬！

![XinjeHmiStudio 多选文字批量改字体与放大](docs/images/studio_02_multiselect_font.png)

### 3. 原版软件没有的王牌功效 ②：PLC 级 `Ctrl+F` 全工程搜寄存器 → 点击秒跳页面锁定 → `Ctrl+R` 一键替换
> 按 `Ctrl+F` 扫遍全工程画面 + 报警登录表；点击结果行**瞬间跳转到对应页面并高亮锁定该控件**；支持勾选多选 / **「一键切换全部」** / 反选 / 仅勾本页 / **「★ 一键替换全部 (Ctrl+R)」**，内置位/字防误替护栏与 **60 步 `Ctrl+Z/Y` 全工程无损撤销重做**！

| ① `Ctrl+F` 跨页检索并点击秒跳锁定 `W10` (`D1002`) | ② `Ctrl+R` 全工程一键替换完成 (`D1002 ➜ D2002`) |
| :---: | :---: |
| ![Ctrl+F 搜索并跳页锁定](docs/images/studio_03_reg_jump.png) | ![Ctrl+R 全工程替换完成](docs/images/studio_04_reg_replaced.png) |

### 4. Excel CSV 一键批量导入双语报警登录表
> 支持一键导出标准 CSV 模板，用 Excel 填好报警地址、触发条件、等级、组别与中英文内容后一键覆盖/追加导入，自动写入原生 `PagesGroup\Pages` 并同步绑定 `StrLabelDT` 双语库。

![CSV 双语报警批量导入](docs/images/studio_05_alarms_csv.png)

---

## 四、MCP 全栈架构与核心能力全景（共 46 个 MCP 工具）

![XINJIE-super-skill 架构全景图](docs/images/mcp_architecture_summary.png)

| 服务 / 引擎 | 覆盖产品与格式 | 工具数 | 核心特性 |
| :--- | :--- | :---: | :--- |
| **`xinje-xdppro`** | 信捷 PLC `.xdp`（XD / XDM / XDC / XDH / XL / XG 等 555 机型） | 14 | **跨小版本动态符号定位（`XdpSymbolResolver`）**，无版本白名单（已实测 `3.8.0a / 3.8.1a / 3.8.2 / 3.8.2a`）；零界面挂载原厂编译内核 + ARM GCC 交叉编译；梯形图/ST/C/结构体/全局变量/注释全支持 |
| **`xinje-touchwinpro`** | 信捷 **TS 系列** `.xjp`（TouchWin Pro，TS2/TS3/TS5 等） | 23 | BYOI 独立 `AppDomain` 挂载本机官方 `TouchWin Pro` 与 `hmi.db`；**官方 `Hmi.Units.Component` + `DataTables` + `ProjectAlarmLogin` 三重类型强校验**；内置 5 套工业主题 + 程序化 W100 底图 + 顶部 PLC 状态灯带；原生中英双语零丢字；报警 CSV 批量导入；全工程跨页寄存器检索/多选替换 + 60 步全操作无损撤销重做；1:1 离线双语 PNG 预览 |
| **`XinjeHmiStudio` v4** | 独立可视化桌面工作台（WinForms `.exe`，零 Token 微调） | GUI | 基于 `xinje-touchwinpro-mcp.exe` 常驻会话引擎：零模板纯净启动、多版本同页秒切对比、60fps 全图层矢量画布、多选批量排版与自适应、直接新增画面与 9 类原生控件、`Ctrl+F/R` 寄存器搜跳替、60 步 `Ctrl+Z/Y`、报警 CSV 导入、`Ctrl+S` 原生导出 `.xjp` |
| **`xinje-touchwin`** | 信捷 **TG / TD / TM / TH** `.txp`（老 TouchWin） | 9 | 原生 `.txp` 簇链容器与三层校验和读写；61 款面板与 `TD -> TG60` 自动映射；串口/以太网双驱与 13 类声明式真实控件 |
| **统一工程 Skill** | [`skills/xinje-super-skill/SKILL.md`](skills/xinje-super-skill/SKILL.md) | — | 主流程 + 按需 `references/` 手册（动手前主动询问多风格版本数、功能区间/参数用途双语说明必配、5 套工业主题库、防左移与双语防丢字规则、PLC/HMI 联动合同、L1~L5 分层验收矩阵） |

---

## 五、快速上手与一键构建

### 方式 1：免编译便携版（推荐小白/工程师直接开箱即用）
1. 确保本机已安装官方 **TouchWin Pro**（TS 系列）和/或 **XDPPro**（纯 BYOI，不夹带任何官方 DLL）。
2. 前往右侧 **[Releases 页面](../../releases)** 下载 `XinjeHmiStudio-v4.0.0-win-x86-portable.zip` 并解压。
3. 双击 `publish\studio\XinjeHmiStudio.exe` 即可打开独立可视化工作台；将 `skills/xinje-super-skill` 加载到你的 AI Agent 即可体验全自动工程重构与新建！

### 方式 2：从源码一键编译与安装

```powershell
# 编译全套引擎 + XinjeHmiStudio.exe，并打印可直接粘贴的 MCP JSON 配置
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\install.ps1 -CreateDesktopShortcut
```

或仅快速重编 `.NET 4.8` 引擎与可视化工作台（无需 .NET 8 SDK，Roslyn `csc.exe` 秒编）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-workers.ps1
```

如果已安装 `.NET 8.0 SDK`，也可直接编译完整解决方案：

```powershell
dotnet build XINJIE-super-skill.sln -c Release
```

### 三端环境自检

```powershell
.\publish\xdppro\xinje-xdppro-mcp.exe cli xdp_doctor
.\publish\touchwinpro\xinje-touchwinpro-mcp.exe cli twp_doctor
.\publish\touchwin\xinje-touchwin-mcp.exe cli tw_doctor
```

---

## 六、MCP 客户端配置示例（`mcp_config.json`）

```json
{
  "mcpServers": {
    "xinje-xdppro": {
      "command": "<path-to-repo>\\publish\\xdppro\\xinje-xdppro-mcp.exe",
      "args": ["serve"],
      "env": {
        "XDPPRO_DIR": "D:\\Xinje\\XDPPro\\3.8.2a_20261218"
      }
    },
    "xinje-touchwinpro": {
      "command": "<path-to-repo>\\publish\\touchwinpro\\xinje-touchwinpro-mcp.exe",
      "args": ["serve"],
      "env": {
        "TOUCHWIN_PRO_DIR": "D:\\TouchWin Pro"
      }
    },
    "xinje-touchwin": {
      "command": "<path-to-repo>\\publish\\touchwin\\xinje-touchwin-mcp.exe",
      "args": ["serve"],
      "env": {
        "TOUCHWIN_DIR": "D:\\TouchWin 编辑工具"
      }
    }
  }
}
```

---

## 七、TouchWin Pro（TS 系列 `.xjp`）全部 23 个 MCP 工具清单

| 工具名 | 功能说明 |
| :--- | :--- |
| `twp_doctor` | 检查本机 `TouchWin Pro` 安装、`hmi.db` 寄存器库及全套分辨率模板 |
| `twp_inspect_project` | 只读检查 `.xjp`：源 SHA-256、屏型号/分辨率、PLC 设备、全部画面清单、控件类型统计、布局错误汇总与绑定寄存器 |
| `twp_inspect_screen` | 深度透视指定画面：屏幕相对坐标 `(sx, sy, w, h)`、文本/字号/配色、PLC 读写/状态绑定、跳页目标及布局/裁切问题 |
| `twp_audit_layout` | 审计单页或全部用户画面的越界、Windows 真实字体度量文字裁切及控件重叠 |
| `twp_audit_texts` | 全工程多语言防丢字体检：扫描全部用户画面与 `StrLabelDT`/`StrStatusDT`，统计丢字风险（`blankRiskEn`）、漏译词条与不一致项 |
| `twp_render_preview` | 生成 1:1 离线 PNG 预览图（支持 `previewLang: 0` 中文 / `1` 英文、自动合成公共层控件、可选红黄诊断框） |
| `twp_edit_controls` | 有界无损编辑已有原生控件（源 SHA-256 守卫、双语表绑定、纯平 SVG 皮肤着色、官方 DLL 强校验与往返重开校验） |
| `twp_add_controls` | 向画面批量添加 100% 真实原生 TS 控件（含 `language_switch`、`alarm_display`、`alarm_history`），自动通过 `hmi.db` 绑定 PLC 寄存器 |
| `twp_batch_optimize` | 通用整工程/多页一键优化引擎：内置 **5 套工业主题** + 程序化 W100 底图 + 顶部 PLC 状态灯带 + 防左移越界 + GDI+ 字体防截断 + 原生双语零丢字 |
| `twp_clone_screen` | 克隆已有画面为新画面 ID，支持批量文本替换（适合多工位页面快速复制） |
| `twp_create_project` | 基于本机官方分辨率模板（`800x480`、`1024x600`、`1280x800`、`1920x1080` 等）新建空白 `.xjp` 工程 |
| `twp_cross_check_plc` | 交叉比对 `.xjp` 全部 PLC 绑定寄存器与 `xdp_inspect_project` 导出的 PLC 变量表/注释/梯形图 |
| `twp_list_alarms` / `twp_import_alarms` | 读取/批量导入原生报警登录表（`PagesGroup\Pages -> AlarmConfigProperty`），支持 UTF-8 / GBK CSV 或 JSON，自动写入中英双语 `StrLabelDT` 并经官方 `ProjectAlarmLogin` 强校验 |
| `twp_session_find_registers` / `twp_session_replace_register` | PLC 级 `Ctrl+F` 全工程（画面 + 报警表）寄存器检索，以及 `Ctrl+R` 多选勾选 / 单项 / 本页 / 全工程批量替换（内置位/字防误替护栏与官方 DLL 强校验） |
| `twp_session_undo` / `twp_session_redo` | 全工程 60 步无损事务撤销与重做（覆盖多选排版、增删控件、新建画面、寄存器替换、报警导入等全部变更） |
| `twp_session_*`（其余实时会话工具） | `open` / `get_screen` / `apply_edits` / `add_controls` / `delete_controls` / `add_screen` / `list_alarms` / `import_alarms` / `save` / `close`：支撑 `XinjeHmiStudio v4` 毫秒级矢量交互编辑 |

---

## 作者与致谢

- **制作 / 开源维护**：**不凡的豪**
- **上游致谢**：本项目基于开源项目 [`xinje-automation-mcp`](https://github.com/jkdodin2003/xinje-automation-mcp)（MIT License）演进扩展，新增完整 `TouchWin Pro` (`.xjp`) 23 工具内核、`XINJIE-super-skill` 全栈技能体系与 `XinjeHmiStudio v4` 实时矢量桌面工作台。

## 开源协议

[MIT License](LICENSE)
