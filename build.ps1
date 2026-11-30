param(
    [switch]$Test,
    [string]$OutputDirectory = 'dist'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = $PSScriptRoot
$compilerCandidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$compiler = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $compiler) {
    throw 'The .NET Framework C# compiler was not found. Enable or install .NET Framework 4.x on Windows, then try again.'
}

$sourceDirectory = Join-Path $projectRoot 'src'
$sources = @(Get-ChildItem -LiteralPath $sourceDirectory -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) {
    throw 'No C# source files were found in src.'
}

$distributionDirectory = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($projectRoot, $OutputDirectory))
[System.IO.Directory]::CreateDirectory($distributionDirectory) | Out-Null
$executable = Join-Path $distributionDirectory 'TimeTrace.exe'
$references = @(
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Web.Extensions.dll'
)
$commonArguments = @('/nologo', '/utf8output', '/codepage:65001', '/langversion:5', '/optimize+', '/platform:anycpu') + $references
$compileArguments = $commonArguments + @('/target:winexe', ('/out:' + $executable))

$manifest = Join-Path $sourceDirectory 'app.manifest'
if (Test-Path -LiteralPath $manifest) {
    $compileArguments += '/win32manifest:' + $manifest
}
$icon = Join-Path $projectRoot 'assets\TimeTrace.ico'
if (Test-Path -LiteralPath $icon) {
    $compileArguments += '/win32icon:' + $icon
}

Write-Host 'Building TimeTrace...'
& $compiler @compileArguments @sources
if ($LASTEXITCODE -ne 0) {
    throw ('Application compilation failed with exit code ' + $LASTEXITCODE + '. Close a running TimeTrace instance if its executable is locked.')
}
Write-Host ('Built: ' + $executable)

if ($Test) {
    $buildDirectory = Join-Path $projectRoot 'build'
    [System.IO.Directory]::CreateDirectory($buildDirectory) | Out-Null
    $testExecutable = Join-Path $buildDirectory 'StorageTests.exe'
    $testSources = @(
        (Join-Path $sourceDirectory 'Storage.cs'),
        (Join-Path $projectRoot 'tests\StorageTests.cs')
    )
    foreach ($testSource in $testSources) {
        if (-not (Test-Path -LiteralPath $testSource)) {
            throw ('Test source not found: ' + $testSource)
        }
    }
    $testArguments = $commonArguments + @('/target:exe', ('/out:' + $testExecutable))
    Write-Host 'Building storage tests...'
    & $compiler @testArguments @testSources
    if ($LASTEXITCODE -ne 0) {
        throw ('Test compilation failed with exit code ' + $LASTEXITCODE + '.')
    }

    # Tests use their own directory and never touch the application's Data folder.
    $testDataDirectory = Join-Path $buildDirectory ('test-data-' + [Guid]::NewGuid().ToString('N'))
    [System.IO.Directory]::CreateDirectory($testDataDirectory) | Out-Null
    Write-Host ('Running tests in: ' + $testDataDirectory)
    & $testExecutable $testDataDirectory
    if ($LASTEXITCODE -ne 0) {
        throw ('Storage tests failed with exit code ' + $LASTEXITCODE + '. Test data is preserved in ' + $testDataDirectory)
    }
    Write-Host 'Storage tests passed.'
}

Write-Host ('Done. Open ' + $executable + ' to start the application. Existing Data files are preserved.')
