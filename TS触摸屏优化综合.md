# TS触摸屏优化综合（XINJIE-super-skill 跨电脑交接与工程知识总览）

> **文档用途**：本文件用于跨电脑 / 新对话无缝接续开发。将整个 `XINJIE-super-skill` 文件夹拷贝到新电脑并打开工作区后，把下方「新对话第一句话」直接发给 AI 即可满血接管，无需搬运庞大的旧聊天数据库。
> **脱敏说明**：本文档不包含任何客户公司名称、客户私有工程文件或信捷厂商二进制文件，可直接随开源仓库保存。

---

## 一、新电脑快速接续启动词（直接复制作为第一句话）

```text
请先阅读工作区根目录的 TS触摸屏优化综合.md，以及 skills/xinje-super-skill/references/hmi-design-and-optimization.md，了解我们目前在 XINJIE-super-skill、TouchWin Pro (TS5 .xjp)、XinjeHmiStudio 实时矢量工作台与 XDPPro (.xdp) 上的全部进度、设计规矩和底层避坑经验。确认已掌握后，告诉我环境检查情况，我们接着往下做。
```

---

## 二、项目定位、范围与硬约束（红线）

### 1. 项目形态与目标
- **项目名称**：`XINJIE-super-skill`（`XINJIE-super-skill.sln`）
- **形态二（核心开源资产）**：跨客户端开源 AI Agent Skill + MCP 套件（支持 Antigravity / Claude Code / Cursor / Codex 等），严格 **BYOI（Bring Your Own Installation）**——仓库中绝不包含信捷官方 DLL/EXE，运行时动态定位本机已安装的信捷软件目录。
- **形态三（可视化桌面工作台）**：`XinjeHmiStudio.exe`（轻量 .NET 4.8 WinForms 60fps 实时矢量可视化工作台），供工程师日常直接微调坐标、字号、中英文、配色、批量优化，小改动无需每次呼唤 AI。

### 2. 支持设备范围
- **PLC**：专注 **XDPPro (`.xdp`)**（`XD / XDM / XDC / XDH / XL / XG` 系列，实测机型如 `XD5E-60T10`），**不考虑 XC / XCPPro**；兼容 XDPPro 3.8.x 各小版本动态解析 DLL。
- **HMI**：核心重点为 **TouchWin Pro TS 系列 (`.xjp`)**（实测机型 `TS5-1000-E/W/4G`，1024×600，38 用户画面，2868 控件，136 PLC 寄存器），同时保留经典 **TouchWin TG / TD / TM / TH (`.txp`)** 支持。

### 3. 工程红线（不可违背）
1. **绝不直接修改原始工程**：任何编辑必须先复制到隔离副本（若 `Hmi.exe` 正打开文件需用 `FileShare.ReadWrite` 读取），导出走 `outputPath` 或强制 `backupPath`。
2. **100% 真实原生控件**：绝不用静态整图冒充触摸屏画面；每个按钮、数值框、指示灯、文字、底图都必须是 TouchWin Pro 原生控件，且每次写入必须通过官方 DLL 类型反序列化校验（`ValidateScreenAgainstVendorTypes` + `ValidateShapesAgainstVendorTypes` + `ValidateContextAgainstVendorTypes`，0 报错）。
3. **严格脱敏与 BYOI**：仓库内零客户 `.xdp/.xjp/.txp`、零客户公司名、零信捷官方 DLL/EXE。
4. **诚实验证分级（L1–L5）**：只声明实际执行过的校验级别（离线结构/DLL 校验、离线渲染、TouchWin Pro 实机编译、XDPPro 无头编译、真机硬件联调）。
5. **省 Token 与高效习惯**：独立读取/搜索并行批处理；多步 `.xjp` 编辑复用单个常驻 MCP 进程；常规预览图检视优先低/中分辨率。

---

## 三、仓库结构与核心模块清单

