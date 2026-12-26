# HMI 设计、配色、多语言与无损优化手册（TS 系列 `.xjp` & TG/TD `.txp`）

## 1. TS 系列（TouchWin Pro `.xjp`）核心几何与渲染规则

- **画布坐标系**：每个 `PageScreens/<WinId>` 的 `pageConfig.cfg` 定义了可视屏尺寸（如 `CtxWidth: 1024, CtxHeight: 600`）与画布原点偏移（`CtxLocation: "300, 300"`）。
  - 控件原始坐标 `(X, Y)` 是相对大画布的；
  - 屏幕实际可见坐标为 `sx = X - CtxX`, `sy = Y - CtxY`，有效范围 `0 <= sx`, `0 <= sy`, `sx + w <= CtxWidth`, `sy + h <= CtxHeight`。
  - `twp_inspect_screen` / `twp_edit_controls` / `twp_add_controls` 统一使用屏幕相对坐标 `(sx, sy, w, h)`，并在写回 JSON 时原子同步 `X, Y, Width, Height, Position, Size, OutRectX, OutRectY, OutRectW, OutRectH` 八个字段。
- **防左移约束（Anti-Shift Rule）**：
  - 修复原工程右边界溢出时，**严禁将容器或右缘控件整体左移**（否则会挤入左侧公共导航栏）；必须保持原 `sx` 不动，仅修剪宽度 `w = 1018 - sx`。
- **真实对齐枚举（`Hmi.Project.Enums.Alignments`）**：
  - `0 = Middle_Center`（居中），`4 = Middle_Left`（左对齐，工具支持 `"left"`），`8 = Middle_Right`（右对齐，工具支持 `"right"`）。
  - 注意：`1` 是 `Top_Center` 而非左对齐，切勿误用。
- **颜色编码**：Win32 `COLORREF`（`0x00BBGGRR`），工具输入统一支持 `#RRGGBB`。
- **公共层与选择性引用（`UsedCtrls`）**：
  - `UsedBtmWinIds` / `UsedTopWinIds` 引用整页公共底板/顶板；
  - `UsedCtrls`（例如 `{"100": ["FB0", "FB1"]}`）仅引用目标窗口中**指定 `CtrlName` 的个别控件**。

## 2. 原生中英双语（`zh-CN` / `en-US`）机制

- **静态文本控件（`StaticStringControl`）**：绑定到 `ContextGroup\Context` 的 `DataTables.StrLabelDT`（表 `TableId=0`，16 槽位 `Langs[0]=中文, Langs[1]=English`），控件写入 `TableNo=0, RowNo=<rowId>`。
- **多态控件（`KeypadControl` / `PilotLampCommonControl` / `FunctionKeyControl`）**：绑定到 `DataTables.StrStatusDT`（按 `Id` 引用，每个状态维护 16 槽位多语言数组），控件写入 `Id=<itemId>, LabelName=<tag>`。
- **分语言自适应字号（`MutiStyles`）**：每个双语控件均生成 8 槽位 `MutiStyles`，`MutiStyles[0]` 使用中文 `微软雅黑`，`MutiStyles[1]` 使用英文 `Segoe UI` 并基于 Windows `Graphics.MeasureString` 自动缩放字号，确保中英文均无裁切。
- **在线语言切换键（`language_switch`）**：使用原生 `FunctionKeyControl` + `SetDataKeyFunc`（`Opt=0`）向系统寄存器 `PFW260`（`DevId=0, RegType=5, Addr=260`）写入 `0`（中文）或 `1`（English）。
- **双语离线预览与审计**：`twp_render_preview` 支持 `previewLang: 0`（中文）与 `previewLang: 1`（英文），修改后必须同时检查中英文两张 1:1 截图。

## 3. 工业级审美与原生矢量皮肤准则（100% 真控件、非贴图）

