#Requires -Version 5.1
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'install-files.ps1')
[xml] $project = Get-Content -LiteralPath (Join-Path $repo 'src\PaneDock.App\PaneDock.App.csproj') -Raw
$version = $project.Project.PropertyGroup.Version
$setup = Join-Path $repo "build\Installer\PaneDock-Setup-V$version.exe"
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($setup).ProductVersion -ne $version) {
    throw 'Setup product version does not match the PaneDock project.'
}
$menu = @('invalid', '0') | & $setup
if ($LASTEXITCODE -ne 0 -or ($menu -join [Environment]::NewLine) -notmatch '(?s)1\. Install.*2\. Modify.*3\. Uninstall.*Enter 0, 1, 2 or 3') {
    throw 'Setup did not show all actions or recover from an invalid selection.'
}

foreach ($setupAction in @('install', 'modify')) {
    $setupWhatIf = (& $setup $setupAction --what-if) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0 -or $setupWhatIf -notmatch 'Everything') {
        throw "Setup $setupAction --what-if did not succeed or mention Everything handling. Output: $setupWhatIf"
    }
}
$uninstallWhatIf = (& $setup uninstall --what-if) -join [Environment]::NewLine
if ($LASTEXITCODE -ne 0) {
    throw "Setup uninstall --what-if failed. Output: $uninstallWhatIf"
}
$whatIfDirectory = Join-Path ([IO.Path]::GetTempPath()) ('PaneDock-WhatIf-' + [guid]::NewGuid().ToString('N'))
$existingRoot = Get-PaneDockRegisteredRoot
if ($existingRoot -and (Test-Path -LiteralPath (Join-Path $existingRoot $script:PaneDockManifestName) -PathType Leaf)) {
    $whatIfDirectory = $existingRoot
}
$skipOutput = (& (Join-Path $repo 'install.ps1') -InstallDirectory $whatIfDirectory -SkipEverything -WhatIf 4>&1 6>&1) -join [Environment]::NewLine
if ($LASTEXITCODE -ne 0 -or $skipOutput -match 'install Everything') {
    throw "install.ps1 -SkipEverything -WhatIf unexpectedly mentioned installing Everything. Output: $skipOutput"
}

Add-Type -AssemblyName System.IO.Compression
$assembly = [Reflection.Assembly]::LoadFile($setup)
$archive = [IO.Compression.ZipArchive]::new($assembly.GetManifestResourceStream('payload.zip'))
try {
    $notices = @{
        'LICENSE' = 'LICENSE'
        'THIRD-PARTY-NOTICES.txt' = 'THIRD-PARTY-NOTICES.txt'
        'Everything.LICENSE.txt' = 'src\PaneDock.App\Native\Everything.LICENSE.txt'
    }
    foreach ($name in $notices.Keys) {
        $entry = $archive.GetEntry($name)
        if (-not $entry) { throw "Missing setup notice: $name" }
        $reader = [IO.StreamReader]::new($entry.Open())
        try {
            if ($reader.ReadToEnd() -cne [IO.File]::ReadAllText((Join-Path $repo $notices[$name]))) {
                throw "Setup contains an outdated notice: $name"
            }
        }
        finally { $reader.Dispose() }
    }
    foreach ($name in @('PaneDock.exe', 'Everything64.dll')) {
        if (-not $archive.GetEntry($name)) { throw "Missing setup binary: $name" }
    }
}
finally { $archive.Dispose() }

$everythingStream = $assembly.GetManifestResourceStream($script:EverythingInstallerName)
if (-not $everythingStream) {
    throw "Missing embedded Everything installer resource: $($script:EverythingInstallerName)"
}
try {
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        $actualHash = ([BitConverter]::ToString($sha256.ComputeHash($everythingStream)) -replace '-', '').ToLowerInvariant()
    }
    finally { $sha256.Dispose() }
    if ($actualHash -ne $script:EverythingInstallerSha256) {
        throw "Embedded Everything installer hash mismatch: $actualHash"
    }
}
finally { $everythingStream.Dispose() }