```text
XINJIE-super-skill/
├── TS触摸屏优化综合.md                 # 本交接与总览文档
├── README.md                           # 开源主说明文档
├── XINJIE-super-skill.sln              # 全量解决方案（含 Studio 与 3 个 MCP）
├── scripts/
│   ├── install.ps1                     # 一键 BYOI 环境检测、编译与桌面快捷方式脚本
│   └── build-workers.ps1               # csc.exe 无 SDK 依赖快速构建 3 个 net48 x86 程序
├── skills/xinje-super-skill/
│   ├── SKILL.md                        # Agent 技能主入口
│   └── references/
│       ├── hmi-design-and-optimization.md      # TS5 视觉/双语/排版 v1-v12 完整手册
│       └── plc-hmi-contract-and-validation.md  # PLC<->HMI 寄存器契约与安全写回规范
├── src/
│   ├── XinjeTouchWinPro.McpServer/     # [核心] TS 系列 (.xjp) MCP 引擎 (net48 x86)
│   │   ├── TouchWinProDomainEngine.cs  # 全量工具 + 常驻会话 API + 官方 DLL 校验
│   │   ├── TouchWinProRenderer.cs      # 离线 1:1 预览渲染 + 公共底层合成 + .xof 图片解码 + 越界/截断审计
│   │   ├── TouchWinProControlFactory.cs# 100% 原生控件工厂 + 纯平矢量 SVG 皮肤 + 图片资源注册
│   │   ├── TouchWinProBatchOptimizer.cs# 工业美学配色 + 密度自适应字号 + 防丢字中英词典引擎
│   │   ├── TouchWinProLocator.cs       # 本机 TouchWin Pro 安装目录与模板自动定位
│   │   └── McpToolCatalog.cs           # MCP 工具 Schema 清单
│   ├── XinjeHmiStudio/                 # [核心] 60fps 实时矢量桌面工作台 (net48 x86)
│   │   ├── HmiCanvasControl.cs         # 双缓冲实时矢量画布（拖拽/8控点缩放/方向键/图片渲染/图层）
│   │   ├── MainForm.cs                 # 画面列表 + 全量控件浏览器 + 实时属性栏 + 批量优化台
│   │   ├── McpSessionClient.cs         # 持久化 stdio JSON-RPC 客户端
│   │   └── Program.cs                  # 入口与 --self-test 自动化基准/自检
│   ├── XinjeXdp.Worker/                # XDPPro (.xdp) 32位无头编译与读写引擎 (net48 x86)
│   ├── XinjeXdp.McpServer/             # XDPPro MCP 宿主服务 (net8)
│   └── XinjeTouchWin.McpServer/        # 经典 TouchWin (.txp) MCP 服务 (net8)
└── publish/                            # 本地编译产物（gitignore 不入库）
    ├── studio/XinjeHmiStudio.exe
    ├── touchwinpro/xinje-touchwinpro-mcp.exe
    ├── xdppro/XinjeXdp.Worker.exe & xinje-xdppro-mcp.exe
    └── touchwin/xinje-touchwin-mcp.exe
```

---

## 四、TS5 触摸屏视觉与工艺优化规矩（v1 → v12 实战沉淀）

以下全部规矩均已在 12 工位攻牙/打孔转盘机真实项目（38 页、2868 控件）上经 TouchWin Pro 实机编译与人工逐页确认通过：

### 1. Nordic SCADA 哑光工业美学配色
- **顶栏 / 左侧深色导航栏**：`#1E293B`（Slate-800），无渐变、无接缝，全宽通栏（`0..canvasW`）。
- **主强调色（当前页高亮 / 标题竖条 / 核心动作）**：`#0F766E`（Teal-700），按下态 `#115E59`。
- **工作区底色 & 卡片**：浅灰底 `#F1F5F9` + 纯白卡片 `#FFFFFF` + 细腻描边 `#CBD5E1`；标题采用 `|` 竖线色条引导。
- **语义功能色**：
  - 正常/运行/安全动作：翡翠绿 `#059669` / 青绿 `#0F766E`
  - 警戒/防断上限对比/清零：琥珀橙 `#D97706`
  - 急停/单次停止：警示红 `#DC2626`
  - 辅助手动点动：工业蓝 `#0284C7`