- **严禁整页贴图**：所有按钮、指示灯、数值框、分组卡片、标题都必须用原生控件，并通过 `ValidateShapesAgainstVendorTypes` 真类型反序列化（`vendorSchemaErrors == 0`）后才允许落盘。
- **原生纯扁平矢量皮肤（`SvgProjectResourceItem` + `Resource\OriginalFiles\<sha1>.xof`）**：
  - 按钮/功能键：`Resource\Pic\Button\Flat\button_27_a.svg` / `button_27_b.svg`（现代圆角纯扁平，无过时高光渐变）
  - 指示灯/语言切换胶囊：`Resource\Pic\Button\Flat\button_33_a.svg` / `button_33_b.svg`
  - 数值框：`Resource\Pic\Data\data_11.svg`（支持 `FillLayer` 底色 + `GridLayer` 细边框）
- **推荐现代工业建筑感配色（Architectural Slate）**：
  - 画布底色：`#F1F5F9`（柔和浅石板灰）
  - 顶栏/底栏：`#0F172A`（深碳海蓝）配 `3px` 钴蓝装饰线 `#3B82F6`
  - 内容卡片：`#FFFFFF` + `1px` 细边 `#E2E8F0` + `10px` 圆角 + `4px` 左侧/顶部色带强调
  - 语义操作色（克制高对比）：启动/运行 `#059669`（翡翠绿）、停止/清零 `#E11D48`（警示玫红）、复位/辅助 `#334155`（石板深灰）、主操作/当前页 `#2563EB`（工业钴蓝）

## 4. TouchWin 老平台（TG/TD/TM/TH `.txp`）要点

- 物理 `TD` 系列（`TD465/765/865/10`）自动映射至 `TG60` 模板；
- 切勿保留空白模板默认的 `x_net` 驱动，按现场接线显式配置 `xinje_xd`（串口）或 `xinje_xd_modbustcp`（以太网）；
- 中文输入使用 `string_input` + `allowChinese: true` 并保证字对齐 `wordLength`；
- 交付前必须通过 `tw_verify_project`（`checksumsValid: true`, `roundTripMismatches: 0`）。

---

## TS5（TouchWin Pro `.xjp`）实战打磨与避坑手册（开源沉淀）

以下全部来自真实多工位工业项目从零打磨到真机 `Hmi.exe` L3 验收总结出的硬核规则，已在 `xinje-touchwinpro-mcp` 底层引擎固化：

### 1. 官方类型三重强校验（杜绝打开变白屏 / 控件丢失）
- TouchWin Pro 读取画面 `PageScreens/<id>` 时，只要外层 `HMIWindow_V2` 或任意 1 个控件字段类型不符，`ArrayConvertrer` 会静默吞异常并丢弃整页 `shapes`（不弹窗，直接打开空白）。
- **必须同时满足三层校验**：
  1. **外层页面对象校验**：`WinColor` 必须是 **Win32 整数**（如 `16381425`），`pageConfig.cfg.CtxBgColor` 才是 `"R, G, B"` 字符串；保存前用 `Hmi.Project.HMIWindow_V2` 整页反序列化并核对 `shapes.Count`。
  2. **逐控件属性校验**：逐个用 `Hmi.Units.Component.*Unit` 真类型反序列化（`vendorSchemaErrors == 0`）。
  3. **多语言上下文校验**：`ContextGroup\Context` 采用 `TypeNameHandling.All`（`$type` + `$values` 包装集合），读写 `StrLabelDT` / `StrStatusDT` 必须解包/保留 `$values` 并用 `StringLabelDT` / `StringStatusDT` 校验，**严禁用普通 `JArray` 覆盖**，否则未编辑页面的原有词条会全部丢失。

### 2. 原生中英双语零丢字 & 切换不拉伸不偏移（`PFW260` + `IsFontFixed`）
- **零丢字兜底**：启用双语后，全工程所有文字控件与 `StrLabelDT`/`StrStatusDT` 行必须确保 `Langs[1]` 永不为 `""`（无译文时自动回退复制 `Langs[0]`，通过 `twp_audit_texts` 确认 `blankRiskEn == 0`）。
- **防拉伸/防偏移机制**：TouchWin Pro 切换语言时会调用 `CacuMinSize`，若某一语言槽文本过长（尤其是老工程残留的 `Langs[2..15]` 第三语言长句）或 `IsFontFixed == false`，控件会被永久拉宽覆盖相邻数值框。
  - **解法**：`Fonts.IsFontFixed = true`、`Fonts.AutoSize = false`、重置 `MinSize = "24, 18"`、为按钮预留 `24px` 水平内边距做 GDI+ 字号自适应，并在双语模式下清空未使用的 `Langs[2..15]`（`clearExtraLanguages: true`）。
