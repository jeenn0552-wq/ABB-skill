param([Parameter(Mandatory=$true)][string]$Source,
    [string]$VerifyFrom,
    [string]$RobotStudio = "${env:ProgramFiles(x86)}\ABB Industrial IT\Robotics IT\RobotStudio 6.08",
    [switch]$Visible=$true,
    [switch]$NoBalloon,
    [ValidateRange(15,3600)][int]$DialogWaitSec=600,
    [ValidateRange(10,150)][int]$QuietSec=90,
    [ValidateRange(180,3600)][int]$TimeoutSec=720)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\monitor608.ps1"

function Read-LabText([string]$Path){
    for($i=0;$i -lt 5;$i++){
        if(Test-Path -LiteralPath $Path -PathType Leaf -ErrorAction SilentlyContinue){
            $content=Get-Content -LiteralPath $Path -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
            if($content){return $content.Trim()}
        }
        Start-Sleep -Milliseconds 100
    }
    return ''
}
function Close-LabSessionIfIdle {
    $proc.Refresh()
    if($proc.HasExited){return}
    try {
        if(!$probeReady -or @([AbbLab211.Windows]::Read($proc.Id)).Count){
            Write-Warning "Window state uncertain or dialog open. Leave PID $($proc.Id) untouched."
            return
        }
    }catch{Write-Warning "Cannot inspect windows. No automatic close.";return}
    $first=((Read-LabText "$r\run.log") -split '\r?\n')[0]
    if($first -notlike "* PID=$($proc.Id)" -or $proc.MainWindowTitle -notmatch '^ABB RobotStudio 6\.08(\.\d+)*$'){
        Write-Warning "Check session $($proc.Id). No automatic close."
        return
    }
    if(!$proc.CloseMainWindow() -or !$proc.WaitForExit(30000)){Write-Warning "Inspect test process $($proc.Id)"}
}
function Test-LabFolder([string]$Folder){
    foreach($part in ($Folder -split '[\\/]')){
        if($part.EndsWith('.') -or $part.Contains('..')){return $false}
    }
    return $true
}
if(!(Test-LabFolder $Source)){throw 'Invalid path component. Avoid dot segments, double dots and trailing dots.'}
$src=(Resolve-Path -LiteralPath $Source).Path
if($src -cnotmatch '^[A-Za-z]:\\[a-zA-Z0-9_.\\-]+$' -or !(Test-LabFolder $src) -or $src.Length -gt 70){
    throw 'Use a local ASCII folder of at most 70 characters, without spaces. Interior dots are allowed.'
}
$bin=Join-Path $RobotStudio 'Bin64'
$addin="$src\compiled\Lab608.rsaddin"
$ticket="$src\compiled\launch.txt"
foreach($path in @($addin,"$src\compiled\Lab608.dll","$bin\RobotStudio.exe")){
    if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw "Missing $path"}
}
if(Get-Process -Name RobotStudio,RobVC -ErrorAction SilentlyContinue){throw 'Another RS or VC session exists. Leave it untouched.'}
if(Test-Path -LiteralPath $ticket){
    throw "Unconsumed launch ticket at $ticket. Check the previous job and host.txt. Use a fresh source folder or archive the ticket after verifying the host has exited."
}
$inputPath='build'
if($VerifyFrom){$inputPath=(Resolve-Path -LiteralPath $VerifyFrom).Path}
& python -B "$PSScriptRoot\preflight.py" $src $inputPath
if($LASTEXITCODE){throw 'Source or archive preflight failed'}
$probeReady=$true
try{Initialize-LabProbe}catch{$probeReady=$false;Write-Warning "Window probe unavailable. $($_.Exception.Message)"}
$token=[guid]::NewGuid().ToString('N')
$r="$src\runs\$token"
New-Item -Path $r -ItemType Directory |Out-Null
Set-Content -LiteralPath "$r\input.txt" -Value $inputPath -Encoding UTF8
try{$stream=[IO.File]::Open($ticket,[IO.FileMode]::CreateNew)}
catch [IO.IOException]{throw "Cannot exclusively create $ticket. Check for another launch. $($_.Exception.Message)"}
try{$data=[Text.Encoding]::ASCII.GetBytes($token);$stream.Write($data,0,$data.Length)}
finally{$stream.Dispose()}
Write-Host "Job $r"
$style=if($Visible){'Normal'}else{'Hidden'}
$proc=Start-Process -FilePath "$bin\RobotStudio.exe" -WorkingDirectory $bin -ArgumentList "/addin:`"$addin`"" -WindowStyle $style -PassThru
"PID=$($proc.Id) UTC=$($proc.StartTime.ToUniversalTime().ToString('o'))" | Set-Content -LiteralPath "$r\host.txt" -Encoding UTF8
$clock=[Diagnostics.Stopwatch]::StartNew()
$state=New-LabMonitor
function Send-LabStatus([string]$EventName,[string]$Caption=''){
    Write-LabEvent $state $r $proc.Id $EventName $Caption (!$NoBalloon)
}
Send-LabStatus 'START'
try{
    while($true){
        if(Test-Path -LiteralPath "$r\failed.txt"){
            Send-LabStatus 'FAILED'
            $failure=Read-LabText "$r\failed.txt"
            $watch=[Diagnostics.Stopwatch]::StartNew()
            while(!$proc.HasExited -and $watch.Elapsed.TotalSeconds -lt 50){
                if(Test-Path -LiteralPath "$r\cleanup.txt"){
                    $status=Read-LabText "$r\cleanup.txt"
                    $owner="$token $($proc.Id)"
                    if($status -in @("$owner Closed test station after error","$owner No test station to close after error")){
                        Close-LabSessionIfIdle
                    }else{Write-Warning "Inspect host $($proc.Id). $status"}
                    break
                }
                Start-Sleep -Milliseconds 300
            }
            throw "Simulation failed. See $r\failed.txt and host.txt. $failure"
        }
        $done=Test-Path -LiteralPath "$r\sim.ok"
        if(!$done -and $proc.HasExited){Send-LabStatus 'EXITED';throw "RobotStudio exited. See $r"}
        $mark=$state.mark
        Read-LabProgress $state $r $proc.Id
        $healthy=$probeReady
        $windows=@()
        if($healthy -and !$done){
            try{$windows=@([AbbLab211.Windows]::Read($proc.Id))}
            catch{$healthy=$false}
        }
        $modal=@($windows | Where-Object Blocking)
        $possible=@($windows | Where-Object { !$_.Blocking })
        $events=@(Step-LabMonitor $state $clock.Elapsed.TotalSeconds ($modal.Id -join ',') ($possible.Id -join ',') $healthy ($state.mark -gt $mark) $TimeoutSec $DialogWaitSec $QuietSec)
        foreach($eventName in $events){
            if($eventName -eq 'DIALOG'){Send-LabStatus $eventName ($modal.Title -join ' | ')}
            elseif($eventName -eq 'POSSIBLE'){Send-LabStatus $eventName ($possible.Title -join ' | ')}
            else{Send-LabStatus $eventName}
        }
        if($state.terminal){
            Set-Content -LiteralPath "$r\timeout.txt" -Value "$($state.terminal) PID $($proc.Id) active=$($state.active) wait=$($state.waited)"
            throw "$($state.terminal). Check test PID $($proc.Id), component dialogs and $r\run.log. No force close."
        }
        if($done){break}
        Start-Sleep -Milliseconds 1000
    }
    $first=((Read-LabText "$r\run.log") -split '\r?\n')[0]
    if((Read-LabText "$r\sim.ok") -ne $token -or $first -notlike "* PID=$($proc.Id)"){throw 'Job identity unavailable or mismatched'}
    Send-LabStatus 'SIM_OK'
    Close-LabSessionIfIdle
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while((Get-Process RobVC -ErrorAction SilentlyContinue) -and $watch.Elapsed.TotalSeconds -lt 40){Start-Sleep 1}
    if(Get-Process RobVC -ErrorAction SilentlyContinue){Write-Warning 'Check VC ownership and locks. No processes killed.'}
    & python -B "$PSScriptRoot\verify.py" $r --save
    if($LASTEXITCODE){Send-LabStatus 'AUDIT_FAILED';throw "Evidence failed. See $r"}
    Send-LabStatus 'PASS'
}finally{
    if($state.notice){$state.notice.Dispose()}
}
