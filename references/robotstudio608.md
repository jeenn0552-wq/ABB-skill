# RobotStudio 6.08 建站笔记

记录本机 RobotStudio 6.08.01 的工程经验。版本变化时以实际安装的 SDK、接口签名和离线测试为准。

## 1. 确认环境

- 本机使用 RobotStudio 6.08.01、RobotWare 6.08.01.00。安装根目录通常为 `C:\Program Files (x86)\ABB Industrial IT\Robotics IT\RobotStudio 6.08`，64 位可执行文件和 SDK 在 Bin64，机器人模型在 ABB Library\Robots。先核对实际安装。原案例库文件 IRB1200_5_90_STD_02.rslib 对应 IRB 1200-5/0.9 Type B，不能混用 IRB 120-3/0.58 的点位。
- 本机 MCP 可用时先 rs_ping、rs_get_station，查看系统路径、ID 和状态。普通启动没有桥时检查桌面的 RobotStudio-MCP.cmd 和实际 Add-In 路径，不要因端口不通就认定软件未安装。RS 端读到全零或空数组时，用经过身份核实的本地虚拟控制器 PC SDK 或 RWS 交叉核对。RWS 前核对监听进程为 RobVC.exe、系统 ID 与当前站一致，不假设固定端口。其他站已打开时不关闭用户的工作。
- 新工作站、控制器、解包目录分开，选新建的英文短路径。之前 SystemBuilder 可以在含中文路径生成系统，但虚拟控制器启动报 systemPath contains invalid characters。最终包可以另存到用户要求的位置。
- 只需改题目或 RAPID 时，优先解包现有实例、恢复备份并使用本机编辑器，跳过重新建模。若出现同名控制器，核对的是目录和 SystemId，不能只看名称。

## 2. 新建站与虚拟系统

在 RobotStudio 用【空工作站】建立已加载图形窗口的站，确认图形窗口和活动站已初始化后导入机器人，按布局创建 IRC5 虚拟控制器。确认驱动选项、机械单元、中文语言包和 T_ROB1。加载既有布局时避免重复导入机器人。SDK 中直接 new Station() 曾触发图形未初始化异常。本机可改用以下方式，分段执行，条件成立后再继续。

```csharp
ABB.Robotics.RobotStudio.Environment.CommandBarButton
    .FromID("FileNewEmptyStation").Execute();
// Wait for Station.ActiveStation and GraphicControl.ActiveGraphicControl.
var arm = (Mechanism)GraphicComponentLibrary.Load(robotLibraryPath,true)
    .RootComponent.CopyInstance();
s.GraphicComponents.Add(arm);
// Only for an existing, newly created local virtual system.
var vc = new RsIrc5Controller(newSystemPath);
s.Irc5Controllers.Add(vc);
await vc.StartAsync(VirtualControllerRestartMode.WarmStart,new[]{arm});
```

6.08 本机创建系统时还可在 RobotStudio 进程内调用 RobotStudio.Services.Systems 的 RobotWareHelper.GetRobotWaresAsync()、TemplateSystems.GetCompatibleTemplates(rw) 和 SystemBuilderGandalf.CreateSystemFromTemplateAsync(template,newSystemPath,rw,callback)。先枚举实际版本与 Caption，按型号选 IRB 1200 5kg 0.9m。中文为 abb.robotics.robotware.languages.chinese，按语言选项标识替换，不依赖数组位置。核对生成的 system.xml 中的驱动与语言，再启动。这些内部接口跨版本可能改变，缺失时用安装管理器与界面建系统。

## 3. 加载配置和程序

在新 VC 上先加载对应的虚拟 EIO 配置、重启该虚拟系统、核对信号。已含原配置的解包站不要重复添加。再导入一份 RAPID 模块，运行 Check Program。不要在同一任务叠加两个 main。修改已存在模块前保留旧版。只在当前操作确实需要时获取相应的 mastership。

