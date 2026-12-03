<#
.SYNOPSIS
    在团结引擎批处理模式下运行当前游戏全部战斗技能的异步加载与 RefCount == 0 回归校验。
.EXAMPLE
    .\Tests\Run-AllSkillsAsyncRegression.ps1
    .\Tests\Run-AllSkillsAsyncRegression.ps1 -EditorPath 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
#>
[CmdletBinding()]
param(
    [string] $EditorPath = 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe',
    [string] $ProjectPath = (Split-Path -Parent $PSScriptRoot),
    [string] $OutputPath = (Join-Path ([IO.Path]::GetTempPath()) 'WhiteFog-AllSkillsAsyncRegression')
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$output = [IO.Directory]::CreateDirectory($OutputPath).FullName
$logFile = Join-Path $output 'all-skills-async.log'

$argsList = @(
    '-batchmode',
    '-force-d3d11',
    '-projectPath', ('"{0}"' -f $project),
    '-executeMethod', 'WhiteFog.Tests.AllSkillsAsyncRegression.Run',
    '-logFile', ('"{0}"' -f $logFile)
)

$proc = Start-Process -FilePath $editor -ArgumentList $argsList -WindowStyle Hidden -PassThru
if (!$proc.WaitForExit(900000)) {
    $proc.Kill()
    throw "AllSkillsAsyncRegression timed out. See $logFile"
}

$lines = Select-String -LiteralPath $logFile -Pattern '^\[ASYNC-ALL\] |^ALL_SKILLS_ASYNC_REGRESSION ' -ErrorAction SilentlyContinue
if ($lines) {
    $lines.Line
}

$passed = $lines -and ($lines.Line | Where-Object { $_ -like 'ALL_SKILLS_ASYNC_REGRESSION PASS *' })
if ($proc.ExitCode -ne 0 -or !$passed) {
    throw "AllSkillsAsyncRegression failed (ExitCode=$($proc.ExitCode)). See $logFile"
}