### 2. 官方原生纯平 SVG 皮肤选型（严禁使用会变形的高光图）
- **通用按钮 / 指示灯**：`Resource\Pic\Button\Flat\button_34_a.svg`（抬起）与 `button_34_b.svg`（按下）——纯平微圆角（`rx=8`）、无渐变、按压变深有按感、任意长宽比**不变形**。
  - *避坑*：禁止再用厚重高光 `button_18_a/b.svg` 或宽高拉伸严重变形的胶囊 `button_33_a/b.svg`。
- **圆形工位指示灯**：`Resource\Pic\Button\Flat\button_25_a.svg` / `button_25_b.svg`（纯平正圆，专用于首页环形 12 工位状态灯）。
- **数值输入 / 显示框**：`Resource\Pic\Data\data_11.svg`（细边框现代白底纯平框），替代老旧粗黑立体框 `data_17.svg`。

### 3. 空间充裕自动提字号 & 密度自适应排版规矩
- **核心铁律**：*只要当前画面空间充裕，就必须主动提升字体大小与卡片呼吸感，绝不留大面积无聊空白。*
- **角色基准字号**：
  - 顶栏标题 / 分区标题：`13.5–14pt`
  - 常规正文与按钮：`12pt`
  - 高密 IO 监控表（如 44 行监控页）：`10–11pt`（严格单行不折行）
  - 单位标签（`MM`、`RPM`、`S`、`个`）：`10.5pt`，且宽度 `<34px` 自动加宽避免 `M\nM` 竖排折行。
- **密度自动阶梯加权**：
  - 交互控件 `<= 36`（如分段抬起页 `W57/W59..W68`、设置页 `W4`）：字号自动 `+2.5pt` 升至 `13.5–15pt`，同时配阶段编号徽章（`01`–`05`）、行分隔线和右侧工艺说明卡。
  - 交互控件 `<= 55`：字号 `+0.5pt`。

### 4. 工艺逻辑配对排版与专业说明规矩
- **打孔页（W10–W17）与攻牙页（W18–W20）**：
  - 监控值必须与对应的比较阈值成对归组，绝不混排：
    - **防断上限对比（琥珀卡片）**：`进给最大值` ↔ `丝锥防断值`（或 `进给上限值`）；攻牙页另有 `主轴最大值` ↔ `主轴上限值`。
    - **转矩下限对比（青绿卡片）**：`进给平均值` / `转矩平均值` ↔ `转矩下限值`。
  - **速度与延时设定**：所有速度参数（主轴速度、进给正/反转速度、空转速度、手动打孔速度、返回延时/牙距）归拢在同一居中矩阵卡片内。
  - **工位位置示教**：`取工件原点 / 取空转位置 / 取牙深位置` 与各自数值框独立成卡。
- **工位参数设置页（W85–W95）**：
  - 必须配中英双语工程原理解释：明确区分 **① 平均值采样区间（用于计算转矩平均值）** 与 **② 最大值采样区间（用于计算峰值/防断值）**；明确标注 **`机械传动齿轮比 = 电机齿数 : 主轴齿数`** 公式与居中冒号 `:`，以及各开关/延时/刚性/盲孔/脉冲参数含义。
- **首页（W1）**：
  - 立体 3D 设备动图（12 帧 GIF）+ **12 个圆形工位状态灯（`1`–`12` 从 6 点钟方向逆时针向右排布：`90° → 60° → 30° → 0° ... → 120°`）** + 4 个实时 PLC KPI 卡片 + 报警表 + 右上角 `中文 / EN`（`PFW260`）切换胶囊。
- **导航当前页高亮**：
  - 顶部工位切换按钮栏 & 左侧公共导航栏均需在当前激活页面呈现高亮态 + 左侧青绿指示条，让操作工一眼知道身处哪一页。

---

## 五、底层核心踩坑与永久修复记录（新电脑开发必读）

以下全部为实测中血泪踩出并**已永久固化进引擎源码**的关键事实：

1. **`DigitalControl` 实机数字撑大到 ~28pt 的陷阱**：
   - 根因：TouchWin Pro 控件的 `TextStyle.Fonts.AutoSize = true` 且 `MaxSize = 300.0` 时，实机 `Hmi.exe` 会无视 `Fonts.Size` 把 `0000.00` 撑满整个框。
   - 修复：`ApplyFontAndColorPatch` 已强制写入 `AutoSize = false`、`IsFontFixed = true`、`MaxSize = fontSize`（v12 全工程 526 个数值框均验证 0 异常）。
