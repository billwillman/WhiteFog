[CmdletBinding()]
param(
    [string] $EditorPath = 'C:\Program Files\Tuanjie 2022.3.62t11\Editor\Tuanjie.exe'
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
$tempRoot = [IO.Path]::GetFullPath($env:TEMP)
$mirror = [IO.DirectoryInfo]::new([IO.Path]::Combine($tempRoot, 'SkillFormulaBranchGate'))
if ($mirror.Exists) { throw "The isolated mirror already exists at $($mirror.FullName)" }
$editor = (Resolve-Path -LiteralPath $EditorPath).Path
$logs = [IO.Directory]::CreateDirectory((Join-Path $tempRoot ('SkillFormulaBranchLogs-' + [Guid]::NewGuid().ToString('N'))))

function Copy-Tree([string] $from, [string] $to) {
    robocopy $from $to /E /XJ /MT:8 /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Failed copying $from ($LASTEXITCODE)" }
}

$mirror.Create()
try {
    $folders = @('Assets','Packages','ProjectSettings','Tests')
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

    $log = Join-Path $logs.FullName 'SkillFormulaBranchRegression.log'
    $arguments = @(
        '-batchmode', '-force-d3d11',
        '-projectPath', ('"{0}"' -f $mirror.FullName),
        '-executeMethod', 'SoftKitty.Tests.SkillFormulaBranchRegression.RunFromCommandLine',
        '-logFile', ('"{0}"' -f $log)
    )
    $process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit(900000)) { $process.Kill(); $process.WaitForExit(); throw "SkillFormulaBranchRegression timed out. See $log" }
        $result = Select-String -LiteralPath $log -Pattern '^SkillFormulaBranchRegression PASS assertions=\d+ legacyCoroutines=0$'
        if ($process.ExitCode -ne 0 -or !$result) {
            Select-String -LiteralPath $log -Pattern 'error CS|SkillFormulaBranchRegression FAIL|Exception' -Context 0,12 | Select-Object -Last 25 | ForEach-Object { $_.ToString() }
            Get-Content -LiteralPath $log -Tail 40 | Where-Object { $_.Length -lt 500 }
            throw 'Suite failed: SkillFormulaBranchRegression'
        }
        foreach ($metaRel in @(
            'Assets\Tests\Editor\SkillFormulaBranchRegression.cs.meta'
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
        if ($mirror.Parent.FullName -ne $tempRoot -or $mirror.Name -ne 'SkillFormulaBranchGate' -or
            ($mirror.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected mirror path' }
        foreach ($file in $mirror.EnumerateFiles('*', [IO.SearchOption]::AllDirectories)) {
            if ($file.IsReadOnly) { $file.IsReadOnly = $false }
        }
        $mirror.Delete($true)
    }
    $logs.Refresh()
    if ($logs.Exists) {
        if ($logs.Parent.FullName -ne $tempRoot -or $logs.Name -notmatch '^SkillFormulaBranchLogs-[0-9a-f]{32}$' -or
            ($logs.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected log path' }
        $logs.Delete($true)
    }
}