以下代码是可选的 SDK 操作片段，pc、task 必须提前确认为本次新开的虚拟控制器与 T_ROB1。C 代表 ABB.Robotics.Controllers，R 代表其 RapidDomain。涉及文件的参数均为完整路径。任务未停止、用户正在编辑或身份不匹配时停止写入。

```csharp
// First-time configuration only. Use a fresh system, never reset other signals.
using (C.Mastership.Request(pc.Configuration))
    pc.Configuration.Load(cfgPath,C.ConfigurationDomain.LoadMode.Add);
using (C.Mastership.Request(pc))
    pc.Restart();
// Wait for the VC to reconnect, then recheck identities and reacquire pc and task.
// On a fresh task without RimPractice use Add. Replace only one's own known module.
using (C.Mastership.Request(pc.Rapid)) {
    bool loaded=task.LoadModuleFromFile(modPath,R.RapidLoadMode.Add);
    var check=task.CheckProgram();
    if(!loaded || check.Errors.Count!=0)
        throw new InvalidOperationException("Inspect module, line and column");
    task.ResetProgramPointer();
}
```

若需要在 HOME 暂存文件，仅放本版本的源文件，防止打包时夹带参考答案。使用本模板时，6.08 的 SyncDataAsync 需要完整 `RimPractice/tGrip`，只传 tGrip 曾报 dataId。还要验证工具方向和负载。原版参考程序中 v180 不是本系统定义的预置速度，已改用 v200。

## 4. 生成几何、夹具和连接

V2 的入口是 scripts/prepare.py、compile608.ps1 和 run608.ps1。具体用法见 [Skill](../SKILL.md)。生成器写入一套 RAPID、模型、EIO、组件逻辑和 plan.json。编译产生临时 Add-In 与 Smart 组件 DLL。RobotStudio 进程只加载本次命令行 /addin 指定的 Lab608.rsaddin，不注册全局插件。加装 EIO 时，轮毂用 WheelIO.cfg 14 路，托盘用 VacIO.cfg 6 路。

- core/Lab608.cs 负责站与系统绑定、编程、打包、恢复、关闭。只操作预期路径、系统 ID、模型、停止状态和自动模式均符合的虚拟控制器。
- core/Assembly608.cs 在模块加载后让 UI 处理排队通知，随后用实际声明验证同步。模块作用域 API 与 DataDeclarations 核对，名称、模块、类型须唯一匹配。托盘还须核对 wobjSrc 和 wobjDst。检查工具方向、TCP、负载和基准坐标。SDK 长度以米计，RAPID 使用毫米。
- 建模前对取放及接近位算逆解并记录关节角。逆解只说明单个点存在解。配置与完整路径以解包后的运动为准。不能无条件根据四舍五入的关节角重写 robconf。
- 工具以单位变换挂法兰。虚拟控制器 DO 接组件数字输入，组件数字输出回 DI。加入活动仿真对象，检查内嵌 DLL、初始化标志和双向连接。碰撞组必须含台面。V2 两个题型分别检查 2×18、2×3 个对象组合。

## 5. Pack & Go 与独立恢复

每轮在新目录依次保存练习站、参考站。先打包 Practice，之后才装入参考模块。使用 StationServices.PackAndGo，选择 Copy 并带库、系统和备份。必须检查返回结果。关闭本轮站并等待 ClosingTask，分别解包到 restore_Practice 和 restore_Demo。不要在生成站上直接跑一遍就交付。core/Trace608.cs 与 scripts/verify.py 分别执行在线采样和独立证据校验，步骤见 [验收标准](verification.md)。

## 6. 6.08 建站与解包排错（轮毂站及 2×2 吸盘站）

范围为本机 RobotStudio 6.08.01（Stations DLL 6.8.8307.1040）与 RobotWare 6.08.01.00。区分 SDK 签名、本机日志和特定模型的处理办法。以下以工作站内 Add-In 为例。

### 6.1 中文与英文选项互斥时替换原项