2. **公共底窗口/顶窗口真正字段是 `Tempelement.BottomWinId` / `TopWinId`**：
   - `UsedBtmWinIds` / `UsedTopWinIds` / `UsedCtrls` 存的是**反向引用索引**（例如 `W100` 的 `UsedBtmWinIds` 列出所有引用它的画面 `[1,4,5,10..95]`，而 `W16` 的 `UsedBtmWinIds` 是空的 `[]`）。
   - `HandleRenderPreview` 与 `HandleSessionGetScreen` 已统一改读 `Tempelement.BottomWinId`（画在底层）和 `Tempelement.TopWinId`（画在顶层）。
3. **内置 PNG / GIF 原图解码路径**：
   - `GGifPicControl` 的真实图片字节以 Base64 保存在 `Resource\OriginalFiles\<FileHash>.xof` 的 `FileData.$value` 中。
   - 解码缓存**必须**放在 `ws.TempRoot\_img_cache`（在 `ws.WorkDir` 之外），否则 `FileModuleHelper.Save(WorkDir, ...)` 会把缓存文件也打进 `.xjp`！
4. **缩放按钮/数值框/指示灯必须同步 SVG 尺寸**：
   - `HandleEditControls` 与 `HandleSessionApplyEdits` 在修改 `w/h` 时无条件同步 `Key`、`Keys[i]`、`StatusKeys[i]` 内的 `Item.Width / Height / ImageConfig.Size`，彻底杜绝 `Hmi.exe` 裁切或拉伸变扁。
5. **`GRectangleControl` 顽固银灰渐变与接缝修复**：
   - 修改矩形填充色时必须同时清零 `FillStyle = 0`、`FillinStyle = 0`、`ColorFillinStyle = 0`、`Gradient = 0`，且设置 `EndColor = BackColor`；支持 `useFill` 开关。
6. **中英双语零丢字 & 切换语言防拉宽变形**：
   - `ContextGroup\Context` 必须严格保留 `$type` 与 `$values`（`TypeNameHandling.All`）。
   - 必须清空无用语言槽 `Langs[2..15]`（`clearExtraLanguages = true`），避免遗留长字符串触发 TouchWin Pro 的 `CacuMinSize` 把按钮强行拉宽偏移。
   - `EnsureMultiLangStyle` 区分 `StaticStringControl`（`padW = 6`）与按钮/指示灯（`padW = 20` + `IsFontFixed = true`）。
   - 编辑已绑定多语言表（`TableNo >= 0` 或 `Id >= 0`）的控件时，即使只改中文或只改英文，引擎也自动同步更新 `StrLabelDT` / `StrStatusDT`，防止实机仍显示旧字。
7. **多工位同类页面控件编号差异**：
   - 同类页面（如 `W18` 与 `W19/W20`）内部 `ST3/ST6/DDI3/DDI5` 编号未必一一对应；批处理脚本应按「中文文本 + 行坐标邻近度」动态匹配，不要死绑硬编码控件名。
8. **Windows / PowerShell 5.1 工具链细节**：
   - 含中文的 `.ps1` 脚本必须保存为 **UTF-8 with BOM**。
   - TouchWin Pro 与 XDPPro 的官方 DLL 均为 **32 位 x86**，反射或调用必须用 x86 进程（或 `SysWOW64\WindowsPowerShell`）。
   - `twp_render_preview` 语言参数是 `previewLang`（`0=中文`，`1=英文`）；`HMIWindow_V2.WinColor` 必须写 Win32 整型。

---

## 六、实时矢量工作台 `XinjeHmiStudio.exe`（v2）现状与实测指标

最新重构完成的 `XinjeHmiStudio.exe` 已彻底解决“改元素无实时响应、反应慢、控件不全”三大痛点：

