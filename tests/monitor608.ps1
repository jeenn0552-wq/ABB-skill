$ErrorActionPreference='Stop'
. "$PSScriptRoot\..\scripts\monitor608.ps1"
Initialize-LabProbe
function Assert-LabResult($Ok,[string]$Case){
    if(!$Ok){throw "Monitor regression failed: $Case"}
}
function Test-LabStep([double]$At,[string]$Expected,[string]$Blocked='', [string]$Hint='', [bool]$Ok=$true,[bool]$NewLog=$false){
    $actual=@(Step-LabMonitor $s $At $Blocked $Hint $Ok $NewLog 180 60 90) -join ','
    Assert-LabResult ($actual -ceq $Expected) "at $At got '$actual', expected '$Expected'"
}
$s=New-LabMonitor
Test-LabStep 1 '' '100'
Test-LabStep 2 ''
Test-LabStep 54 ''
Test-LabStep 67 ''
Test-LabStep 90 'STALL'
Test-LabStep 91 ''
Test-LabStep 92 'POSSIBLE' '' '400'
Test-LabStep 93 '' '' '400'
Test-LabStep 94 '' '101'
Test-LabStep 95 'DIALOG' '101'
Test-LabStep 116 '' '101' -NewLog $true
Test-LabStep 120 'CLOSED'
Assert-LabResult ($s.active -eq 95 -and $s.waited -eq 25 -and $s.pending) 'no premature recovery'
Test-LabStep 121 ''
Test-LabStep 122 'RESUMED' -NewLog $true
Test-LabStep 123 '' '101'
Test-LabStep 124 'DIALOG' '101'
Test-LabStep 125 '' '102'
Test-LabStep 126 'DIALOG' '102'
Test-LabStep 159 'WAIT_TIMEOUT' -NewLog $true
Test-LabStep 160 '' -NewLog $true
Assert-LabResult ($s.terminal -eq 'WAIT_TIMEOUT' -and $s.waited -eq 60) 'cumulative limit, terminal stays terminal'
$s=New-LabMonitor
Test-LabStep 1 '' '201'
Test-LabStep 2 'DIALOG' '201'
Test-LabStep 22 'PROBE_ERROR' -Ok $false
Test-LabStep 50 '' -Ok $false
Test-LabStep 52 'PROBE_OK,RESUMED' -NewLog $true
Test-LabStep 100 '' -NewLog $true
Test-LabStep 199 'STALL'
Test-LabStep 200 'RUN_TIMEOUT'
Assert-LabResult ($s.active -eq 180 -and $s.waited -eq 20) 'fallback charges active time'
$s=New-LabMonitor
Test-LabStep 1 '' '301'
Test-LabStep 2 'DIALOG' '301'
Test-LabStep 10 'CLOSED,RESUMED' -NewLog $true
Test-LabStep 12 '' -NewLog $true

$s=New-LabMonitor
$s.stage='Smart'
Test-LabStep 19 ''
Test-LabStep 20 'STALL'
Test-LabStep 21 ''
Test-LabStep 24 'RESUMED' -NewLog $true
Test-LabStep 25 'POSSIBLE' '' '501'
Test-LabStep 26 '' '' '501' -NewLog $true
Test-LabStep 27 'RESUMED' -NewLog $true
Assert-LabResult ($s.active -eq 27 -and $s.waited -eq 0) 'Smart fallback is not a confirmed dialog'

$folder=Join-Path $env:TEMP ([guid]::NewGuid().ToString('N'))
$null=New-Item -Path $folder -ItemType Directory
try{
    $s=New-LabMonitor
    $log="$folder\run.log"
    Set-Content -Encoding UTF8 -LiteralPath $log -Value @("00:00:00 Lab608 v2.1 PID=$PID",'00:00:01 Initialize embedded RimTraining.Logic,RimLabMotion.dll')
    Read-LabProgress $s $folder $PID
    Assert-LabResult ($s.mark -eq 0) 'no ticket'
    Set-Content -Encoding UTF8 -LiteralPath "$folder\started.txt" -Value (Split-Path $folder -Leaf)
    Read-LabProgress $s $folder ($PID+1)
    Assert-LabResult ($s.mark -eq 0) 'wrong process'
    $lock=[IO.File]::Open($log,'Open','Read','None')
    try{Read-LabProgress $s $folder $PID}finally{$lock.Dispose()}
    Assert-LabResult ($s.mark -eq 0) 'locked log'
    Read-LabProgress $s $folder $PID
    Assert-LabResult ($s.stage -like '*RimLabMotion.dll') 'component hint'
    $size=$s.mark
    Add-Content -LiteralPath $log -Value '00:00:02 System.Exception: example'
    Read-LabProgress $s $folder $PID
    Assert-LabResult ($s.mark -eq $size) 'error is not progress'
    Write-LabEvent $s $folder $PID 'DIALOG' ("Test"+[char]10+"Title") $false 3>$null 6>$null
    $entry=Get-Content -Encoding UTF8 -LiteralPath "$folder\monitor.jsonl" | ConvertFrom-Json
    Assert-LabResult ($entry.title -eq 'Test Title' -and $entry.pid -eq $PID -and $entry.event -eq 'DIALOG') 'one-line event'
}finally{
    foreach($file in 'run.log','started.txt','monitor.jsonl'){
        $path=Join-Path $folder $file
        if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path}
    }
    [IO.Directory]::Delete($folder)
}

# Only off-screen, non-activating native test windows. No RS or external UI changes.
if(!('AbbProbeFixture' -as [type])){
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class AbbProbeFixture {
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateWindowEx(uint ex,string cls,string title,uint style,int x,int y,int w,int h,IntPtr owner,IntPtr menu,IntPtr instance,IntPtr data);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
    public static IntPtr Create(IntPtr owner, uint flags) {
        var h=CreateWindowEx(0x08000080,"STATIC","MonitorFixture",0x80000000u|flags,-30000,-30000,2,2,owner,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(h==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        return h;
    }
}
"@
}
$handles=@()
try{
    $handles+=[AbbProbeFixture]::Create([IntPtr]::Zero,0x18000000)
    $handles+=[AbbProbeFixture]::Create($handles[0],0)
    $handles+=[AbbProbeFixture]::Create($handles[0],0x10000000)
    $handles+=[AbbProbeFixture]::Create($handles[2],0x10000000)
    $seen=@([AbbLab211.Windows]::Read($PID) | Where-Object Title -eq MonitorFixture)
    Assert-LabResult ($seen.Count -eq 1 -and $seen[0].Blocking -and $seen[0].Id -eq $handles[2].ToInt64()) 'owner, visibility, enabled and blocking'
    Assert-LabResult (@([AbbLab211.Windows]::Read(4294967295)).Count -eq 0) 'unrelated process'
}finally{
    [array]::Reverse($handles)
    foreach($h in $handles){[void][AbbProbeFixture]::DestroyWindow($h)}
}
Write-Output 'PASS monitor608: native windows, event stream, PID/token, debounce, quiet fallback, recovery and cumulative timeouts.'
