# abb-practice-station（V2.1.1）

用于 **ABB RobotStudio 6.08** 与 **IRC5 虚拟控制器**的离线练习站 Skill。可自动生成、编译、运行、验收并打包 `.rspag` 教学练习包，支持学生练习版与参考答案版分离、解包后多阶段仿真验收、阻塞弹窗检测与提醒。

> 完整执行规范见 [SKILL.md](SKILL.md)。

## 核心功能

- **双内置题型**：
  - `rim3`：IRB 1200-5/0.9 Type B + 三指内撑 + 三位轮毂架 + 输送带与三路分拣道。
  - `pallet2x2`：IRB 1200-5/0.9 Type B + 真空吸盘 + 2×2 双托盘工件坐标系搬运。
- **练习版 / 参考版分离**：自动生成 `*_Practice.rspag`（仅保留复位逻辑与空白 `StudentTask`）和 `*_Demo.rspag`（完整参考程序），防止答案混入学生包。
- **参数化改题**：支持自定义目标顺序、间距、抬升高度与吸盘 TCP Z（在内置安全范围内校验）。
- **解包仿真验收**：在独立目录恢复两个 `.rspag`，依次验证 `Practice`（只复位）、`Demo`（全流程抓放与回 Home）、`Reorder`（映射循环左移重跑）和 `Miss`（拾取点抬高 30 mm 抓空超时退让）。
- **只读弹窗监控**：可见启动 RobotStudio，脚本只读查询窗口状态并输出 `DIALOG` / `POSSIBLE` / `STALL` / `CLOSED` / `RESUMED` 事件，**所有弹窗均由用户亲自操作**，绝不代点或修改信任设置。

## 目录结构

```text
.
├── SKILL.md                  # Skill 入口与完整工作流规范（V2.1.1）
├── agents/
│   └── openai.yaml           # Agent 展示名称、简介与默认提示词
├── core/
│   ├── Assembly608.cs        # 工具装配、碰撞组与工作站组装
│   ├── Lab608.cs             # Add-In 主流程（建站、打包、恢复与验收）
│   └── Trace608.cs           # 仿真过程信号与位置采样判据
├── profiles/
│   ├── rim3/                 # 三轮毂分拣模板（RAPID、模型、Smart 运动、EIO）
│   └── pallet2x2/            # 2×2 双托盘吸盘搬运模板
├── references/
│   ├── profiles.md           # 题目参数、信号表、坐标系与改题联动对照表
│   ├── robotstudio608.md     # RobotStudio 6.08 环境与故障排查（含 6.8 弹窗监控）
│   └── verification.md       # 审包、动态验收流程、查错与复测说明
├── scripts/
│   ├── prepare.py            # 生成练习源目录、RAPID 与 plan.json
│   ├── prepare_pallet.py     # pallet2x2 快捷入口
│   ├── compile608.ps1        # 编译本轮 Add-In 与 Smart 组件 DLL
│   ├── run608.ps1            # 启动 RobotStudio 6.08 执行构建、打包与动态验收
│   ├── monitor608.ps1        # 只读窗口/弹窗与进度监控脚本
│   ├── Windows608.cs         # Win32 窗口只读查询辅助代码
│   ├── preflight.py          # 构建产物与同源复测摘要校验
│   ├── verify.py             # 运行证据（.trace / .json / PASS.json）复核
│   ├── audit_pack.py         # .rspag 离线只读审包工具
│   └── regression.py         # 离线回归测试（全排列、负例注入与监控单测）
├── tests/
│   ├── monitor608.ps1        # 弹窗监控离线单元测试（屏幕外模拟窗口）
│   └── rim3_original.mod.in  # 旧版轮毂 Demo 兼容测试模板
└── LICENSE                   # GNU AGPLv3
```

## 运行环境要求

- **操作系统**：Windows（x64）
- **Python**：3.10+
- **ABB 软件**：RobotStudio 6.08 x64 与 RobotWare 6.08
- **编译环境**：.NET Framework 编译器及对应引用程序集
- **Shell**：PowerShell（`pwsh` 或 Windows PowerShell）

仅做静态审包（`audit_pack.py`）或离线回归（`regression.py`）不需要启动 RobotStudio 或安装 SDK。

## 快速开始