- **双态导航键文字同步**：所有 `FunctionKeyControl`（跳转/功能键）的 State 0（常态）与 State 1（按下态）必须写入完全一致的中英文文本，防止老工程复制按钮残留“按下串字”。
- **实时切换键**：通过 `FunctionKeyControl` + `SetDataKeyFunc` 向系统寄存器 `PFW260` 写 `0`（中文）/ `1`（英文）。

### 3. 立体质感、按压手感与视觉层级规范
- **立体按压感按钮（Tactile 3D）**：使用内置矢量对 `Resource\Pic\Button\Flat\button_18_a.svg`（微微凸起+柔和投影）与 `button_18_b.svg`（按下内凹阴影），配合高对比常态→深按压配色（如 `#2563EB -> #1E3A8A`、`#0D9488 -> #115E59`、`#D97706 -> #92400E`、`#DC2626 -> #7F1D1D`）。
- **立体圆角凹槽数值框**：使用 `Resource\Pic\Data\data_17.svg`（支持 `color1` 填充 + `color2` 边框）。可编辑输入框采用纯白 `#FFFFFF` + 亮蓝框 `#60A5FA`，只读显示框采用淡灰 `#F8FAFC` + 浅灰框 `#CBD5E1`，字号自适应上限 `13pt` 留出舒适内边距。
- **3D 圆形工位指示灯**：首页整机工位指示灯采用 `Resource\Pic\Button\Flat\button_25_a/b.svg`（`28x28` 紧凑圆灯），严格对齐到 3D 整机图的对应工位坐标。
- **双层当前页高亮（无需 PLC 脚本）**：
  - 顶部工位标签栏：根据每个 `FunctionKeyControl` 的 `jumpWinNo == winId` 自动将当前页高亮为亮钴蓝 `#2563EB`，其余同级工位保持深灰 `#334155`。
  - 左侧主菜单栏：在各页面对应的主导航位置叠加亮钴蓝 `#2563EB` 激活按钮 + `4px` 青色发光竖条 `#38BDF8`，清晰提示当前所在板块。

### 4. 原生背景图与 3D 立体动图嵌入规范（`GGifPicControl` + `.xof`）
- 图片资源须同时写入 `Resource\ProjectFilesImage\<filename>` 与 `Resource\OriginalFiles\<sha1>.xof`（Base64 包装 `OriginalFile`）。
- `GifConfig.PicFormat` 精确枚举：`GIF = 0`、`PNG = 1`、`BMP = 2`、`SVG = 3`、`JPG = 4`。
- **共享底图与首页主视觉避让**：全工程共享底图替换公共层 `W100` 的 `G0`；若在首页 `W1` 额外叠加专属底图，须裁切并放置在右侧内容区 `(sx=180, sy=100, w=844, h=500)`，严禁覆盖 `W100` 左侧导航按钮。
- **3D 立体旋转动图**：多帧 GIF89a 需包含 `NETSCAPE2.0` 无限循环扩展块与每帧 `GCE` 延迟（如 `150ms`），嵌入 `GGifPicControl` 时置 `PicFormat = 0`、`UseCycle = true`、`Frequency = 160.0`。

### 5. 防左移与透明边框保护红线
- 修复右边越界时**严禁把 `sx` 往左推**（防止侵入左侧导航栏），只能原地收窄 `w`。
- 优化 `GRectangleControl` 卡片时，若原控件 `Fill.UseFillin == false`（纯透明边框框线），**必须保持透明**，严禁强行填充白色导致遮挡 Z 序更低的控件（如多列 I/O 监控页）。
- 共享深色左侧栏的页面仅在“左侧仅含 1~2 个顶部标题标签且无多行表单”时判为深底白字，避免误将全屏表单页第一列文字涂白。

---

## 9. 语义字号阶梯与中英文同步排版规范（v8 经验沉淀）

旧工程常见问题是“同一画面里有的字 9pt、有的字 20pt，切英文后要么换行裁切、要么缩成蚂蚁字”。`twp_batch_optimize` 已将以下规则固化为可复用引擎能力：

