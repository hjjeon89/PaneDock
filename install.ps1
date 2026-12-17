#Requires -Version 5.1
<#
.SYNOPSIS
Builds and installs PaneDock for the current Windows user.
.DESCRIPTION
Uses an existing .NET 10+ SDK, or installs a private .NET 10 SDK if missing.
Publishes a self-contained Windows x64 build or installs a prebuilt -Package.
The default installation creates Start menu shortcuts and registers with Windows.
-BuildOnly publishes files without registration or shortcuts.
.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\install.ps1
.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\install.ps1 -InstallDirectory 'D:\Apps\PaneDock'
.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\install.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName = 'Source')]
param(
    [Parameter()]
    [ValidateNotNullOrEmpty()]
    [string] $InstallDirectory = (Join-Path $env:LOCALAPPDATA 'Programs\PaneDock'),
    [Parameter(ParameterSetName = 'Source')]
    [switch] $BuildOnly,
    [Parameter(Mandatory, ParameterSetName = 'Package')]
    [ValidateNotNullOrEmpty()]
    [string] $Package,
    [Parameter()]
    [string] $EverythingInstaller,
    [Parameter()]
    [switch] $SkipEverything
)

$ErrorActionPreference = 'Stop'
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$workDirectory = Join-Path $temporaryRoot ('PaneDock-install-' + [guid]::NewGuid().ToString('N'))
$publishDirectory = Join-Path $workDirectory 'publish'
$logPath = $workDirectory + '.log'
$transcribing = $false
$locationPushed = $false
$stage = 'Validate source and destination'
$staging = $null
$backupDirectory = $null
$maintenance = $null
try {
    if (-not $WhatIfPreference) {
        Start-Transcript -Path $logPath -Force | Out-Null
        $transcribing = $true
        Write-Host "Log: $logPath"
    }
    if ($env:OS -ne 'Windows_NT' -or -not [Environment]::Is64BitOperatingSystem) {
        throw 'PaneDock requires 64-bit Windows.'
    }
    if (-not $Package) {
        $project = Join-Path $PSScriptRoot 'src\PaneDock.App\PaneDock.App.csproj'
        if (-not (Test-Path -LiteralPath $project -PathType Leaf) -or
            -not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'PaneDock.sln') -PathType Leaf)) {
            throw 'Project source files are missing. Extract the entire repository; the PowerShell files alone cannot build PaneDock.'
        }
    }
    $InstallDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InstallDirectory)
    $InstallDirectory = [IO.Path]::GetFullPath($InstallDirectory).TrimEnd('\')
    . (Join-Path $PSScriptRoot 'install-files.ps1')
    if (-not $BuildOnly) {
        $maintenance = Enter-PaneDockMaintenance
        Assert-PaneDockInstallTarget $InstallDirectory
        $registeredRoot = Get-PaneDockRegisteredRoot
        if ($registeredRoot -and $registeredRoot -ne $InstallDirectory -and
            (Test-Path -LiteralPath (Join-Path $registeredRoot $script:PaneDockManifestName) -PathType Leaf)) {
            throw 'PaneDock is registered at another location. Uninstall that installation first.'
        }
        $programs = [Environment]::GetFolderPath('Programs')
        $shortcutPath = Join-Path $programs 'PaneDock.lnk'
        $removeShortcutPath = Join-Path $programs 'Uninstall PaneDock.lnk'
        $shell = New-Object -ComObject WScript.Shell
        if (Test-Path -LiteralPath $shortcutPath) {
            $currentShortcut = $shell.CreateShortcut($shortcutPath)
            if (-not (Test-PaneDockAppShortcut $currentShortcut $InstallDirectory)) {
                throw 'A PaneDock Start menu shortcut already points to another installation. Uninstall that installation first.'
            }
        }
        if (Test-Path -LiteralPath $removeShortcutPath) {
            $currentShortcut = $shell.CreateShortcut($removeShortcutPath)
            if ($currentShortcut.Arguments -ne (Get-PaneDockUninstallArguments $InstallDirectory)) {
                throw 'An uninstall shortcut already points to another installation.'
            }
        }
    }
    $action = if ($BuildOnly) {
        'Install a missing .NET 10 SDK if needed and publish PaneDock build files'
    }
    elseif ($Package) {
        if ($SkipEverything) {
            'Install or update PaneDock from the setup package and register it with Windows'
        }
        else {
            'Install or update PaneDock from the setup package, install Everything if missing, and register it with Windows'
        }
    }
    else {
        if ($SkipEverything) {
            'Publish and install PaneDock, create Start menu shortcuts, and register it with Windows'
        }
        else {
            'Publish and install PaneDock, install Everything if missing, create Start menu shortcuts, and register it with Windows'
        }
    }
    if (-not $PSCmdlet.ShouldProcess($InstallDirectory, $action)) {
        return
    }

    $wasRunningPaneDock = $false
    if (-not $BuildOnly) {
        $stage = 'Close running PaneDock'
        $wasRunningPaneDock = ((Stop-PaneDockProcesses) -gt 0)
    }
    elseif (Test-Path -LiteralPath $InstallDirectory) {
        $stage = 'Close running PaneDock'
        [void] (Stop-PaneDockProcesses -TargetDirectory $InstallDirectory)
    }

    if ($Package) {
        $stage = 'Extract setup package'
        $packagePath = (Resolve-Path -LiteralPath $Package).ProviderPath
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($packagePath, $publishDirectory)
    }
    else {
        # Make SDK selection and NuGet configuration independent of the caller's folder.
        Push-Location -LiteralPath $PSScriptRoot
        $locationPushed = $true

        $stage = 'Find a usable .NET 10+ SDK'
        $sdkDirectory = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
        $sdkExecutable = Join-Path $sdkDirectory 'dotnet.exe'
        $dotnet = $null
        foreach ($candidate in @('dotnet', $sdkExecutable)) {
            $command = Get-Command $candidate -ErrorAction SilentlyContinue
            if (-not $command) { continue }
            try {
                $sdks = @(& $command --list-sdks 2>$null)
                if ($LASTEXITCODE -eq 0 -and ($sdks -match '^(1[0-9]|[2-9][0-9]+)\.')) {
                    $dotnet = $command
                    break
                }
            }
            catch { Write-Verbose "Ignoring unusable .NET host: $candidate. $_" }
        }
        if (-not $dotnet) {
            $stage = 'Download the .NET SDK installer'
            Write-Host 'Installing .NET SDK 10 for the current user...'
            New-Item -ItemType Directory -Path $workDirectory -Force | Out-Null
            $sdkInstaller = Join-Path $workDirectory 'dotnet-install.ps1'
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            $installerUrls = @(
                'https://dot.net/v1/dotnet-install.ps1',
                'https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.ps1'
            )
            foreach ($url in $installerUrls) {
                try {
                    Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 60 -OutFile $sdkInstaller
                    break
                }
                catch {
                    if ($url -eq $installerUrls[-1]) { throw }
                    Write-Warning "Download failed from $url. Trying Microsoft's alternate endpoint. $_"
                }
            }

            $stage = 'Install .NET SDK 10'
            # The official installer may call exit, so run it in a child process.
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $sdkInstaller -Channel 10.0 -Architecture x64 -InstallDir $sdkDirectory -NoPath
            if ($LASTEXITCODE -ne 0) {
                throw ".NET SDK installation failed (exit code $LASTEXITCODE)."
            }
            $dotnet = Get-Command $sdkExecutable -ErrorAction Stop
            $sdks = @(& $dotnet --list-sdks)
            if ($LASTEXITCODE -ne 0 -or -not ($sdks -match '^10\.')) {
                throw '.NET SDK installation did not produce a usable .NET 10 SDK.'
            }
        }

        $stage = 'Restore NuGet packages and publish PaneDock'
        & $dotnet publish $project --configuration Release --runtime win-x64 --self-contained true --output $publishDirectory
        if ($LASTEXITCODE -ne 0) {
            throw "PaneDock publish failed (exit code $LASTEXITCODE)."
        }
    }
    foreach ($binary in @('PaneDock.exe', 'PaneDock.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $publishDirectory $binary) -PathType Leaf)) {
            throw "PaneDock build is missing $binary. Destination was not changed."
        }
    }

    $stage = 'Copy build files to destination'
    if ($BuildOnly) {
        New-Item -ItemType Directory -Path $InstallDirectory -Force | Out-Null
        Get-ChildItem -LiteralPath $publishDirectory -Force |
            Copy-Item -Destination $InstallDirectory -Recurse -Force
        Write-Host "PaneDock build files: $InstallDirectory"
        Write-Host 'Run PaneDock.exe from this folder. Copy the entire folder when distributing the app.'
    }
    else {
        # Prepare a complete installation on the destination volume before
        # replacing the previous dedicated directory. Never delete arbitrary
        # user files or overlay an incomplete publish on a working version.
        $parent = Split-Path -Parent $InstallDirectory
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
        $staging = Join-Path $parent ('.PaneDock-stage-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $staging | Out-Null
        Get-ChildItem -LiteralPath $publishDirectory -Force |
            Copy-Item -Destination $staging -Recurse -Force
        foreach ($script in @('uninstall.ps1', 'install-files.ps1')) {
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination $staging
        }
        Write-PaneDockManifest $staging
        Assert-PaneDockInstallTarget $InstallDirectory
        $candidateBackup = Join-Path $parent ('.PaneDock-backup-' + [guid]::NewGuid().ToString('N'))
        $backupDirectory = Move-PaneDockStagingToTarget -StagingDirectory $staging -InstallDirectory $InstallDirectory -BackupDirectory $candidateBackup
        $staging = $null
        $stage = 'Create Start menu shortcut'
        New-Item -ItemType Directory -Path $programs -Force | Out-Null
        $shortcut = $shell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = Join-Path $InstallDirectory 'PaneDock.exe'
        $shortcut.WorkingDirectory = $InstallDirectory
        $shortcut.IconLocation = $shortcut.TargetPath + ',0'
        $shortcut.Save()
        $removeShortcut = $shell.CreateShortcut($removeShortcutPath)
        $removeShortcut.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $removeShortcut.Arguments = Get-PaneDockUninstallArguments $InstallDirectory
        $removeShortcut.WorkingDirectory = $parent
        $removeShortcut.IconLocation = $shortcut.TargetPath + ',0'
        $removeShortcut.Save()
        $stage = 'Register with Windows'
        Register-PaneDockInstallation $InstallDirectory
        if ($backupDirectory) {
            # This directory was verified to contain only managed files.
            Remove-Item -LiteralPath $backupDirectory -Recurse -Force
            $backupDirectory = $null
        }
        if (-not $SkipEverything) {
            $stage = 'Ensure Everything search index'
            try {
                Install-EverythingDependency -InstallerPath $EverythingInstaller -WorkDirectory $workDirectory
            }
            catch {
                Write-Warning "Everything installation did not complete: $($_.Exception.Message)"
                Write-Warning 'PaneDock was installed, and direct file search remains available. To enable instant indexed search, install Everything 1.4.1+ (standard x64) from https://www.voidtools.com/downloads/.'
            }
        }

        Write-Host "PaneDock installed: $InstallDirectory"
        if ($wasRunningPaneDock) {
            $stage = 'Relaunch PaneDock'
            [void] (Start-PaneDockExecutable -InstallDirectory $InstallDirectory)
        }
        else {
            Write-Host 'Launch PaneDock from the Start menu.'
        }
    }
}
catch {
    Write-Host "Failed step: $stage" -ForegroundColor Red
    Write-Host $_.ToString() -ForegroundColor Red
    if (-not $Package) {
        Write-Host 'For download/restore errors, check Internet access, proxy settings, and trusted certificates for dot.net, aka.ms, builds.dotnet.microsoft.com and api.nuget.org.'
    }
    if ($transcribing) { Write-Host "Full log: $logPath" }
    throw
}
finally {
    if ($maintenance) {
        $maintenance.ReleaseMutex()
        $maintenance.Dispose()
    }
    if ($staging -and (Test-Path -LiteralPath $staging)) {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($backupDirectory -and (Test-Path -LiteralPath $backupDirectory)) {
        Write-Warning "Previous installation preserved at: $backupDirectory"
    }
    try {
        if (Test-Path -LiteralPath $workDirectory) {
            $cleanupPath = (Resolve-Path -LiteralPath $workDirectory).ProviderPath
            if (-not $cleanupPath.StartsWith($temporaryRoot, [StringComparison]::OrdinalIgnoreCase)) {
                throw "Unexpected temporary directory: $cleanupPath"
            }
            Remove-Item -LiteralPath $cleanupPath -Recurse -Force
        }
    }
    catch { Write-Warning "Could not clean temporary files: $_" }
    if ($locationPushed) { Pop-Location }
    if ($transcribing) { Stop-Transcript | Out-Null }
}