在仓库根目录（即 Skill 根目录）执行。新建的生成目录绝对路径长度不要超过 **70 个字符**，仅使用 ASCII 字母、数字、下划线、短横线或目录内点号（避免空格、中文与相对跳转；若 `$env:TEMP` 不符合可使用如 `D:\Lab\Rim.01`）。

### 1. 三轮毂分拣（`rim3`）

```powershell
$ErrorActionPreference = 'Stop'
$src = Join-Path $env:TEMP ('Lab' + [guid]::NewGuid().ToString('N').Substring(0, 8))
python -B .\scripts\prepare.py $src --profile rim3 --order 123
if ($LASTEXITCODE) { throw 'prepare failed' }
& .\scripts\compile608.ps1 -Source $src
& .\scripts\run608.ps1 -Source $src
```

### 2. 2×2 双托盘吸盘搬运（`pallet2x2`）

将生成命令替换为：

```powershell
python -B .\scripts\prepare.py $src --profile pallet2x2 --order 4321 --lift 60 --tcp-z 130
```

> 运行 `run608.ps1` 时默认可见启动 RobotStudio，请保留同一终端会话并关注 `LAB608` 输出或本轮 `monitor.jsonl`。构建期间不要切换工作站。

## 内置题型速览

| 项目 | `rim3`（三轮毂分拣） | `pallet2x2`（2×2 双托盘搬运） |
| :--- | :--- | :--- |
| 默认顺序 | `123` | `1234` |
| 间距 | `--pitch 180`（150–195 mm） | `--pitch-x` / `--pitch-y 120`（100–140 mm） |
| 抬升高度 | `--lift 120`（60–200 mm） | `--lift 100`（60–160 mm） |
| 末端工具 | `tGrip` 内撑（TCP Z 固定 145 mm，0.65 kg） | `tVac` 吸盘（`--tcp-z 120`，90–160 mm，0.55 kg） |
| 程序模块 | `RimPractice` | `PalletPractice` |
| 虚拟控制器 | `RimLab` | `PalletVac` |

顺序参数中第 `i` 位数字代表**第 `i` 件工件的目标位**（源位固定按 `1、2、3、4` 顺序拾取）。

## 审包、验收与回归测试

```powershell
# 基本结构检查
python -B .\scripts\audit_pack.py $pack

# 结合 V2 生成目录校验（Role 可选 Practice 或 Demo）
python -B .\scripts\audit_pack.py $pack --source $src --role Practice

# 仅有交付包与历史 PASS.json 时做 archive-only 哈希核对
python -B .\scripts\audit_pack.py $pack --record $record --role Practice

# 校验完整运行证据
python -B .\scripts\verify.py $job

# 同源原包复测（不修改生成源码）
& .\scripts\run608.ps1 -Source $src -VerifyFrom "$job\out"

# 离线回归测试（含 Windows 下 monitor608.ps1 单测）
python -B .\scripts\regression.py
```

更多说明（包括旧包兼容回归 `--rim-v1` / `--pallet-v1` 与故障定位）见 [references/verification.md](references/verification.md)。

## 弹窗处理与安全边界

- **禁止代点弹窗**：监控脚本仅做只读窗口检测与事件通知；所有安全或信任弹窗由用户自行判断与操作，请勿勾选永久信任或修改系统验证设置。
- **仅限离线虚拟控制器**：禁止向真实控制器写入，不自动关闭用户已打开的工作站或删除旧目录。
- **仿真局限**：Smart 组件模拟触发条件、跟随与落位，不模拟真实负载动力学、气路或接触力学；碰撞检测集不包括工件间碰撞、机器人自碰撞及采样间隙。示教坐标仅适用于对应虚拟站，**迁移实机前须另做完整的工程与安全评估**。

## 参考文档

- [SKILL.md](SKILL.md)：Skill 使用规则、制作与交付清单
- [references/profiles.md](references/profiles.md)：题型参数、信号定义与改造联动表
- [references/robotstudio608.md](references/robotstudio608.md)：RobotStudio 6.08 环境配置与故障排查
- [references/verification.md](references/verification.md)：静态审包、动态验收与回归流程

## 许可证

本项目采用 [GNU Affero General Public License v3.0 (AGPLv3)](LICENSE) 开源。