本机 IRB 1200 模板默认已有 `abb.robotics.robotware.languages.english`。生成中文虚拟控制器时，按 OptionID 找到该项，把它替换为 `abb.robotics.robotware.languages.chinese`。同时添加两项会出现 Chinese 与 English 选项冲突。已是中文则无需再加，不要假定语言项永远在索引 1。若模板结构不同，先列出可选项，不要盲改其他选项。创建后核对目标系统的 system.xml 有 Chinese、没有冲突的 English，机器人驱动型号也应匹配。托盘建站日志确认了替换结果。

### 6.2 模块作用域查找与同步路径采用不同写法

已用本机 DLL 的 GetParameters() 核实 `FindDataDeclarationFromModuleScope(name, moduleName)`，先数据名，后模块名。两个参数都是字符串，反写也能编译。同步所需的 dataId 则按「模块/数据名」拼接。

```csharp
await t.SyncDataAsync("RimPractice/tGrip", SyncDirection.ToStation, logs);
var tool = t.FindDataDeclarationFromModuleScope("tGrip", "RimPractice") as RsToolData;
```

托盘站对应 `("tVac", "PalletPractice")`。出现空值先检查任务、模块、作用域、类型和同步结果，不能仅凭同名跨模块选第一项。对照 SDK 签名可用 `typeof(RsTask).GetMethod("FindDataDeclarationFromModuleScope").GetParameters()`。

### 6.3 仅在 Missing DomDocument 时做有限回退

1. 新装载模块后确认 LoadModuleFromFile 成功，Check Program 为 0 错误，释放写权限，重新确认目标 VC、T_ROB1 和模块已可读。优先同步所需的数据。
2. 若 RapidSync 确实报 `Missing DomDocument`，等编辑器就绪后用本轮与 VC 一致的模块文件执行 `await t.SynchronizeModuleFileAsync(modPath, SyncDirection.ToStation, new string[0])`，检查返回结果和日志，再按 dataId 同步并复查。限定重试次数和总等待时长。固定延时 2 秒不会证明文档就绪。其他异常保留原文并停止当前步骤。
3. 仍失败时优先使用界面从 VC 同步。只有已读回 VC 原值且声明确实缺失，才在新站补建同模块同名的 RsToolData 或 RsWorkObject。逐项核对 RobotHold、Frame、LoadData、工件用户框架和对象框架，转化 mm 与 m，并核验重开后的数据。不可用默认工具覆盖已标定结果。
4. 托盘案例的成功日志只记录了文件同步与数据同步均成功，未证明手动补建分支跑过。此路径属于故障回退。

V2.0 托盘实测中，刚加载程序便强行执行全模块同步曾报 NullReferenceException。改为先同步数据，确实遇到 Missing DomDocument 后用同版 Practice.mod 恢复，读回了 PalletPractice 下的 tVac、wobjSrc 和 wobjDst。避免在每次启动时固定执行全模块同步。

V2.1 移除了固定等待 2200 ms。每条数据最多调用 3 次 SyncDataAsync。遇到明确的 Missing DomDocument，全模块只允许从同版 Practice.mod 回退一次。调用正常返回但未见该模块的声明时，按尝试次数等 300 或 600 ms 再查。类型错误、其他同步异常、重试后仍缺失均停止。每条 SDK 消息记录 attempt、severity、id 和 JSON 参数。看到 DataCreated 后仍需检查实际值。外层运行与人工等待分开计时，超时标记失败，保留挂起的 SDK 现场。详见第 6.8 节。

### 6.4 桌面 Z = −1 mm 仅用于已定位的安装面共面接触

先按对象对定位初始碰撞，确认是否仅为基座底面与桌面在 Z = 0 共面，排除螺栓及真实穿透。托盘案例将 Table 放入碰撞集第二组，台面底面 −41 mm，厚度 40 mm，顶面为 −1 mm。支脚相应延长，安装螺栓避开基座投影，托盘工作面和机器人基坐标不变。此法引入了 1 mm 教学间隙。保留台面检测，重测初始位和全程。V1 轮毂碰撞集不含 Table，V2 轮毂站已加入台面并采用同样的 1 mm 间隙，不能据此给所有模型统一下沉桌面。要求几何精确时可拆分固定安装面与需监测的其余桌面。