### 9.1 工业语义字号阶梯（禁止继承旧工程混乱字号）
| 控件角色 | 中文目标字号（`微软雅黑`） | 英文目标字号（`Segoe UI`） | 说明 |
| --- | --- | --- | --- |
| 顶部深色页眉 / 左侧标题 | `13.5–14.0pt`（下限 `10.5pt`） | `11.5–12.5pt`（下限 `9.5pt`） | 单行居中或左对齐，不折字 |
| 卡片分区标题（如“速度设定/延时设定/齿轮比”） | `13.5pt`（下限 `11.0pt`） | `11.5pt`（下限 `9.5pt`） | 必须略大于正文标签，建立清晰层级 |
| 正文参数标签 | `12.0pt`（下限 `9.5pt`） | `10.5pt`（下限 `8.5pt`） | 彻底消除 18pt–20pt 巨型标签与 9pt 小字混排 |
| 高密度 I/O 监控列表（`^[XYM]\d+-`） | `10.0–11.0pt`（全列统一） | `9.5pt`（全列统一） | 四列 44 行保持完全一致的行高与字重 |
| 单位后缀（`mm`/`MM`/`RPM`/`s`/`个`） | `10.5pt` | `9.5pt` | 若文本框宽度 `<34px` 自动扩宽，严防 `MM` 竖排折行成 `M\nM` |
| 数值显示/输入框（`DigitalControl`） | `12.5pt`（窄框最低 `10.0pt`） | `12.5pt` | 全工程统一数字字重 |
| 按钮与指示灯 | 左侧导航 `14pt` / 顶部 Tab `12.5pt` / 动作按钮 `12pt` / 圆形工位灯 `10pt` | 对应减 `1.5pt`（圆形数字灯保持 `10pt`） | 按钮保留 SVG 内边距锁死防拉宽 |

### 9.2 中英文内边距分离（解决英文标签过小问题）
- **按钮与指示灯**（带圆角 SVG 边框）在计算英文适配字号时必须预留 `20px` 横向边距 + `IsFontFixed=true` + `AutoSize=false`，防止 TouchWin Pro 的 `CacuMinSize` 在切换语言时永久拉宽按钮。
- **纯静态文本标签**（`StaticStringControl`）没有 SVG 圆角边框，仅需预留 `6px` 横向边距；切勿套用按钮的 `24px` 边距，否则英文标签会被过度压缩。

### 9.3 多工位主机等轴测 3D 状态灯标定方法
- 若设备有 $N$ 个物理工位（如 12 工位转盘机），主页工位状态灯数量必须与物理工位一一对应（如 12 枚圆形 3D 状态灯 `1–12`），按等轴测椭圆公式 $(x, y) = (c_x + r_x \cos\theta_i,\; c_y + r_y \sin\theta_i)$（$\theta_i = \theta_0 + i \cdot 360^\circ/N$）先在 3D 动图第 0 帧生成标定叠加图人工核对落点，再写入控件坐标，并附中英文图例说明。

### 9.4 `UsedCtrls` 反向引用辨析（离线预览防误叠加）
- TouchWin Pro 画面 JSON 中的 `UsedBtmWinIds` / `UsedTopWinIds` 才是真实公共底图/顶图图层；`UsedCtrls` 记录的是**其它画面跳转到本画面的按钮反向引用**，离线渲染器不得将 `UsedCtrls` 叠加绘制到本画面上。

### 9.5 数值输入框（`DigitalControl`）`AutoSize=true` 字体失控陷阱（v9 实机排坑）
- 旧工程中很多数值输入框默认带有 `TextStyle.Fonts.AutoSize = true` 且 `MaxSize = 300.0`、`IsFontFixed = false`。
- 若只修改 `Fonts.Size = 11.5`，TouchWin Pro 实机会**完全忽略 `Size`**，把 `0000.00` 强行撑满整个输入框高度（约 `28pt`）导致数字压出 3D 边框！
- **铁律**：凡是修改任何控件字号（尤其是没有 `Txt` 的 `DigitalControl`），必须同时强制写入 `AutoSize = false`、`IsFontFixed = true`、`MaxSize = fontSize`，且在缩放 `DigitalControl` 尺寸时同步更新 `Key.Item.Width/Height/ImageConfig.Size`（现已固化到 `ApplyFontAndColorPatch` 与 `HandleEditControls` 中）。

