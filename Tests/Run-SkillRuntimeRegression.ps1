<#
.EXAMPLE
    .\Tests\Run-SkillRuntimeRegression.ps1 -EditorPath 'F:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $EditorPath,
    [string] $ProjectPath = (Split-Path -Parent $PSScriptRoot),
    [string] $OutputPath = (Join-Path ([IO.Path]::GetTempPath()) 'WhiteFog-SkillRuntimeRegression')
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$output = [IO.Directory]::CreateDirectory($OutputPath).FullName
$exe = Join-Path $output 'Regression.exe'
$buildLog = Join-Path $output 'build.log'
$playerLog = Join-Path $output 'player.log'
$skill = 'Assets/GameContent/宗师之上/Skills/宗师之上/破空剑法.asset'

$buildArgs = @('-batchmode', '-nographics', '-quit', '-projectPath', ('"{0}"' -f $project),
    '-executeMethod', 'WhiteFog.Tests.BuildSkillRuntimeRegression.Run',
    '-regressionSkill', ('"{0}"' -f $skill), '-regressionPlayer', ('"{0}"' -f $exe),
    '-logFile', ('"{0}"' -f $buildLog))
$build = Start-Process -FilePath $editor -ArgumentList $buildArgs -WindowStyle Hidden -PassThru
$build.WaitForExit()
if ($build.ExitCode -ne 0) { throw "Player build failed. See $buildLog" }

$player = Start-Process -FilePath $exe -ArgumentList ('-batchmode -nographics -logFile "{0}"' -f $playerLog) -WindowStyle Hidden -PassThru
if (!$player.WaitForExit(120000)) {
    $player.Kill()
    throw "Regression Player timed out. See $playerLog"
}
$results = Select-String -LiteralPath $playerLog -Pattern '^SKILL_REGRESSION '
$results.Line
if ($player.ExitCode -ne 0 -or $results.Line -notcontains 'SKILL_REGRESSION PASS') {
    throw "Skill runtime regression failed. See $playerLog"
}