- **常驻解包会话（`TouchWinProDomainEngine.cs`）**：
  - 新增 `twp_session_open` / `twp_session_get_screen` / `twp_session_apply_edits` / `twp_session_save` / `twp_session_close`。
  - 打开 `.xjp` 时只解包 **1 次**；切页和编辑都在解包目录增量完成并走官方 DLL 强校验，只在点击「导出 `.xjp` (`Ctrl+S`)」时才打包压缩。
- **60fps 交互矢量画布（`HmiCanvasControl.cs`）**：
  - 完整按图层顺序渲染：**公共底层（如 W100 背景图 + 5 个深色侧边栏按钮）→ 本页全部控件（含真实解码的 3D 动图/背景图、圆角卡片、圆形工位灯、数值框、报警表等）→ 顶层**。
  - 支持鼠标**拖拽移动**、**8 控点缩放**、**方向键 1px 微调**（`Shift+方向键` = 5px）、`Ctrl+点击` 穿透重叠控件、**双击底层控件直跳 `W100` 编辑**、网格与画布缩放。
- **全量控件浏览器 + 实时联动属性栏（`MainForm.cs`）**：
  - 左下角展示**本页 + 底层/顶层 100% 全部控件**（例如 `W16` 共 97 个 = 本页 91 + 底层 W100 的 6 个），支持关键词过滤和图层筛选。
  - 右侧属性栏改坐标、中英文、字号、对齐、圆角、选色 **0ms 立即重绘画布**，后台 260ms 防抖自动写入并做官方 DLL 校验；中/英文预览 **0ms 瞬切**；支持 `Ctrl+Z / Ctrl+Y` 撤销重做。
- **实测性能基准（8.3MB 38 页真实 TS5 工程）**：
  - 切换画面：`57–110 ms`（旧版 ~2000 ms，提速 20–30 倍）
  - 拖拽 / 改字 / 换色 / 中英切换：`0–8 ms` 实时响应
  - 后台官方 DLL 校验写入（预热后）：`~80 ms`，`vendorErr = 0`
- **v3 新增多版本对比与可视化编程能力（2026-12-26）**：
  - **顶部「多版本对比栏」**：支持命令行/拖拽/按钮一次性加载多个风格 `.xjp`，点击顶部版本标签即可**保持当前画面页码与中英文状态秒切对比**，切版本时自动快照保留各自未导出修改。
  - **画布内直接新增/删除原生控件**：通过 `twp_session_add_controls` / `twp_session_delete_controls` 支持直接添加 7 类原生真控件（文本/卡片/数值显示/数值输入/位按钮/指示灯/跳转键）与 `Delete` 键安全删除。
  - **多风格引擎 + 一键生成 5 套对比版本**：`HmiThemeProfile` 内置 5 套跨工程通用风格（`nordic-scada-teal` 北欧青绿极简白、`cyber-dark-cockpit` 深空暗夜智控舱、`siemens-precision-steel` 德系精工冷钢、`apple-porcelain-light` 极简瓷白轻奢风、`obsidian-gold-luxury` 黑曜熔金旗舰风）+ 程序化 W100 工程底图 + 顶部 PLC 实绑三联运行状态灯带 + 真双语状态同步 `● 中文 / ● EN` 胶囊；双击独立 `XinjeHmiStudio.exe` 自动恢复上次多版本工作区。
  - **零 VS 依赖编译**：`scripts/build-workers.ps1` 已同时支持 VS 2022 `csc.exe` 与 `.NET 8+ SDK` Roslyn `csc.dll`，并自动通过注册表探测 `D:\xinjie\TouchWin Pro`。