---

## 10. 现代极简工控 SCADA 风格与密度自适应规范（v10 经验沉淀）

参考现代极简工业 SCADA（建筑级哑光卡片 + 竖向色条标题 + 无塑料高光控件）总结出 4 条核心落地准则：

1. **优先选用 TouchWin Pro 原生无高光哑光 SVG 皮肤（拒绝 2008 塑料感与胶囊压扁变形）**：
   - 通用按钮与指示灯：`Resource\Pic\Button\Flat\button_34_a.svg`（哑光圆角 + 细内白边）/`button_34_b.svg`（按压深色内收态），任何宽高比均不变形；严禁在大尺寸高按钮上使用大圆角胶囊 `button_33`（缩放后易压扁截断）。
   - 数值显示/输入框：`Resource\Pic\Data\data_11.svg`（纯净细边浅灰/青绿描边白底），彻底告别 `data_17.svg` 的粗黑厚边框。
   - 圆形工位灯：`Resource\Pic\Button\Flat\button_25_a/b.svg`。
2. **缩放按钮/指示灯必须同步 SVG 尺寸元数据**：
   - `twp_edit_controls` 修改 `KeypadControl` / `FunctionKeyControl` / `PilotLampCommonControl` 宽高时，必须同步更新 `Keys[i]` 与 `StatusKeys[i]` 中每个 `SvgProjectResourceItem` 的 `Width`、`Height`、`ImageConfig.Size`，否则实机渲染会出现底边裁切或横向拉伸变形。
3. **顶部页眉全宽实底消缝原则**：
   - 带顶部工位标签栏的页面，顶部页眉底框必须从 `x=0` 铺满到 `canvasW` 且强制 `UseFillin=true` 实底深石墨色（如 `#1E293B`）+ 底部 `3px` 青绿分割线，彻底遮盖底层公共页左侧导轨在 `x=180` 处透出的竖向接缝。
4. **空间充裕度自适应字号阶梯（Density-Adaptive Typography）**：
   - 高密度页（`>55` 控件，如 I/O 监控、8 工位打孔、复杂参数设置）：紧凑工整阶梯（中文 `10.5–12pt`、英文 `9.5–10.5pt`、数值 `11.5pt`）。
   - 低密度/充裕页（`<=36` 控件，如分段抬起页、设置总览页）：自动提升字号阶梯（中文 `14–15.5pt`、英文 `12.5–14pt`、数值 `13.5–14.5pt`），并配以编号徽章（`01`–`05`）、行分割线与右侧工艺说明卡，避免大块留白显得单调。
5. **按工艺逻辑成对分组监控与设定（Process-Logic Grouping，v11 经验沉淀）**：
   - **独立实时状态**（如单工位进给位置、空料个数）独立成组，不与报警阈值混排。
   - **实时值 vs 阈值成对建卡**：将“进给最大值 vs 丝锥防断值/进给上限值”（琥珀色上限防断卡）、“主轴最大值 vs 主轴上限值”（琥珀色）、“进给平均值/转矩平均值 vs 转矩下限值”（青绿色下限防断/空料卡）成对紧贴分组，并以只读浅灰底区分可写白底亮框，让操作员一眼完成对比判断。
   - **同类设定归队成卡**：切勿把“手动打孔速度”等速度设定散落在监控区底部；所有速度与延时参数统一收拢到“速度与延时设定”卡片，示教按钮与目标位置统一收拢到“工位位置示教”卡片。
   - **纯色矩形填充防渐变残留**：修改 `GRectangleControl` 背景色时必须同时清零 `FillStyle=0`、`FillinStyle=0`、`ColorFillinStyle=0`、`Gradient=0` 并同步 `EndColor=BackColor`，防止原工程自带的银灰水平渐变残留在深色页眉中。

---

## 11. 可复用 5 大工业主题库、顶部运行状态灯与多版本工作流（v13 沉淀）

