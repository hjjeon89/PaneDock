#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Install', 'Modify', 'Uninstall')]
    [string] $Action
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'install-files.ps1')

$lock = Enter-PaneDockMaintenance
try {
    $defaultRoot = Join-Path $env:LOCALAPPDATA 'Programs\PaneDock'
    $programs = [Environment]::GetFolderPath('Programs')
    $legacyRoot = $null
    $legacyWorkingDirectory = $null
    if ($programs) {
        $shortcut = Join-Path $programs 'PaneDock.lnk'
        if (Test-Path -LiteralPath $shortcut -PathType Leaf) {
            $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
            if ([IO.Path]::GetFileName($link.TargetPath) -eq 'PaneDock.exe') {
                $legacyRoot = Split-Path -Parent $link.TargetPath
                if ($link.WorkingDirectory -and (Test-PaneDockAppShortcut $link $link.WorkingDirectory)) {
                    $legacyWorkingDirectory = $link.WorkingDirectory
                }
            }
        }
    }
    $installedRoot = @((Get-PaneDockRegisteredRoot), $legacyRoot, $legacyWorkingDirectory, $defaultRoot) |
        Where-Object { $_ -and (Test-Path -LiteralPath (Join-Path $_ $script:PaneDockManifestName) -PathType Leaf) } |
        Select-Object -First 1

    if ($Action -eq 'Uninstall') {
        if (-not $installedRoot) {
            Write-Host 'PaneDock is not currently installed.'
            return
        }
        & (Join-Path $PSScriptRoot 'uninstall.ps1') -InstallDirectory $installedRoot -WhatIf:$WhatIfPreference
    }
    else {
        if ($Action -eq 'Install' -and $installedRoot) {
            Write-Host "Existing PaneDock installation detected at $installedRoot. Updating..."
        }
        elseif ($Action -eq 'Modify' -and -not $installedRoot) {
            Write-Host "PaneDock is not currently installed. Installing to $defaultRoot..."
        }
        $root = if ($installedRoot) { $installedRoot } else { $defaultRoot }
        $everythingSetup = Join-Path $PSScriptRoot $script:EverythingInstallerName
        $installParameters = @{
            InstallDirectory = $root
            Package = (Join-Path $PSScriptRoot 'payload.zip')
            WhatIf = $WhatIfPreference
        }
        if (Test-Path -LiteralPath $everythingSetup -PathType Leaf) {
            $installParameters['EverythingInstaller'] = $everythingSetup
        }
        & (Join-Path $PSScriptRoot 'install.ps1') @installParameters
    }
}
finally {
    $lock.ReleaseMutex()
    $lock.Dispose()
}