- **v4 重大增强（多选批量排版 · 新增控件修复 · 原生报警 CSV 双语导入，2026-12-26）**：
  - **修复 `+ 新增控件` 落盘 Bug**：根治 `HandleSessionAddControls` 中 Newtonsoft.Json 重复赋值 `sjo["shapes"] = shapes` 导致数组被克隆分离的隐蔽缺陷，9 类原生控件（含新增的 `AlarmDisplay` 实时报警表、`AlarmHistory` 历史报警表）实测 `9/9` 写入与往返重开 0 错。
  - **修复顶部「多版本对比栏」横拉条遮挡**：加高对比栏至 `56px` + 智能短名（如 `风格A·北欧青绿`）+ 完整路径悬停提示，彻底不再遮挡按钮。
  - **多选 + 批量属性 + 一键排版/自适应**：画布支持空白处拖框 / `Shift+拖框` / `Ctrl+点击` / `Ctrl+A` 多选与整体拖拽微调；右侧属性栏支持单选/多选批量改**字体类型、字号、`A-/A+`、文字色、填充色、边框色、对齐**及单选直改 PLC 地址；画布上方新增一键工具条（左/横中/右/顶/纵中/底对齐、横/纵等间距、同宽/同高、**框适配字**、**字适配框**）。
  - **原生报警管理与 CSV 批量双语导入**：新增 `twp_list_alarms` / `twp_import_alarms` / `twp_session_list_alarms` / `twp_session_import_alarms` 与 Studio 右侧「报警导入」页签，一键导出 Excel 标准 CSV 模板、一键导入报警并自动写入 `PagesGroup\Pages` + 同步绑定 `StrLabelDT` 中英多语言库，经官方 `Hmi.Project.ProjectAlarmLogin` 反序列化强校验 0 错。

---

## 七、XDPPro (`.xdp`) PLC 引擎已验证能力

- 已在真实 `XD5E-60T10` 工程（103 KB，41 个内部档案条目，2 轴配置，9 轴功能块）隔离副本上全链路实测通过：
  - `xdp_compile_project`（改前）→ `xdp_set_comments` → 无损归档校验（41→41 条目、轴配置 2→2、IO 1→1、轴 FB 9→9 零丢失）→ `xdp_compile_project`（改后：`ok: true`、`gvtRuleErrors: []`、`ladderCheck: "OK"`、`zeroGuiVerified: true`）。

---

## 八、新电脑环境搭建与一键命令

在新电脑安装好 **TouchWin Pro**（如 `D:\TouchWin Pro`）和/或 **XDPPro**（如 `D:\Xinje\XDPPro`）后，在 `XINJIE-super-skill` 根目录执行：

```powershell
# 1. 一键检测环境、构建所有引擎与 Studio、生成 MCP 配置与桌面快捷方式
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\install.ps1 -CreateDesktopShortcut

# 2. 日常修改 C# 源码后快速重编（仅需 .NET Framework 4.8，无需安装额外 SDK）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-workers.ps1

# 3. 自动化回归自检（验证常驻会话、公共底层读取、实时编辑与官方 DLL 校验 0 错）
.\publish\studio\XinjeHmiStudio.exe --self-test "<你的测试工程.xjp>"
```

---

## 九、后续演进与待办路线图（按优先级）

1. **`XinjeHmiStudio.exe` 编辑能力增强**（根据用户上手实测反馈推进）：
   - 画布内直接「新增控件」向导（调用 `twp_add_controls`：文本、卡片、数值框、按钮、指示灯、跳转键、语言键）与「删除/复制粘贴控件」。
   - 多选控件（框选 / `Shift+点击`）+ 顶部一键对齐/等距分布工具栏（左对齐、居中、等宽、等间距）。
   - 最近打开工程列表 + 控件层级调整（置顶/置底）+ 自定义网格吸附步长（1px / 2px / 5px / 10px）。
   - 实时预览内直接显示/切换按钮按下态（OFF / ON 预览开关）。
2. **可复用行业 SCADA 模板库**：
   - 将多工位转盘机、码垛、冲压、水处理等经典排版沉淀为 `twp_batch_optimize` / Studio 一键套用模板。
3. **经典 TouchWin (`.txp`) 引擎对齐升级**：
   - 为 `src/XinjeTouchWin.McpServer/` 补齐 SHA-256 守卫、离线 PNG 预览与文本截断审计，与 TS5 引擎能力拉齐。
4. **公开发布开源 & Antigravity 插件封装**：
   - 最终脱敏扫描（0 客户名 / 0 私有工程 / 0 官方 DLL）→ 整理干净 Git 提交并推送 GitHub。
   - 按需打包为 Antigravity 可开关本地插件（按 `plugin` skill 规范放置于 `~/.gemini/config/plugins/xinje-super-skill/`）。
