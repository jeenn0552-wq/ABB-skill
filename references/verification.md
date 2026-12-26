# 验收与故障定位

## 只读核验

从 Skill 根目录使用 PowerShell，$src 是本次生成目录，$job 是终端打印的 runs 下本次目录，$pack 是待查 rspag 路径。审包不启动 RobotStudio。

```powershell
python -B .\scripts\audit_pack.py $pack
python -B .\scripts\audit_pack.py $pack --source $src --role Practice
python -B .\scripts\verify.py $job
```

第一条只做基本结构检查。第二条需 V2 生成目录，可选角色为 Practice 或 Demo。核对库、系统、控制器备份、程序正文、EIO 信号方向、工作站接线、工具及工件坐标声明、内嵌组件、各工件初始位。如果有本地编译输出还会比对 DLL。练习包另扫常见源文件中的已知参考例程名。第三条校验完整运行证据，需要保留原 $src 和运行目录。PASS.json 内含两包 SHA-256，复制后再用 Get-FileHash 核对。静态核对不能证明程序能跑，也不能作为未知文件的安全保证。

### 只有交付包和历史记录

无需 SDK 或原生成目录。$record 为单独保存且来源可信的 PASS.json，$pack 可移动或重命名。把 Practice 换成 Demo 即可查参考包。

`python -B .\scripts\audit_pack.py $pack --record $record --role Practice`

按角色核对完整包 SHA-256、站文件名、基本结构与 CRC。适用于 V2.0 和 V2.1 系列的验收记录。结果标为 archive-only，不恢复站、不执行组件、不写新 PASS。哈希能比对数据一致性，无法证明一同取得的记录真实可信。没有记录时仍可单独用 audit_pack.py 检查结构。

## 动态流程

run608.ps1 只调用本轮 Add-In，运行前检查源码与编译时的文件摘要，默认外层运行 720 秒，确认的阻塞窗口另有全轮累计 600 秒。弹窗事件与恢复条件见[环境笔记第 6.8 节](robotstudio608.md#68-弹窗检测与恢复)。每次新的 GUID 对应独立 runs 目录。先打 Practice，再替换模块打 Demo，打包前不运行参考动作。关闭生成站后，两个包在各自新的目录恢复，检查真实系统路径、站文件、工具、工件坐标、初始位和碰撞组。只在参考版恢复副本试换序和抓空，不改交付包。

| 阶段 | 需要看到的结果 |
|---|---|
| Practice | 只复位，0 抓放，工件初始位，输出关闭、释放到位 |
| Demo | 按指定映射完成 n 次抓放，检查计数、每个工件编号的落点、回 Home 与抬升截图 |
| Reorder | 映射循环左移一位，重跑全流程，按新映射核对各件 |
| Miss | 同一参考程序仅将拾取点抬高 30 mm。检测有动作、未持件、超时标志为真、命令撤销、释放到位、零计数、所有工件仍在初始位。两题均须先直线抬起，再回到 jHome |

练习与参考的恢复系统 ID 必须不同，参考、换序和抓空三轮须绑定同一参考系统。复核时从 .trace 重算命令和持件信号上升沿，检查复位和最终释放。每轮都要求程序检查零错误，采样数及仿真时间为正，捕获复位，仿真与 RAPID 均停止。工件三维偏差不超过 0.5 mm，Demo、Reorder 和 Miss 三轮各轴回 Home 误差小于 0.1°。碰撞集为机械臂及工具对 Table、仓库与分拣机构或两只托盘。不包括工件间碰撞、机器人自碰撞及采样间隙。不能据此承诺实机安全。

## 查错与复测

- run.log 记录绑定、同步、逆解、程序检查与阶段结果。先找第一处异常，再比对各阶段 .trace 和 .json、抬升与结束截图。sim.ok 只表示插件完成，failed.txt 或 timeout.txt 表示本轮失败。超时后可能仍有测试进程，先查同一编号、PID、站和系统路径，按环境笔记第 6.7 节处理。
- 仅重测同一源码下已通过的原包时可用 `& .\scripts\run608.ps1 -Source $src -VerifyFrom "$job\out"`。此模式要求完整原生成目录、编译文件、原 runs/<32位编号>/out、匹配的 PASS.json 和对应版本的 Skill。preflight.py 会重新生成并逐字节比对生成文件，核对编译文件与包摘要。修改进入生成目录的模板或 C# 源码会影响比对，改说明文档通常不影响。首次建站报告为 build，同源复测为 reverify。跨版本可用原版 Skill 和原始生成目录复测，或在新目录重新生成验证。独立冷启动恢复与同一进程打包后恢复须分别记录。
- 回归用 `python -B .\scripts\regression.py`，可加 `--rim-v1 <原轮毂包目录> --pallet-v1 <原托盘包目录>`。旧轮毂 Demo 仅在兼容测试中使用 tests 下的原程序模板。顺序穷举和故障注入在 Python 运行，不能当作 30 次动态试验。

- Windows 上 regression.py 还会运行 `tests/monitor608.ps1`。单测可用 `pwsh -NoProfile -File .\tests\monitor608.ps1`。使用测试进程自己的屏幕外窗口和模拟时间，验证归属、去重、未知弹窗、停滞、恢复与超时。不加载 ABB 或点击任何窗口。验证某个 ABB 版本的真实对话框时，使用新的离线任务，由用户处理弹窗，对照本轮 monitor.jsonl、run.log 和 PASS.json。