if ((Resolve-EverythingExecutablePath '"C:\Program Files\Everything\Everything.exe",0') -ne 'C:\Program Files\Everything\Everything.exe') {
    throw 'Resolve-EverythingExecutablePath failed on quoted icon path.'
}
if ((Resolve-EverythingExecutablePath '"C:\Program Files\Everything\Everything.exe" -svc') -ne 'C:\Program Files\Everything\Everything.exe') {
    throw 'Resolve-EverythingExecutablePath failed on service ImagePath.'
}
if ((Resolve-EverythingExecutablePath 'D:\Tools\Everything\Everything.exe -startup') -ne 'D:\Tools\Everything\Everything.exe') {
    throw 'Resolve-EverythingExecutablePath failed on unquoted command line.'
}

$tempProbe = Join-Path ([IO.Path]::GetTempPath()) ('PaneDock-EverythingProbe-' + [guid]::NewGuid().ToString('N'))
$testRegPath = 'HKCU:\Software\PaneDock-Test-' + [guid]::NewGuid().ToString('N')
try {
    New-Item -ItemType Directory -Path $tempProbe -Force | Out-Null
    $probeExe = Join-Path $tempProbe 'Everything.exe'
    if (Test-EverythingInstallerHash $probeExe) {
        throw 'Test-EverythingInstallerHash should return false for missing file.'
    }
    [IO.File]::WriteAllText($probeExe, 'dummy')
    if (Test-EverythingInstallerHash $probeExe) {
        throw 'Test-EverythingInstallerHash should return false for non-matching file.'
    }

    $missing = Get-EverythingInstallation -RegistryPaths @($testRegPath) -CandidatePaths @((Join-Path $tempProbe 'Missing\Everything.exe')) -SkipRuntimeChecks
    if ($missing.Installed -or $missing.FoundLite) {
        throw 'Get-EverythingInstallation falsely detected Everything.'
    }

    New-Item -Path $testRegPath -Force | Out-Null
    New-ItemProperty -Path $testRegPath -Name DisplayName -Value 'Everything 1.4.1.1032 (x64) Lite' -PropertyType String -Force | Out-Null
    New-ItemProperty -Path $testRegPath -Name InstallLocation -Value $tempProbe -PropertyType String -Force | Out-Null
    $lite = Get-EverythingInstallation -RegistryPaths @($testRegPath) -CandidatePaths @($probeExe) -SkipRuntimeChecks
    if ($lite.Installed -or -not $lite.FoundLite) {
        throw 'Get-EverythingInstallation failed to reject Everything Lite.'
    }

    Set-ItemProperty -Path $testRegPath -Name DisplayName -Value 'Everything 1.4.1.1032 (x64)' -Force
    $standard = Get-EverythingInstallation -RegistryPaths @($testRegPath) -CandidatePaths @() -SkipRuntimeChecks
    if (-not $standard.Installed -or $standard.ExecutablePath -ne $probeExe) {
        throw 'Get-EverythingInstallation failed to detect standard Everything from registry.'
    }

    $directoryHit = Get-EverythingInstallation -RegistryPaths @() -CandidatePaths @($probeExe) -SkipRuntimeChecks
    if (-not $directoryHit.Installed -or $directoryHit.Source -ne 'Directory') {
        throw 'Get-EverythingInstallation failed to detect Everything from directory candidate.'
    }

    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $dummySource = Join-Path $tempProbe 'PaneDockTestDummy.cs'
    $dummyExe = Join-Path $tempProbe 'PaneDockTestDummy.exe'
    [IO.File]::WriteAllText($dummySource, 'using System.Threading; static class P { static void Main() { Thread.Sleep(60000); } }')
    & $compiler /nologo /target:exe "/out:$dummyExe" $dummySource
    if ($LASTEXITCODE -ne 0) { throw 'Failed to compile dummy test process.' }

    $dummyProcess = Start-Process -FilePath $dummyExe -PassThru
    try {
        $otherDirCount = Stop-PaneDockProcesses -TargetDirectory (Join-Path $tempProbe 'other') -ProcessName 'PaneDockTestDummy' -GracefulTimeoutSeconds 0
        if ($otherDirCount -ne 0 -or $dummyProcess.HasExited) {
            throw 'Stop-PaneDockProcesses stopped a process outside TargetDirectory.'
        }

        $closedCount = Stop-PaneDockProcesses -TargetDirectory $tempProbe -ProcessName 'PaneDockTestDummy' -GracefulTimeoutSeconds 0
        if ($closedCount -ne 1) {
            throw "Expected Stop-PaneDockProcesses to close 1 process, got $closedCount."
        }
        $relaunched = Start-PaneDockExecutable -InstallDirectory $tempProbe -ExecutableName 'PaneDockTestDummy.exe'
        if (-not $relaunched -or $relaunched.HasExited) {
            throw 'Start-PaneDockExecutable failed to relaunch the executable.'
        }
        try {
            $reclosedCount = Stop-PaneDockProcesses -TargetDirectory $tempProbe -ProcessName 'PaneDockTestDummy' -GracefulTimeoutSeconds 0
            if ($reclosedCount -ne 1) {
                throw "Expected Stop-PaneDockProcesses to close relaunched process, got $reclosedCount."
            }
        }
        finally {
            $relaunched.Dispose()
        }
        Remove-Item -LiteralPath $dummyExe -Force
    }
    finally {
        if (-not $dummyProcess.HasExited) {
            Stop-Process -Id $dummyProcess.Id -Force -ErrorAction SilentlyContinue
            $dummyProcess.WaitForExit(3000) | Out-Null
        }
        $dummyProcess.Dispose()
    }

    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PaneDockTestDirLock {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(IntPtr hObject);
}
'@
    $targetInstall = Join-Path $tempProbe 'TargetInstall'
    $stagingInstall = Join-Path $tempProbe 'StagingInstall'
    $backupInstall = Join-Path $tempProbe 'BackupInstall'
    New-Item -ItemType Directory -Path (Join-Path $targetInstall 'sub') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $stagingInstall 'sub') -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $targetInstall 'old.txt'), 'old')
    [IO.File]::WriteAllText((Join-Path $targetInstall 'sub\old-sub.txt'), 'old')
    [IO.File]::WriteAllText((Join-Path $stagingInstall 'new.txt'), 'new')
    [IO.File]::WriteAllText((Join-Path $stagingInstall 'sub\new-sub.txt'), 'new')

    # Hold a directory handle without FILE_SHARE_DELETE, matching Explorer/shell cwd locks.
    $dirHandle = [PaneDockTestDirLock]::CreateFile($targetInstall, 0x00100000, 3, [IntPtr]::Zero, 3, 0x02000000, [IntPtr]::Zero)
    if ($dirHandle -eq [IntPtr](-1)) { throw 'Failed to open directory lock handle for test.' }
    try {
        $usedBackup = Move-PaneDockStagingToTarget -StagingDirectory $stagingInstall -InstallDirectory $targetInstall -BackupDirectory $backupInstall
        if ($usedBackup -ne $backupInstall) { throw 'Expected backup directory path from Move-PaneDockStagingToTarget.' }
        if ((Test-Path -LiteralPath (Join-Path $targetInstall 'old.txt')) -or
            -not (Test-Path -LiteralPath (Join-Path $targetInstall 'new.txt')) -or
            -not (Test-Path -LiteralPath (Join-Path $targetInstall 'sub\new-sub.txt'))) {
            throw 'In-place replacement under locked root directory did not produce expected target contents.'
        }
        if (-not (Test-Path -LiteralPath (Join-Path $backupInstall 'old.txt'))) {
            throw 'Expected old contents to be preserved in backup directory.'
        }
    }
    finally {
        [void] [PaneDockTestDirLock]::CloseHandle($dirHandle)
    }
}
finally {
    if (Test-Path -LiteralPath $testRegPath) { Remove-Item -LiteralPath $testRegPath -Recurse -Force }
    if (Test-Path -LiteralPath $tempProbe) { Remove-Item -LiteralPath $tempProbe -Recurse -Force }
}

Write-Host 'Setup version, menu, Everything bundle, detection, process close, locked-root update, and distribution notices passed.'
