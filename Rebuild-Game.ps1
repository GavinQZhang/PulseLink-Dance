param([string]$UnityPath)
$ErrorActionPreference='Stop'
$baseDir=$PSScriptRoot
if(-not $UnityPath){$UnityPath=$env:UNITY_EDITOR}
if(-not $UnityPath){
  $candidates=@("$env:ProgramFiles\Unity\Hub\Editor\6000.3.27f1\Editor\Unity.exe",'D:\Unity\Hub\Editor\6000.3.27f1\Editor\Unity.exe')
  $UnityPath=$candidates | Where-Object {Test-Path -LiteralPath $_} | Select-Object -First 1
}
if(-not $UnityPath -or -not(Test-Path -LiteralPath $UnityPath)){throw '请安装 Unity 6000.3.27f1 和 Windows Build Support，再执行：.\Rebuild-Game.ps1 -UnityPath "你的Unity.exe完整路径"'}
$project=Join-Path $baseDir 'Unity\PulseLink'
$env:TEMP=Join-Path $baseDir 'Temp';$env:TMP=$env:TEMP
New-Item -ItemType Directory -Force $env:TEMP,(Join-Path $baseDir 'Evidence') | Out-Null
$args='-batchmode -nographics -quit -projectPath "'+$project+'" -executeMethod PulseLink.UnityEditor.DanceBuild.Build -logFile "'+(Join-Path $baseDir 'Evidence\rebuild.log')+'"'
$job=Start-Process -FilePath $UnityPath -ArgumentList $args -WindowStyle Hidden -PassThru -Wait
if($job.ExitCode -ne 0){throw '构建失败，查看 Evidence\rebuild.log。'}
$running=Get-Process 'PulseLink Dance' -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $baseDir 'Game\PulseLink Dance.exe')
if($running){throw '源码构建成功；请关闭游戏，再将 Unity\PulseLink\Builds\Windows 内容复制到 Game，或重跑本脚本。'}
New-Item -ItemType Directory -Force (Join-Path $baseDir 'Game') | Out-Null
Copy-Item -Path (Join-Path $project 'Builds\Windows\*') -Destination (Join-Path $baseDir 'Game') -Recurse -Force
Write-Output '构建并更新 Game 完成。'
