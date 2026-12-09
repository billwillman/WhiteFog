[CmdletBinding()]
param(
    [string] $EditorPath = 'F:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $EditorPath)) {
    $alt = 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
    if (Test-Path -LiteralPath $alt) { $EditorPath = $alt }
}
$source = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
$tempRoot = [IO.Path]::GetFullPath($env:TEMP)
$mirror = [IO.DirectoryInfo]::new([IO.Path]::Combine($tempRoot, 'UnifiedTagRulesGate'))
if ($mirror.Exists) { throw "The isolated mirror already exists at $($mirror.FullName)" }
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$logs = [IO.Directory]::CreateDirectory((Join-Path $tempRoot ('UnifiedTagRulesLogs-' + [Guid]::NewGuid().ToString('N'))))

function Copy-Tree([string] $from, [string] $to) {
    robocopy $from $to /E /XJ /MT:8 /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Failed copying $from ($LASTEXITCODE)" }
}

$mirror.Create()
try {
    $folders = @('Assets','Packages','ProjectSettings','Tests')
    foreach ($name in $folders) {
        Copy-Tree (Join-Path $source $name) (Join-Path $mirror.FullName $name)
    }
    $projectLocked = Test-Path -LiteralPath (Join-Path $source 'Temp\UnityLockfile')
    if (-not $projectLocked -and (Test-Path -LiteralPath (Join-Path $source 'Library'))) {
        robocopy (Join-Path $source 'Library') (Join-Path $mirror.FullName 'Library') /E /XJ /MT:16 /R:1 /W:1 /XD "ABGraphValidation*" "H5ActivityPreview" "PlayerDataCache" "Search" /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Failed copying Library ($LASTEXITCODE)" }
    }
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

    $log = Join-Path $logs.FullName 'SkillUnifiedTagRulesRegression.log'
    $arguments = @(
        '-batchmode', '-force-d3d11',
        '-projectPath', ('"{0}"' -f $mirror.FullName),
        '-executeMethod', 'SoftKitty.Tests.SkillUnifiedTagRulesRegression.RunFromCommandLine',
        '-logFile', ('"{0}"' -f $log)
    )
    $process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit(900000)) { $process.Kill(); $process.WaitForExit(); throw "SkillUnifiedTagRulesRegression timed out. See $log" }
        $result = Select-String -LiteralPath $log -Pattern '^\[SkillUnifiedTagRulesRegression\] FULL SUITE PASS \(\d+ assertions, LegacyCoroutineLaunchCount=0\)$'
        if ($process.ExitCode -ne 0 -or !$result) {
            Select-String -LiteralPath $log -Pattern 'error CS|\[SkillUnifiedTagRulesRegression\] FAIL|Exception' -Context 0,12 | Select-Object -Last 25 | ForEach-Object { $_.ToString() }
            Get-Content -LiteralPath $log -Tail 35 | Where-Object { $_.Length -lt 500 }
            throw 'Suite failed: SkillUnifiedTagRulesRegression'
        }
        foreach ($metaRel in @(
            'Assets\CombatFramework\GameplayTags\Runtime\SkillTagRules.cs.meta',
            'Assets\CombatFramework\SkillWorkbench\Editor\SkillTagRulesGui.cs.meta',
            'Assets\Tests\Editor\SkillUnifiedTagRulesRegression.cs.meta'
        )) {
            $srcMeta = Join-Path $mirror.FullName $metaRel
            $dstMeta = Join-Path $source $metaRel
            if ((Test-Path -LiteralPath $srcMeta) -and !(Test-Path -LiteralPath $dstMeta)) {
                Copy-Item -LiteralPath $srcMeta -Destination $dstMeta -Force
            }
        }
        $result.Line
    } finally {
        $process.Dispose()
    }
} finally {
    $mirror.Refresh()
    if ($mirror.Exists) {
        if ($mirror.Parent.FullName -ne $tempRoot -or $mirror.Name -ne 'UnifiedTagRulesGate' -or
            ($mirror.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected mirror path' }
        foreach ($file in $mirror.EnumerateFiles('*', [IO.SearchOption]::AllDirectories)) {
            if ($file.IsReadOnly) { $file.IsReadOnly = $false }
        }
        $mirror.Delete($true)
    }
    $logs.Refresh()
    if ($logs.Exists) {
        if ($logs.Parent.FullName -ne $tempRoot -or $logs.Name -notmatch '^UnifiedTagRulesLogs-[0-9a-f]{32}$' -or
            ($logs.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected log path' }
        $logs.Delete($true)
    }
}
