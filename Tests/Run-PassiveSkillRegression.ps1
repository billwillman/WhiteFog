[CmdletBinding()]
param(
    [string] $EditorPath = 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
$tempRoot = [IO.Path]::GetFullPath($env:TEMP)
$mirror = [IO.DirectoryInfo]::new([IO.Path]::Combine($tempRoot, 'PassiveFullGate'))
if ($mirror.Exists) { throw "The isolated mirror already exists at $($mirror.FullName)" }
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$logs = [IO.Directory]::CreateDirectory((Join-Path $tempRoot ('PassiveRegressionLogs-' + [Guid]::NewGuid().ToString('N'))))
function Copy-Tree([string] $from, [string] $to) {
    robocopy $from $to /E /XJ /MT:8 /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Failed copying $from ($LASTEXITCODE)" }
}
$mirror.Create()
try {
    foreach ($name in 'Assets','Packages','ProjectSettings','Tests') {
        Copy-Tree (Join-Path $source $name) (Join-Path $mirror.FullName $name)
    }
    # Embedded file dependencies outside Packages retain their relative location.
    $packages = Join-Path $source 'Packages'
    $manifest = Get-Content -Raw -LiteralPath (Join-Path $packages 'manifest.json') | ConvertFrom-Json
    foreach ($dependency in $manifest.dependencies.PSObject.Properties) {
        if ($dependency.Value -notlike 'file:*') { continue }
        $rel = $dependency.Value.Substring(5)
        $from = [IO.Path]::GetFullPath((Join-Path $packages $rel))
        $to = [IO.Path]::GetFullPath((Join-Path (Join-Path $mirror.FullName 'Packages') $rel))
        if (!$to.StartsWith($mirror.FullName + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Dependency outside project: $rel" }
        if (![IO.Directory]::Exists($to)) { Copy-Tree $from $to }
    }
    foreach ($suite in @(
        @('OrbitProjectileRegression','^ORBIT_PROJECTILE_REGRESSION PASS assertions=\d+ leakedRefCounts=0$'),
        @('TargetCountRegression','^TARGET_COUNT_REGRESSION PASS assertions=\d+ leakedRefCounts=0$'),
        @('BuffAndPassiveVariableRegression','^BUFF_DYNAMIC_VARIABLES_REGRESSION PASS assertions=\d+ leakedRefCounts=0$'),
        @('PassiveSkillRegression','^PASSIVE_REGRESSION PASS assertions=\d+ leakedRefCounts=0$'),
        @('HitReactionRegression','^HIT_REGRESSION PASS assertions=[1-9]\d* leakedRefCounts=0$'),
        @('AllSkillsAsyncRegression','^ALL_SKILLS_ASYNC_REGRESSION PASS skills=(\d+)/\1 .*leakedRefCounts=0\b')
    )) {
        $log = Join-Path $logs.FullName ($suite[0] + '.log')
        $arguments = @('-batchmode','-force-d3d11','-projectPath',('"{0}"' -f $mirror.FullName),
            '-executeMethod',('SoftKitty.Tests.{0}.RunFromCommandLine' -f $suite[0]),'-logFile',('"{0}"' -f $log))
        $process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
        try {
            if (!$process.WaitForExit(1200000)) { $process.Kill(); $process.WaitForExit(); throw "Suite timeout. See $log" }
            $result = Select-String -LiteralPath $log -Pattern $suite[1]
            if ($process.ExitCode -ne 0 -or !$result) {
                Select-String -LiteralPath $log -Pattern 'error CS|REGRESSION FAIL' | Select-Object -Last 15 | ForEach-Object { $_.Line }
                Get-Content -LiteralPath $log -Tail 30 | Where-Object { $_.Length -lt 500 }
                throw "Suite failed: $($suite[0])"
            }
            $result.Line
        } finally { $process.Dispose() }
    }
} finally {
    $mirror.Refresh()
    if ($mirror.Exists) {
        if ($mirror.Parent.FullName -ne $tempRoot -or $mirror.Name -ne 'PassiveFullGate' -or
            ($mirror.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected mirror path' }
        foreach ($file in $mirror.EnumerateFiles('*', [IO.SearchOption]::AllDirectories)) {
            if ($file.IsReadOnly) { $file.IsReadOnly = $false }
        }
        $mirror.Delete($true)
    }
    $logs.Refresh()
    if ($logs.Exists) {
        if ($logs.Parent.FullName -ne $tempRoot -or $logs.Name -notmatch '^PassiveRegressionLogs-[0-9a-f]{32}$' -or
            ($logs.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected log directory' }
        $logs.Delete($true)
    }
}
