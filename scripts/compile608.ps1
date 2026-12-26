param([Parameter(Mandatory=$true)][string]$Source,
      [ValidateSet('rim3','pallet2x2')][string]$Profile,
      [string]$RobotStudio = "${env:ProgramFiles(x86)}\ABB Industrial IT\Robotics IT\RobotStudio 6.08",
      [string]$Facades)
$ErrorActionPreference='Stop'
$src=(Resolve-Path -LiteralPath $Source).Path
$p=Get-Content -Raw -LiteralPath "$src\plan.json" | ConvertFrom-Json
if($Profile -and $Profile -ne $p.profile){ throw 'Profile mismatch' }
if($p.version -ne '2.1' -or $p.profile -notin @('rim3','pallet2x2')){ throw 'Use V2.1 prepare.py first' }
$bin=Join-Path $RobotStudio 'Bin64'
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if(!$Facades){
    foreach($dir in @("${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework","$HOME\.codex\tools\abb\rs608\.packages\microsoft.netframework.referenceassemblies.net461","$HOME\.nuget\packages\microsoft.netframework.referenceassemblies.net461")){
        if(Test-Path -LiteralPath $dir){
            $found=Get-ChildItem -LiteralPath $dir -Recurse -Filter 'System.Runtime.dll' -File |
                Where-Object {$_.Directory.Name -eq 'Facades'} |Sort-Object FullName -Descending|Select-Object -First 1
            if($found){$Facades=$found.DirectoryName;break}
        }
    }
}
if(!$Facades){throw 'Specify .NET Framework 4.6.1+ -Facades directory'}
$refs=@(Get-ChildItem -LiteralPath $bin -Filter 'ABB.Robotics*.dll'|ForEach-Object {"/r:$($_.FullName)"})
$refs+=@("/r:$Facades\System.Runtime.dll","/r:$Facades\System.Threading.Tasks.dll","/r:$env:windir\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll",'/r:System.Windows.Forms.dll')
$build=Join-Path $src 'compiled'
New-Item -Path $build -ItemType Directory -ErrorAction Stop|Out-Null
& $csc /nologo /target:library @refs "/out:$build\$($p.motion).dll" "$src\$($p.motion).cs"
if($LASTEXITCODE){throw 'Smart component compile failed'}
$refs+=@('/r:System.Web.Extensions.dll',"/r:$bin\RobotStudio.Services.Systems.dll","/r:$bin\RobotStudio.Services.RobApi.dll","/r:$bin\RobInstallManagerAPI.dll")
if($p.profile -eq 'pallet2x2'){$refs+='/define:PALLET'}
& $csc /nologo /target:library @refs "/out:$build\Lab608.dll" "$src\$($p.model).cs" "$src\Lab608.cs" "$src\Assembly608.cs" "$src\Trace608.cs"
if($LASTEXITCODE){throw 'Runner compile failed'}
@'
<?xml version="1.0" encoding="utf-8"?>
<RobotStudioAddIn xmlns="urn:abb-robotics-robotstudio-addin" autoLoad="true">
  <DisplayName>PracticeStationLab</DisplayName>
  <DisplayVersion>2.1.0</DisplayVersion>
  <Description>Offline exercise station, single local job</Description>
  <Assembly><FileName>Lab608.dll</FileName><Entrypoint>Lab608.AddinMain</Entrypoint></Assembly>
  <AddInType>General</AddInType><Dependencies>None</Dependencies><Platform>Any</Platform>
</RobotStudioAddIn>
'@|Set-Content -LiteralPath "$build\Lab608.rsaddin" -Encoding UTF8
Get-ChildItem -LiteralPath $build|Select-Object Name,Length
& python -B "$PSScriptRoot\preflight.py" $src --record
if($LASTEXITCODE){throw 'Could not record the compiled inputs'}
