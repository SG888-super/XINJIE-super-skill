# PLC/HMI 联动合同与分层验收规范

## 1. XDPPro 跨版本自适应机制（`XdpSymbolResolver`）

- 信捷 `XDPPro.exe` 使用 `.NET Reactor` 混淆，不同小版本（如 `3.8.0a`、`3.8.1a`、`3.8.2`、`3.8.2a`）的随机混淆类名与方法名每次构建都会改变。
- `XinjeXdp.Worker` 通过 `XdpSymbolResolver.cs` 在运行时按公开锚点（`GetModelModule`、`GetIECPOUCore`、`IModelCore`、`IIECPOUCore`、`OpenPrj`/`SaveAs`、`LadNode`、`PLCInfoStruct`、`PLCData`、`IsRemoveComment` 等）与方法签名/局部变量特征动态定位全部反射目标。
- 实机已验证覆盖：`3.8.0a_20250430`、`3.8.1a_20260422`、`3.8.2_20261106`、`3.8.2a_20261218` 四个版本均无硬编码符号通过解析；`xdp_doctor` 回执中的 `symbolBindingMode: "dynamic_structural_resolved"` 与 `resolvedSymbols` 记录本次实际绑定结果。

## 2. PLC 与 HMI 数据对齐与编码红线

- **16 位字对齐（C 结构体共享给 HMI）**：
  - XDPPro C 中 `BOOL` 占 1 字节，`STRING(N)` 占 `N+1` 字节；凡暴露给 HMI 的结构体字段，用 `INT` 替代 `BOOL`、用奇数长度 `STRING(21)`/`STRING(25)`，保证每个成员落在偶数 16 位字偏移（`D[k]`/`HD[k]`）。
- **GBK 中文编码**：在 C POU 中输出到触摸屏显示的中文优先使用显式 GBK 转义字节，避免受宿主系统代码页影响。
- **定时器语法**：XD/XDH `TMR` 为 3 操作数（如 `TMR T0 K50 K100`）；启保停推荐上升沿脉冲（`LDP`/`ORP`）防复位后立即重触发。
- **PLC↔HMI 交叉核对**：使用 `twp_cross_check_plc` 核对 `.xjp` 全部非本地寄存器与 `.xdp` 全局变量/注释/梯形图的对应关系；未命中项必须人工核实是否为间接寻址、功能块库内部变量或废弃死绑定。

## 3. 分层验收矩阵（每次交付必须如实填报）

| 验收层级 | PLC (`.xdp`) 判定标准 | TS HMI (`.xjp`) 判定标准 | TG/TD HMI (`.txp`) 判定标准 |
| :--- | :--- | :--- | :--- |
| **L1 结构/往返校验** | `xdp_inspect_project` 无异常，未动模块（轴库/IO/配置）保留 | `roundTripVerified: true` + `sourceSha256`/`outputSha256` 记录 | `tw_verify_project` 三层校验和 + 往返 0 差异 |
| **L2 静态/视觉检查** | `xdp_compile_project` `ok: true`、`ladderCheck: "OK"`、ARM GCC 通过 | `twp_audit_layout` `errors: 0` + `twp_render_preview` 1:1 PNG 目视确认 | 控件边界/分辨率/寄存器映射人工核对 |
| **L3 原厂软件打开重存** | `XDPPro.exe` 打开、冷编译、保存重开无弹窗 | `Hmi.exe`（TouchWin Pro）打开、编译、保存重开无报错 | `TWinEx.exe` 打开进入首画面无弹窗 |
| **L4 本机模拟** | 离线仿真逻辑验证 | TouchWin Pro 离线/在线模拟验证 | TouchWin 模拟验证 |
| **L5 实体硬件联调** | 实机下载运行与 IO/伺服安全验收 | 实体 TS 屏下载 + PLC 实机通讯验收 | 实体 TG/TD 屏下载 + PLC 通讯验收 |

> **铁律**：未实际执行的层级必须明确写 `pending / 未执行`，禁止用 L1/L2 通过冒充 L3~L5 已验收。

## 4. 开源与客户工程脱敏红线

- 绝不修改客户原工程目录中的原文件，所有测试仅在独立副本中进行；
- 绝不向仓库提交任何客户真实工程（`.xdp`/`.xjp`/`.txp`）、工艺参数、公司名称或厂商闭源二进制（`.dll`/`.exe`）；仓库仅保留脱敏最小样例与源码。