`twp_batch_optimize` 与 `XinjeHmiStudio.exe` v3 均已内置 **5 套**跨工程通用的工业视觉主题（`HmiThemeProfile`），支持程序化 W100 底图（`generateThemeBackdrop: true`）、顶部 PLC 实绑三联运行状态灯带（`addTopStatusBar: true`）以及真双语状态感知的 `● 中文 / ● EN` 切换胶囊：

| 主题 ID | 中文名称 | 画布/顶栏/卡片色盘 | 原生矢量皮肤与边框 | 适用场景 |
| :--- | :--- | :--- | :--- | :--- |
| `nordic-scada-teal` | **风格A · 北欧青绿极简白** | `#F1F5F9` 点阵底 / `#1E293B` 顶侧栏 / `#FFFFFF` 卡片 / `#0F766E` 青绿强调 | `button_34_a/b` + `data_11` / 圆角 `10px` 1px 细边 | 精密装配、医疗洁净、明亮车间 |
| `cyber-dark-cockpit` | **风格B · 深空暗夜智控舱** | `#0B1120` 蓝图网格底 / `#020617` 炭黑栏 / `#131D31` 磨砂深蓝卡 / `#06B6D4` 电光青 | `button_34_a/b` + 深底荧光 `data_11` / 圆角 `10px` + HUD 角标 | 展厅演示、夜班防眩光、科技感整线 |
| `siemens-precision-steel` | **风格C · 德系精工冷钢** | `#DCE3EC` 毫米网格底 / `#0F2942` 海军蓝栏 / `#F8FAFC` 冷钢卡 / `#EA580C` 安全橙 | 立体微凸 `button_18_a/b` + 凹槽 `data_17` / 微方角 `4px` 2px 钢边 | 机加工、重工机床、CNC/攻牙转盘 |
| `apple-porcelain-light` | **风格D · 极简瓷白轻奢风** | `#F8FAFC` 瓷白柔底 / `#FFFFFF` 纯白顶栏 / `#EFF3F8` 柔雾侧栏 / `#2563EB` 苹果蓝 | `button_34_a/b` + `data_11` / 大圆角 `12px` 1px 柔边（全亮色通透） | 极简高雅仪器、无视觉压迫感操作 |
| `obsidian-gold-luxury` | **风格E · 黑曜熔金旗舰风** | `#111216` 黑曜暖炭底 / `#090A0D` 哑光黑栏 / `#1A1C23` 黑曜卡 / `#D97706` 香槟熔金 | 立体金属 `button_18_a/b` + 暖金边 `data_11` / 圆角 `8px` + 金色角饰 | 高端装备旗舰机、新能源/汽车展厅 |

- **多版本对比 + 零 Token 微调闭环**：直接双击桌面独立程序 **`XinjeHmiStudio.exe` v4**（自动恢复上次多版本对比工作区，无需 `.cmd`），即可在顶部「多版本对比栏」同页秒切对比、**拉框 / `Ctrl+点击` 多选批量改字体类型/字号/颜色、一键对齐/等距/同宽同高/框适配字/字适配框**、直接新增 9 类原生控件（含实时/历史报警表）、改写 PLC 地址、**一键 CSV 批量导入报警并自动同步双语多语言库**，由 `Ctrl+S` 原生打包导出 `.xjp`。
- **功能区间/参数说明规范**：无论优化旧工程还是新建模板，每个参数卡片/功能区上方都应配备简明双语功能说明条（旧工程缺漏时结合 PLC 注释主动补齐），帮助现场操作员零门槛理解参数含义。
- **原生报警表与实时报警控件（`AlarmDisPlayControl` + `PagesGroup\Pages`）**：
  - 画面中的 `AlarmDisPlayControl` 负责显示规则：`AlarmMode`（0=实时/1=历史）、`GroupScopeFrom..To`（显示组范围 0~254）、`AlarmStyles[0..7]`（8 级触发/确认/恢复颜色与闪烁）、`TitleStringStyle`/`ListTitleStyle`/`ListStringStyle`。
  - 工程级报警词条存于 `PagesGroup\Pages -> Pages.GlobalWindow.AlarmLogin.AlarmConfigProperty.ConfigInfoLst`，其 `Res` 与 `AlarmLevelReses` 均支持直接绑定 `ContextGroup\Context -> StrLabelDT`（`TableNo=0, RowNo=n`），实现切换英文时报警内容自动变英文。