### 6.5 单独 CheckProgram 也要获取 RAPID Mastership

本机解包日志在 `Task.CheckProgram()` 处记录了 `MasterRejectException C004841D / RobRapid.Build`。在已核验且停止的虚拟控制器上，单独做程序检查也按第 3 节申请权限，检查结束即释放。仅检查时不必重载模块或重置程序指针。

```csharp
using (C.Mastership.Request(pc.Rapid)) {
    var result = task.CheckProgram();
    if (result.Errors.Count != 0)
        throw new InvalidOperationException("Check Program failed, inspect module/line/column");
}
```

若是配置加载或重启时报同一错误，按具体操作核对相应权限。不要在整个仿真期间占着 Mastership。

### 6.6 UnpackAndWorkAsync 的启动时机与复测隔离

冷启动 Add-In 曾在解包时抛出 NullReferenceException。先等主窗口可用，必要时在本轮专用进程中执行 FileNewEmptyStation，再有界等待 Station.ActiveStation 与 GraphicControl.ActiveGraphicControl 均可用。已初始化且空闲的进程可以复用。切站时只关闭本轮建立的站，等待 ClosingTask 结束。原轮毂案例曾在同一进程成功切站解包，不能把每次新开进程或固定睡眠设成必要条件。

恢复至全新目录，不覆盖已有练习。检查返回值非空、Success、RestoreFailed、实际 SystemPath 目录边界及新 SystemId。不能只按字符串前缀或控制器名称确认身份。练习包保持原样验证。参考、换序与空吸可在另一个可丢弃的解包副本中依次替换自有模块。每轮重查加载结果、检查程序、复位、留存单独日志。不能只凭 DONE 标记判定成功。遇到超时、采样异常、零采样、碰撞或实际落点不符，先留证再判失败。换序前比较新旧顺序，避免原顺序已是 4321 时仍测试 4321。空吸测试要区分关闭输出已发出（doVac=0）与释放已到位（diVacOff=1）。

### 6.7 清理本轮派生的 RobVC.exe

V2.1 先创建系统再导入机械臂。创建前失败时，只关闭由本轮 FileNewEmptyStation 创建、当前仍为同一对象、文件未切换、无控制器与外来模型的空站。已绑定 VC 时仍需通过原控制器身份与停止状态检查。用户站、正在运动、身份不明时保留现场。失败后用 cleanup.txt 记录令牌、PID 和清理结果。脚本核对令牌、PID、日志首行和空闲窗口标题后才向本轮进程请求正常关闭。缺少日志或状态不明时保留进程，查看 failed.txt。

若 compiled/launch.txt 已存在，脚本停止。查令牌对应的 runs/<编号>/host.txt 和 started.txt，核对进程及开始时间。建议使用新工作目录。仅在确认上次宿主退出且无并发启动后才可手动归档残留票据。

优先正常停止本轮仿真，释放 Mastership 和 PC SDK 连接，关闭本轮工作站并等待控制器退出和文件锁释放。每次建站用新目录，避免一开始就删除旧系统和解包目录。

若自动化中断后 HOME 仍被占用，可根据启动前后的 PID 与启动时间缩小排查范围。还要用 VC 的具体系统目录、系统 ID、占用该目录的进程或本轮启动记录核实归属。仅凭新增 PID、进程名或 `-Embedding` 参数不能判定归属。仅对确认由本轮独占、确已残留、正常关闭失败且有权清理的实例单独处置，结束前复核 PID 与启动时间。归属不清就保留进程，报告锁定路径并改用新目录。禁止按进程名或 PID 差集批量强杀。


### 6.8 弹窗检测与恢复

