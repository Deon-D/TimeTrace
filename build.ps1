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
    $integrationSources = @($sources | Where-Object { [System.IO.Path]::GetFileName($_) -ne 'Program.cs' } | ForEach-Object { 'src\' + [System.IO.Path]::GetFileName($_) }) + @('tests\PomodoroIntegrationTests.cs')
    $notesIntegrationSources = @($sources | Where-Object { [System.IO.Path]::GetFileName($_) -ne 'Program.cs' } | ForEach-Object { 'src\' + [System.IO.Path]::GetFileName($_) }) + @('tests\NotesIntegrationTests.cs')
    $suites = @(
        @{ Name='StorageTests'; Sources=@('src\Storage.cs','src\LocalFileScope.cs','tests\StorageTests.cs') },
        @{ Name='SingleInstanceTests'; Sources=@('src\SingleInstance.cs','tests\SingleInstanceTests.cs') },
        @{ Name='PrivacyTests'; Sources=@('src\Storage.cs','src\LocalFileScope.cs','src\AppPaths.cs','tests\PrivacyTests.cs') },
        @{ Name='UpdateTests'; Sources=@('src\UpdateService.cs','src\SingleInstance.cs','src\LocalFileScope.cs','src\AssemblyInfo.cs','tests\UpdateTests.cs') },
        @{ Name='TaskTraceViewTests'; Sources=@('src\Storage.cs','src\LocalFileScope.cs','src\Theme.cs','src\TaskTraceView.cs','src\TaskHistoryText.cs','src\TaskProgressDialog.cs','src\TaskDetailsDialog.cs','tests\TaskTraceViewTests.cs') },
        @{ Name='RecurringTaskTests'; Sources=@('src\Storage.cs','src\LocalFileScope.cs','tests\RecurringTaskTests.cs') },
        @{ Name='PomodoroTests'; Sources=@('src\PomodoroTimer.cs','tests\PomodoroTests.cs') },
        @{ Name='PomodoroNoticeTests'; Sources=@('src\Storage.cs','src\LocalFileScope.cs','src\Theme.cs','src\PomodoroNotice.cs','tests\PomodoroNoticeTests.cs') },
        @{ Name='PomodoroIntegrationTests'; Sources=$integrationSources },
        @{ Name='NoteStorageTests'; Sources=@('src\Storage.cs','src\LocalFileScope.cs','tests\NoteStorageTests.cs') },
        @{ Name='NotesViewTests'; Sources=@('src\Storage.cs','src\LocalFileScope.cs','src\Theme.cs','src\NotesView.cs','tests\NotesViewTests.cs') },
        @{ Name='NotesIntegrationTests'; Sources=$notesIntegrationSources }
    )
    $failures = New-Object 'System.Collections.Generic.List[string]'
    foreach ($suite in $suites) {
        $testExecutable = Join-Path $buildDirectory ($suite.Name + '.exe')
        $testSources = @($suite.Sources | ForEach-Object { Join-Path $projectRoot $_ })
        foreach ($testSource in $testSources) {
            if (-not (Test-Path -LiteralPath $testSource)) { throw ('Test source not found: ' + $testSource) }
        }
        $testArguments = $commonArguments + @('/target:exe', ('/out:' + $testExecutable))
        Write-Host ('Building ' + $suite.Name + '...')
        & $compiler @testArguments @testSources
        if ($LASTEXITCODE -ne 0) { throw ($suite.Name + ' compilation failed with exit code ' + $LASTEXITCODE + '.') }

        # Each suite uses an isolated directory and never touches application Data.
        $testDataDirectory = Join-Path $buildDirectory ('test-data-' + [Guid]::NewGuid().ToString('N'))
        [System.IO.Directory]::CreateDirectory($testDataDirectory) | Out-Null
        Write-Host ('Running ' + $suite.Name + ' in: ' + $testDataDirectory)
        try {
            & $testExecutable $testDataDirectory
            if ($LASTEXITCODE -ne 0) { throw ('Exit code ' + $LASTEXITCODE) }
        } catch {
            $failures.Add($suite.Name + ': ' + $_.Exception.Message)
            Write-Warning ($suite.Name + ' did not pass. Its test data is preserved in ' + $testDataDirectory)
        }
    }
    if ($failures.Count -gt 0) { throw ($failures -join [Environment]::NewLine) }
    Write-Host 'All test suites passed.'
}

Write-Host ('Done. Open ' + $executable + ' to start the application. Existing Data files are preserved.')
