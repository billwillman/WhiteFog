[CmdletBinding()]
param(
    [string] $EditorPath = 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe',
    [string] $ProjectPath = (Split-Path -Parent $PSScriptRoot),
    [string] $OutputPath = (Join-Path ([IO.Path]::GetTempPath()) 'WhiteFog-HitReactionRegression')
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$output = [IO.Directory]::CreateDirectory($OutputPath).FullName
$logFile = Join-Path $output ('hit-reaction-{0}.log' -f [Guid]::NewGuid().ToString('N'))
$argsList = @(
    '-batchmode', '-force-d3d11',
    '-projectPath', ('"{0}"' -f $project),
    '-executeMethod', 'WhiteFog.Tests.HitReactionRegression.Run',
    '-logFile', ('"{0}"' -f $logFile)
)
$proc = Start-Process -FilePath $editor -ArgumentList $argsList -WindowStyle Hidden -PassThru
try {
    if (!$proc.WaitForExit(900000)) {
        $proc.Kill()
        $proc.WaitForExit()
        throw "HitReactionRegression timed out. See $logFile"
    }
    $lines = Select-String -LiteralPath $logFile -Pattern '^HIT_REGRESSION ' -ErrorAction SilentlyContinue
    $lines.Line
    if ($proc.ExitCode -ne 0 -or !($lines.Line -match '^HIT_REGRESSION PASS assertions=[1-9][0-9]* leakedRefCounts=0$')) {
        throw "HitReactionRegression failed (ExitCode=$($proc.ExitCode)). See $logFile"
    }
} finally {
    $proc.Dispose()
}