V2.1.1 更新外层启动和监控，保留 V2.1 的生成模板、Add-In、plan.json 与 PASS.json 格式。旧的整套 V2.1 生成目录仍按原文件摘要核验。推荐使用 PowerShell 7。脚本默认通过 Normal 启动，兼容 `-Visible`。只有操作者明确要求隐藏时才传 `-Visible:$false`，隐藏可能让弹窗难以找到。

**如何判断是否需要人工操作**

`scripts/Windows608.cs` 通过本机 Win32 接口只读查询本轮 PID 的顶层窗口。每秒检查一次。可见、启用且所属的同进程窗口已禁用，连续两次发现相同句柄组合才发 DIALOG。此条件说明存在阻塞关系，带进度条的模态窗口也可能满足。提醒查看，操作前核实具体内容。无上述证据的标准 #32770 对话框只发 POSSIBLE。未关联的自绘窗口、子进程、其他桌面和系统安全提示可能无法识别。不会遍历其他进程的标题、读按钮正文或注入输入。

| 事件 | 助手动作 |
|---|---|
| DIALOG | 通知用户查看窗口和当前步骤。若日志为 Initialize embedded，可附上实际记录的 DLL，提示用户核对。不要凭窗口标题认定可信 |
| POSSIBLE / STALL | 告知存在疑似窗口或进度停顿。检查插件启动、VC 初始化和 run.log。不暂停运行计时 |
| PROBE_ERROR / PROBE_OK | 窗口查询不可用时退回日志监控并继续运行计时。单次查询失败后下轮重试。加载探针失败则本轮仅监控日志 |
| CLOSED / RESUMED | 前者只代表不再检测到阻塞关系。后者要求本轮 started.txt、日志首行 PID 正确，检测到新的已知阶段，且没有当前疑似窗口。不要把进度恢复当作整轮通过 |
| FAILED / EXITED / WAIT_TIMEOUT / RUN_TIMEOUT / AUDIT_FAILED | 停止等待成功。查看失败文件、运行日志和 host.txt。别重复启动。若窗口消失时已经失败，直接记录失败，不强求先有 CLOSED |
| SIM_OK / PASS | 前者尚需审包。后者需核对本轮 PASS.json 和交付包摘要 |

**计时与提醒**

- 默认 `-TimeoutSec 720` 为从启动至 sim.ok 的外层运行预算。`-DialogWaitSec 600` 为全轮确认阻塞的累计等待上限。两项按单调时钟分别计时。窗口消失即恢复运行计时。操作过慢或程序报错仍可能触发插件、虚拟控制器、仿真或 SDK 自身的时限。不暂停底层执行，不重放失败步骤。
- 默认 `-QuietSec 90` 秒未见有效进度时提醒一次。Smart 组件初始化取该值和 20 秒中的较小者。阈值是提醒策略。曾有 VC 启动间隔 54 秒，不能仅看时间断定有弹窗。更换窗口会重新检测，未变化的同一阻塞窗口不反复通知。
- 终端输出 `LAB608` 和 JSON，另写本轮 `monitor.jsonl`。记录含 job、pid、event、stage、title、activeSec 和 waitSec。标题可能含本地文件名，记录仅供排错，不随学生包发布。Windows 桌面通知受系统设置影响，可用 `-NoBalloon` 关闭气泡，终端和文件记录继续。手动单独运行 PowerShell 不会自动发送聊天消息。
- 监控时使用启动命令打印的 Job 路径，不从所有 runs 中猜最近一轮。若在另一个终端查看，使用 `Get-Content -LiteralPath "$job\monitor.jsonl" -Encoding UTF8 -Tail 8`。留意终端命令退出状态及异常。仅有窗口消失、用户确认或 RESUMED 都不能报验收成功。

**典型提醒**

> RobotStudio 检测到阻塞窗口「〈实际标题〉」，PID 〈本轮进程号〉。当前正在初始化 〈日志中的组件〉。请核对来源和名称后亲自处理。处理后无需回复，我会继续检查运行进度。
