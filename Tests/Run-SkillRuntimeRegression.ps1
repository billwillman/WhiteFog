<#
.PARAMETER ReplaySkill
    Unity 资源路径。选择能在 8 米处命中左侧目标一次、右侧目标不受伤的技能。默认为少阳指。
.EXAMPLE
    .\Tests\Run-SkillRuntimeRegression.ps1 -EditorPath 'F:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $EditorPath,
    [string] $ProjectPath = (Split-Path -Parent $PSScriptRoot),
    [string] $OutputPath = (Join-Path ([IO.Path]::GetTempPath()) 'WhiteFog-SkillRuntimeRegression'),
    [ValidateNotNullOrEmpty()] [string] $ReplaySkill = 'Assets/GameContent/宗师之上/Skills/宗师之上/少阳指.asset'
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$output = [IO.Directory]::CreateDirectory($OutputPath).FullName
$exe = Join-Path $output 'Regression.exe'
$buildLog = Join-Path $output 'build.log'
$playerLog = Join-Path $output 'player.log'
$skill = 'Assets/GameContent/宗师之上/Skills/宗师之上/破空剑法.asset'

# The workbench preview renders to a texture and needs a graphics device in batch mode.
$previewLog = Join-Path $output 'dual-target-replay.log'
$previewArgs = @('-batchmode', '-force-d3d11', '-projectPath', ('"{0}"' -f $project),
    '-executeMethod', 'WhiteFog.Tests.DualTargetReplayRegression.Run',
    '-regressionSkill', ('"{0}"' -f $ReplaySkill), '-logFile', ('"{0}"' -f $previewLog))
$preview = Start-Process -FilePath $editor -ArgumentList $previewArgs -WindowStyle Hidden -PassThru
if (!$preview.WaitForExit(600000)) {
    $preview.Kill()
    throw "Workbench replay timed out. See $previewLog"
}
$previewResults = Select-String -LiteralPath $previewLog -Pattern '^DUAL_TARGET_REPLAY '
$previewResults.Line
if ($preview.ExitCode -ne 0 -or $previewResults.Line -notcontains 'DUAL_TARGET_REPLAY PASS') {
    throw "Workbench replay regression failed. See $previewLog"
}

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
