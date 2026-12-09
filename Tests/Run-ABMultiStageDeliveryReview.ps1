[CmdletBinding()]
param(
    [string] $EditorPath = 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
$tempRoot = [IO.Path]::GetFullPath($env:TEMP)
$mirrorName = 'ABGraphValidation-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$mirror = [IO.DirectoryInfo]::new([IO.Path]::Combine($tempRoot, $mirrorName))
if ($mirror.Exists) { throw "The isolated mirror already exists at $($mirror.FullName)" }
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$logs = [IO.Directory]::CreateDirectory((Join-Path $tempRoot ('ABMultiStageLogs-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))))

function Copy-Tree([string] $from, [string] $to) {
    robocopy $from $to /E /XJ /MT:8 /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Failed copying $from ($LASTEXITCODE)" }
}

function Invoke-BatchMethod([string] $methodName, [string] $logName, [string] $passPattern) {
    $log = Join-Path $logs.FullName $logName
    $arguments = @(
        '-batchmode', '-force-d3d11',
        '-projectPath', ('"{0}"' -f $mirror.FullName),
        '-executeMethod', $methodName,
        '-logFile', ('"{0}"' -f $log)
    )
    $process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit(900000)) {
            $process.Kill()
            $process.WaitForExit()
            throw "$methodName timed out. See $log"
        }
        $result = Select-String -LiteralPath $log -Pattern $passPattern
        if ($process.ExitCode -ne 0 -or !$result) {
            Write-Host "=== Error / Exception lines from $logName ==="
            Select-String -LiteralPath $log -Pattern 'error CS|FAIL|Exception' -Context 0,10 | Select-Object -Last 30 | ForEach-Object { $_.ToString() }
            throw "Suite failed: $methodName (exit=$($process.ExitCode)). Log: $log"
        }
        return $result.Line
    } finally {
        $process.Dispose()
    }
}

$mirror.Create()
try {
    $folders = @('Assets','Packages','ProjectSettings')
    $editorRunning = Get-Process -Name 'Tuanjie' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*\Editor\Tuanjie.exe' }
    if (-not $editorRunning -and (Test-Path -LiteralPath (Join-Path $source 'Library'))) {
        $folders += 'Library'
    }
    foreach ($name in $folders) {
        Copy-Tree (Join-Path $source $name) (Join-Path $mirror.FullName $name)
    }
    if ($editorRunning -and (Test-Path -LiteralPath (Join-Path $source 'Library\PackageCache'))) {
        Copy-Tree (Join-Path $source 'Library\PackageCache') (Join-Path $mirror.FullName 'Library\PackageCache')
    }

    $vsGit = Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\*\*\Common7\IDE\CommonExtensions\Microsoft\TeamFoundation\Team Explorer\Git\cmd\git.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($vsGit -and -not (Get-Command git -ErrorAction SilentlyContinue)) {
        $env:PATH = "$($vsGit.DirectoryName);$env:PATH"
    }
    $mirrorManifestPath = Join-Path $mirror.FullName 'Packages\manifest.json'
    $mirrorManifest = Get-Content -Raw -LiteralPath $mirrorManifestPath | ConvertFrom-Json
    $gitDepsToRemove = @($mirrorManifest.dependencies.PSObject.Properties | Where-Object { $_.Value -like 'https://*.git*' } | Select-Object -ExpandProperty Name)
    if ($gitDepsToRemove.Count -gt 0) {
        foreach ($depName in $gitDepsToRemove) { $mirrorManifest.dependencies.PSObject.Properties.Remove($depName) }
        [IO.File]::WriteAllText($mirrorManifestPath, ($mirrorManifest | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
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

    New-Item -ItemType Directory -Force -Path (Join-Path $mirror.FullName 'Logs') | Out-Null

    $line1 = Invoke-BatchMethod 'ResourceBuildGraph.Tests.ABMultiStageDeliveryReview.RunFromCommandLine' 'ABMultiStageDeliveryReview.log' '^ABMultiStageDeliveryReview PASS assertions=\d+$'
    Write-Output $line1

    $line2 = Invoke-BatchMethod 'ResourceBuildGraph.Tests.ABGraphReview.RunConnections' 'ABGraphConnectionsReview.log' '^ABGraphConnectionsReview PASS: \d+$'
    Write-Output $line2

    $line3 = Invoke-BatchMethod 'ResourceBuildGraph.Tests.ABOutputBranchesReview.Run' 'ABOutputBranchesReview.log' 'ABOutputBranchesReview'
    Write-Output $line3

    $line4 = Invoke-BatchMethod 'ResourceBuildGraph.Tests.ABPreviewReview.Run' 'ABPreviewReview.log' '^ABPreviewReview PASS: \d+$'
    Write-Output $line4

    foreach ($metaRel in @(
        'Assets\3rd\ResLib\AutoUpdate\AutoUpdateMaintenanceStates.cs.meta',
        'Assets\3rd\ResLib\BuildGraph\Editor\ABBuildGraphWindow.Comments.cs.meta',
        'Assets\3rd\ResLib\BuildGraph\Editor\ABFieldHelpWindow.cs.meta',
        'Assets\3rd\ResLib\BuildGraph\Editor\ABLoginCollectionTracker.cs.meta',
        'Assets\3rd\ResLib\BuildGraph\Editor\ABWeixinMiniGameSetup.cs.meta',
        'Assets\3rd\ResLib\BuildGraph\Editor\Tests\ABMultiStageDeliveryReview.cs.meta'
    )) {
        $srcMeta = Join-Path $mirror.FullName $metaRel
        $dstMeta = Join-Path $source $metaRel
        if ((Test-Path -LiteralPath $srcMeta) -and !(Test-Path -LiteralPath $dstMeta)) {
            Copy-Item -LiteralPath $srcMeta -Destination $dstMeta -Force
        }
    }
} finally {
    $mirror.Refresh()
    if ($mirror.Exists) {
        if ($mirror.Parent.FullName -ne $tempRoot -or !$mirror.Name.StartsWith('ABGraphValidation-') -or
            ($mirror.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected mirror path' }
        foreach ($file in $mirror.EnumerateFiles('*', [IO.SearchOption]::AllDirectories)) {
            if ($file.IsReadOnly) { $file.IsReadOnly = $false }
        }
        Remove-Item -LiteralPath $mirror.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
}
