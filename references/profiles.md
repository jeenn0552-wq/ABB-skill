# 练习模板与改题

两题共用一台 IRB 1200-5/0.9 Type B 和 T_ROB1。长度参数为整数毫米。生成后检查 plan.json 的 start、goals、expected、swapped。顺序的第 i 个数字是**第 i 件的目标位**，源位仍按 1、2、3、4 拾取。换序试验把首个数字移到末尾。生成器限制参数范围，但每组新参数仍须重新验证可达性和运动。

| 项目 | rim3 轮毂 | pallet2x2 托盘 |
|---|---|---|
| 默认顺序 | 123 | 1234 |
| 间距 | --pitch 180，范围 150–195 | --pitch-x 和 --pitch-y 各 120，范围 100–140 |
| 抬升 | --lift 120，范围 60–200 | --lift 100，范围 60–160 |
| 末端 | tGrip 内撑，TCP Z 固定 145，质量 0.65 kg | tVac 吸盘，--tcp-z 120，范围 90–160，质量 0.55 kg |
| 程序模块 | RimPractice | PalletPractice |
| 虚拟控制器 | RimLab | PalletVac |

## 三轮毂

默认三个中心 (250,−390,185)、(430,−390,185)、(610,−390,185)。改变间距时以中间位为中心。上部敞开。上料点 (545,180,185)。分拣终点 X=805、Z=185，Y 分别为 390、600、810。TCP 距轮毂中心小于 3 mm 且朝下分量小于 −0.998 才能抓取。上料释放窗口小于 7 mm。

- DO 为 doGrip、doConveyor、doSort1 至 doSort3、doResetCell。DI 为 diGripOpen、diGripClose、diGripOK、diSensor1 至 diSensor3、diReady、diSorted。
- 首题只取第一件并放上输送带。doGrip=1 内撑张开，diGripOpen 表示张开到位，diGripOK 才表示持件。回缩检查 diGripClose。等 diReady、传感器、推杆返回 diSorted，完成后复位推出命令。进阶题改变目标道口。
- 工件与输送、推杆按照模拟逻辑运动，diSorted 表示本次推出完成。验收还会检查三件各自的目标位。

## 双托盘

wobjSrc 与 wobjDst 原点分别为 (340,−420,120) 和 (340,160,120)，坐标轴与世界平行。每盘 260×260，物料顶面相对 Z=40。每盘按 X 先增、再换 Y 行编号。首格相对 X/Y 为 (260−相应间距)/2。选择正确的 \WObj，避免把世界坐标再叠加工件坐标。

- DO 为 doVac、doResetCell。DI 为 diVacOn、diVacOff、diVacOK、diAllPlaced。吸盘触发时 TCP 与目标距离小于 4 mm 且朝下分量小于 −0.995 才能吸取。释放时平面和高度误差均小于 8 mm 且格位空闲才吸附到格心。
- 首题从第一格搬一件。diVacOn 表示真空建立，diVacOK 表示吸到工件。放下后等 diVacOff。进阶题用行列计算和映射表搬四件。diAllPlaced 不能证明工件编号正确。
- 可用 --order 4321 --lift 60 --tcp-z 130 出逆序题。检查生成的工具声明、吸盘几何、逻辑 TCP 和目标位，不能只修改 RAPID 常数。

## 扩展和教学

main 先调 InitCell 再进入 StudentTask。讲解时按 MoveAbsJ 回已验证关节位、MoveJ 到接近位、MoveL 直线进退、Offs 计算格位、fine 到位、Set/Reset 发命令、WaitDI 配合 MaxTime 和 TimeFlag、FOR 与 TEST 分支逐步拆解。超时演示见参考版取件过程，练习版保留空任务。

变更题型从 profiles 下复制出新目录，同步维护 Practice、Demo、模型、组件和 EIO。修改 scripts/prepare.py 的几何与顺序、编译分支、core/Assembly608.cs 的工具和碰撞组、Trace608.cs 的采样判据、审包器与回归。不可直接把非轮毂题全部当托盘。两种模板模拟的是触发条件、跟随和落位，不模拟真实负载、气路和接触力学。

## 改造联动对照表

| 想改什么 | 必须一起改 | 验收重点 |
|---|---|---|
| 机器人型号或臂展 | 库、RobotWare 模板、型号检查、工具安装、jHome、点位和 robconf | 重求接近点与取放点，试跑正常路径和抓空退让路径 |
| 夹具或 TCP | 工具模型、法兰、tooldata、负载重心、组件抓取窗口、EIO 与反馈 | 姿态、抬升跟随、空抓、释放到位、回 Home |
| 2×2 改成 3×3 | 生成器计数、工件坐标、阵列、几何、复位、占位检测、循环、映射和取证 | 每件唯一目标，核对边角格、换序、重复落位与时间上限 |
| 仓位、支承高度或输送道 | 几何、基准、模型复位点、交接窗口、传感器、行程、碰撞组 | 实际终点、信号时序与采样检查 |
| 新题型或参考过程改名 | PROFILES、编译分支、RAPID、EIO、验收与回归，更新 forbidden_procs 后重生成 plan.json | 在 HOME 另放答案，确认练习包审查拦截，同时核对跨题型例程 |
