# Dot-sourced by run608.ps1. No automation of RobotStudio controls.
function Initialize-LabProbe {
    if(!('AbbLab211.Windows' -as [type])){
        Add-Type -Path (Join-Path $PSScriptRoot 'Windows608.cs') -ErrorAction Stop
    }
}
function New-LabMonitor {
    @{
        last=0.0; active=0.0; waited=0.0; progress=0.0; mark=0L; stage='等待插件启动'
        candidate=''; blocked=''; possible=''; pending=$false; degraded=$false
        warned=$false; terminal=''; notice=$null; balloonFailed=$false
    }
}
function Read-LabProgress($State,[string]$Job,[int]$ProcessId) {
    # Only accept a new, complete, recognized milestone of this job. Ignore locked/partial writes.
    try {
        $path=Join-Path $Job 'run.log'
        $size=([IO.FileInfo]::new($path)).Length
        if($size -le $State.mark){return}
        if([IO.File]::ReadAllText("$Job\started.txt").Trim() -cne (Split-Path $Job -Leaf)){return}
        $raw=[IO.File]::ReadAllText($path)
        if(!$raw.EndsWith([char]10)){return}
        $lines=$raw.TrimEnd() -split '\r?\n'
        if($lines[0] -notmatch " Lab608 v[\d.]+ PID=$ProcessId$"){return}
        $line=$lines[-1] -replace '^\d\d:\d\d:\d\d ',''
        $label=switch -Regex ($line) {
            '^Lab608 v' {'插件启动';break}
            '^SystemBuilder ' {'创建虚拟系统';break}
            '^Starting ' {'启动虚拟控制器';break}
            '^VC [a-f0-9-]{36} ' {'已连接虚拟控制器';break}
            '^Restart requested' {'重启并等待 I/O';break}
            '^Initialize embedded [\w.]+,([\w.]+\.dll)$' {"初始化 Smart 组件 $($Matches[1])";break}
            '^(Sync |Lookup |RapidSync Missing DomDocument)' {'同步站数据';break}
            '^IK ' {'检查逆解';break}
            '^Validated ' {'检查工具与接线';break}
            '^(Restoring|Packed|Test|PASS) (Practice|Demo|Reorder|Miss)$' {$line;break}
            '^(Practice|Demo|Reorder|Miss) (CheckProgram=0|samples=\d+)' {"$($Matches[1]) $($Matches[2])";break}
            '^Simulations passed\.' {'等待审包';break}
        }
        if($label){$State.mark=$size; $State.stage=$label; $State.progress=$State.active; $State.warned=$false}
    }catch [System.IO.IOException]{}catch [UnauthorizedAccessException]{}
}

function Step-LabMonitor($State,[double]$Now,[string]$Modal,[string]$Possible,[bool]$Healthy,
                         [bool]$Advanced,[int]$ActiveLimit,[int]$WaitLimit,[int]$QuietLimit){
    if($State.terminal){return}
    $dt=[Math]::Max(0.0,($Now-$State.last))
    $State.last=$Now
    if($State.blocked){$State.waited+=$dt}else{$State.active+=$dt}
    if($State.waited -ge $WaitLimit){$State.terminal='WAIT_TIMEOUT';return $State.terminal}
    if($State.active -ge $ActiveLimit){$State.terminal='RUN_TIMEOUT';return $State.terminal}
    if($Advanced){$State.progress=$State.active; $State.warned=$false}
    if(!$Healthy){
        if(!$State.degraded){'PROBE_ERROR'}
        $State.degraded=$true
        $State.candidate=''
        if($State.blocked){$State.pending=$true; $State.blocked=''}
    }else{
        if($State.degraded){'PROBE_OK';$State.degraded=$false}
        if($Modal){
            if($Modal -eq $State.candidate -and $Modal -ne $State.blocked){
                $State.blocked=$Modal
                $State.pending=$true
                $State.possible=''
                'DIALOG'
            }
            $State.candidate=$Modal
            return
        }
        $State.candidate=''
        if($State.blocked){
            $State.blocked=''
            $State.progress=$State.active
            $State.warned=$false
            'CLOSED'
        }
        if($Possible -and $Possible -ne $State.possible){$State.pending=$true; 'POSSIBLE'}
        $State.possible=$Possible
        if($State.pending -and $Advanced -and !$Possible){
            $State.pending=$false
            'RESUMED'
        }
    }
    if($State.stage -like '*Smart*'){ $QuietLimit=[Math]::Min($QuietLimit,20) }
    if(!$State.warned -and ($State.active-$State.progress) -ge $QuietLimit){
        $State.warned=$true
        $State.pending=$true
        'STALL'
    }
}

function Write-LabEvent($State,[string]$Job,[int]$ProcessId,[string]$Kind,[string]$Title,[bool]$Balloon){
    $safe=($Title -replace '[\p{C}]',' ').Trim()
    if($safe.Length -gt 160){$safe=$safe.Substring(0,160)}
    $entry=[ordered]@{utc=[DateTime]::UtcNow.ToString('o');job=(Split-Path $Job -Leaf);pid=$ProcessId
        event=$Kind;stage=$State.stage;title=$safe;activeSec=[math]::Round($State.active,2);waitSec=[math]::Round($State.waited,2)}
    $json=ConvertTo-Json -InputObject $entry -Compress
    try{[IO.File]::AppendAllText("$Job\monitor.jsonl",$json+[Environment]::NewLine)}
    catch{Write-Warning "Cannot append monitor.jsonl. $($_.Exception.Message)"}
    Write-Host "LAB608 $json"
    $message=switch($Kind){
        'DIALOG' {"检测到阻塞窗口。请查看并亲自处理。$safe"}
        'POSSIBLE' {"发现可能的对话框，请检查。$safe"}
        'STALL' {'进度较久未更新，可能仍在加载或有弹窗，请检查。'}
        'PROBE_ERROR' {'无法读取窗口，已转为日志监控，计时继续。'}
        'WAIT_TIMEOUT' {'本轮人工等待时间已用完，请检查现场。'}
        'RUN_TIMEOUT' {'本轮运行超时，请检查现场。'}
    }
    if(!$message){return}
    $msg="$($State.stage) | $message"
    Write-Warning "RobotStudio PID $ProcessId | $msg"
    if(!$Balloon -or $State.balloonFailed){return}
    try{
        if(!$State.notice){
            Add-Type -AssemblyName System.Windows.Forms -ErrorAction Stop
            $State.notice=[System.Windows.Forms.NotifyIcon]::new()
            $State.notice.Icon=[System.Drawing.SystemIcons]::Information
            $State.notice.Text='ABB 练习站'
            $State.notice.Visible=$true
        }
        $State.notice.ShowBalloonTip(8000,"ABB 练习站 · PID $ProcessId",$msg,[System.Windows.Forms.ToolTipIcon]::Info)
    }catch{
        $State.balloonFailed=$true
        Write-Warning "Desktop notification unavailable. $($_.Exception.Message)"
    }
}
