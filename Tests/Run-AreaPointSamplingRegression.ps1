[CmdletBinding()]
param(
    [string] $EditorPath = 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
$tempRoot = [IO.Path]::GetFullPath($env:TEMP)
$mirror = [IO.DirectoryInfo]::new([IO.Path]::Combine($tempRoot, 'AreaPointSamplingGate'))
if ($mirror.Exists) { throw "The isolated mirror already exists at $($mirror.FullName)" }
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$logs = [IO.Directory]::CreateDirectory((Join-Path $tempRoot ('AreaPointSamplingLogs-' + [Guid]::NewGuid().ToString('N'))))

function Copy-Tree([string] $from, [string] $to) {
    robocopy $from $to /E /XJ /MT:8 /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Failed copying $from ($LASTEXITCODE)" }
}

$mirror.Create()
try {
    foreach ($name in 'Assets','Packages','ProjectSettings','Tests') {
        Copy-Tree (Join-Path $source $name) (Join-Path $mirror.FullName $name)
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

    $log = Join-Path $logs.FullName 'AreaPointSamplingRegression.log'
    $arguments = @(
        '-batchmode', '-force-d3d11',
        '-projectPath', ('"{0}"' -f $mirror.FullName),
        '-executeMethod', 'SoftKitty.Tests.AreaPointSamplingRegression.RunFromCommandLine',
        '-logFile', ('"{0}"' -f $log)
    )
    $process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit(900000)) { $process.Kill(); $process.WaitForExit(); throw "AreaPointSamplingRegression timed out. See $log" }
        $result = Select-String -LiteralPath $log -Pattern '^AreaPointSamplingRegression PASS assertions=\d+ legacyCoroutines=0$'
        if ($process.ExitCode -ne 0 -or !$result) {
            Select-String -LiteralPath $log -Pattern 'error CS|AreaPointSamplingRegression FAIL|Exception' -Context 0,12 | Select-Object -Last 25 | ForEach-Object { $_.ToString() }
            Get-Content -LiteralPath $log -Tail 35 | Where-Object { $_.Length -lt 500 }
            throw 'Suite failed: AreaPointSamplingRegression'
        }
        $result.Line
    } finally {
        $process.Dispose()
    }
} finally {
    $mirror.Refresh()
    if ($mirror.Exists) {
        if ($mirror.Parent.FullName -ne $tempRoot -or $mirror.Name -ne 'AreaPointSamplingGate' -or
            ($mirror.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected mirror path' }
        foreach ($file in $mirror.EnumerateFiles('*', [IO.SearchOption]::AllDirectories)) {
            if ($file.IsReadOnly) { $file.IsReadOnly = $false }
        }
        $mirror.Delete($true)
    }
    $logs.Refresh()
    if ($logs.Exists) {
        if ($logs.Parent.FullName -ne $tempRoot -or $logs.Name -notmatch '^AreaPointSamplingLogs-[0-9a-f]{32}$' -or
            ($logs.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected log path' }
        $logs.Delete($true)
    }
}
