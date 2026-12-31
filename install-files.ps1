# Shared install/uninstall file inventory. Only a dedicated directory created
# by the installer is eligible for replacement. The user's profile is separate.
$script:PaneDockManifestName = '.panedock-install.json'
$script:PaneDockUninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PaneDock'
$script:EverythingVersion = '1.4.1.1032'
$script:EverythingInstallerName = "Everything-$($script:EverythingVersion).x64-Setup.exe"
$script:EverythingInstallerUrl = "https://www.voidtools.com/$($script:EverythingInstallerName)"
$script:EverythingInstallerSha256 = 'c42efad041d4c0bb4d4ac97ae7cbe89f153ec1fe078772392e749c7f5d5282d3'

function Enter-PaneDockMaintenance {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $mutex = New-Object Threading.Mutex($false, "Global\PaneDock-Maintenance-$sid")
    try {
        if (-not $mutex.WaitOne(0)) { throw 'Another PaneDock setup or uninstall is running. Try again after it finishes.' }
    }
    catch [Threading.AbandonedMutexException] {
        # Windows transfers ownership to the next caller when setup exits unexpectedly.
    }
    catch {
        $mutex.Dispose()
        throw
    }
    return $mutex
}

function Get-PaneDockRegisteredRoot {
    (Get-ItemProperty -LiteralPath $script:PaneDockUninstallKey -Name InstallLocation -ErrorAction SilentlyContinue).InstallLocation
}

function Register-PaneDockInstallation([string] $Root) {
    $powerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $exe = Join-Path $Root 'PaneDock.exe'
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $Root 'PaneDock.dll')).ProductVersion
    $values = @{
        DisplayVersion = $version
        DisplayIcon = '"' + $exe + '",0'
        InstallLocation = $Root
        UninstallString = '"' + $powerShell + '" ' + (Get-PaneDockUninstallArguments $Root) + ' -InstallDirectory "' + $Root + '"'
    }
    if (-not (Test-Path -LiteralPath $script:PaneDockUninstallKey)) {
        New-Item -Path $script:PaneDockUninstallKey -Force | Out-Null
    }
    foreach ($name in $values.Keys) {
        New-ItemProperty -LiteralPath $script:PaneDockUninstallKey -Name $name -Value $values[$name] -PropertyType String -Force | Out-Null
    }
    foreach ($name in @('NoModify', 'NoRepair')) {
        New-ItemProperty -LiteralPath $script:PaneDockUninstallKey -Name $name -Value 1 -PropertyType DWord -Force | Out-Null
    }
    New-ItemProperty -LiteralPath $script:PaneDockUninstallKey -Name DisplayName -Value PaneDock -PropertyType String -Force | Out-Null
}

function Unregister-PaneDockInstallation([string] $Root) {
    if ((Get-PaneDockRegisteredRoot) -eq $Root) {
        Remove-Item -LiteralPath $script:PaneDockUninstallKey
    }
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (Test-Path -LiteralPath $runKey) {
        $runCommand = (Get-ItemProperty -LiteralPath $runKey -Name 'PaneDock' -ErrorAction SilentlyContinue).PaneDock
        $exePath = Join-Path $Root 'PaneDock.exe'
        if ($runCommand -and $runCommand -like "*$exePath*") {
            Remove-ItemProperty -LiteralPath $runKey -Name 'PaneDock' -ErrorAction SilentlyContinue
        }
    }
}

function Get-PaneDockUninstallArguments([string] $Root) {
    return '-NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $Root 'uninstall.ps1') + '"'
}

function Test-PaneDockAppShortcut($Shortcut, [string] $Root) {
    $exe = Join-Path $Root 'PaneDock.exe'
    if ($Shortcut.TargetPath -eq $exe) { return $true }
    # Windows can resolve a missing shortcut target to a different profile path.
    return ($Shortcut.WorkingDirectory -eq $Root -and
        [IO.Path]::GetFileName($Shortcut.TargetPath) -eq 'PaneDock.exe' -and
        (Test-Path -LiteralPath (Join-Path $Root $script:PaneDockManifestName) -PathType Leaf) -and
        -not (Test-Path -LiteralPath $Shortcut.TargetPath -PathType Leaf))
}

function Get-PaneDockInstallFiles([string] $Root) {
    # Windows PowerShell 5.1 uses .NET Framework, not modern System.IO.Path.
    if ($Root -notmatch '^(?:[A-Za-z]:\\|\\\\[^\\]+\\[^\\]+\\)' -or
        $Root.TrimEnd('\') -eq [IO.Path]::GetPathRoot($Root).TrimEnd('\')) {
        throw "A dedicated subdirectory is required: $Root"
    }
    if (-not (Test-Path -LiteralPath $Root)) { return }
    $base = Get-Item -LiteralPath $Root -Force
    if (-not $base.PSIsContainer -or ($base.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Not a normal installation directory: $Root"
    }
    $pending = New-Object 'System.Collections.Generic.Stack[string]'
    $pending.Push($Root)
    while ($pending.Count -gt 0) {
        foreach ($entry in (Get-ChildItem -LiteralPath ($pending.Pop()) -Force)) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Installation contains a link/reparse point: $($entry.FullName)"
            }
            if ($entry.PSIsContainer) { $pending.Push($entry.FullName) }
            else { $entry.FullName.Substring($Root.Length + 1) }
        }
    }
}

function Read-PaneDockManifest([string] $Root) {
    $path = Join-Path $Root $script:PaneDockManifestName
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "No PaneDock installation manifest: $Root. Choose an empty directory or remove the old installation manually."
    }
    $data = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    if ($data.Product -ne 'PaneDock' -or $data.Version -ne 1) {
        throw "Invalid PaneDock installation manifest: $path"
    }
    $files = @($data.Files)
    foreach ($file in $files) {
        if ($file -isnot [string] -or [string]::IsNullOrWhiteSpace($file) -or
            [IO.Path]::IsPathRooted($file) -or $file -match '(^|[\\/])\.\.?([\\/]|$)|:' -or
            $file -eq $script:PaneDockManifestName) {
            throw "Unsafe path in installation manifest: $file"
        }
    }
    if ('PaneDock.exe' -notin $files -or 'uninstall.ps1' -notin $files) {
        throw 'Incomplete PaneDock installation manifest.'
    }
    return $files
}

function Write-PaneDockManifest([string] $Root) {
    $files = @(Get-PaneDockInstallFiles $Root)
    @{ Product = 'PaneDock'; Version = 1; Files = $files } |
        ConvertTo-Json -Depth 4 |
        Set-Content -LiteralPath (Join-Path $Root $script:PaneDockManifestName) -Encoding UTF8
}

function Assert-PaneDockInstallTarget([string] $Root) {
    $files = @(Get-PaneDockInstallFiles $Root)
    if (-not (Test-Path -LiteralPath $Root)) { return }
    if ($files.Count -eq 0 -and @(Get-ChildItem -LiteralPath $Root -Force).Count -eq 0) { return }
    $managed = @(Read-PaneDockManifest $Root)
    $unexpected = @($files | Where-Object { $_ -ne $script:PaneDockManifestName -and $_ -notin $managed })
    if ($unexpected.Count -gt 0) {
        throw "Installation directory contains unmanaged files: $($unexpected[0]). Move them elsewhere before updating."
    }
}

function Resolve-EverythingExecutablePath([string] $Value) {
    if ([string]::IsNullOrWhiteSpace($Value)) { return $null }
    if ($Value -match '(?i)^\s*"([^"]+?\.exe)"') { return $matches[1].Trim() }
    if ($Value -match '(?i)^\s*(.+?\.exe)(?:\s*,|\s|$)') { return $matches[1].Trim() }
    return $null
}

function Test-EverythingInstallerHash([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    $hash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    return $hash -eq $script:EverythingInstallerSha256
}

function Save-EverythingInstaller([string] $DestinationPath) {
    $parent = Split-Path -Parent $DestinationPath
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $partial = $DestinationPath + '.download.' + [guid]::NewGuid().ToString('N')
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $script:EverythingInstallerUrl -UseBasicParsing -TimeoutSec 120 -OutFile $partial
        if (-not (Test-EverythingInstallerHash $partial)) {
            throw "Downloaded Everything installer failed SHA-256 verification ($($script:EverythingInstallerName))."
        }
        if (Test-Path -LiteralPath $DestinationPath -PathType Leaf) {
            Remove-Item -LiteralPath $DestinationPath -Force
        }
        Move-Item -LiteralPath $partial -Destination $DestinationPath -Force
    }
    finally {
        if (Test-Path -LiteralPath $partial -PathType Leaf) {
            Remove-Item -LiteralPath $partial -Force -ErrorAction SilentlyContinue
        }
    }
}

function Get-EverythingInstallation {
    [CmdletBinding()]
    param(
        [string[]] $RegistryPaths,
        [string[]] $CandidatePaths,
        [switch] $SkipRuntimeChecks
    )

    if (-not $PSBoundParameters.ContainsKey('RegistryPaths')) {
        $RegistryPaths = @(
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Everything',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Everything',
            'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Everything'
        )
    }
    if (-not $PSBoundParameters.ContainsKey('CandidatePaths')) {
        $roots = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs'), $env:LOCALAPPDATA) |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            Select-Object -Unique
        $CandidatePaths = @($roots | ForEach-Object { Join-Path $_ 'Everything\Everything.exe' })
    }

    $foundLite = $false
    $litePaths = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)

    foreach ($regPath in $RegistryPaths) {
        if (-not (Test-Path -LiteralPath $regPath)) { continue }
        $props = Get-ItemProperty -LiteralPath $regPath -ErrorAction SilentlyContinue
        if (-not $props) { continue }
        $isLite = ($props.DisplayName -as [string]) -match '\bLite\b'
        $candidates = New-Object 'System.Collections.Generic.List[string]'
        if ($props.InstallLocation) {
            $candidates.Add((Join-Path $props.InstallLocation 'Everything.exe'))
        }
        $iconExe = Resolve-EverythingExecutablePath $props.DisplayIcon
        if ($iconExe) { $candidates.Add($iconExe) }
        $uninstallExe = Resolve-EverythingExecutablePath $props.UninstallString
        if ($uninstallExe) {
            $candidates.Add((Join-Path (Split-Path -Parent $uninstallExe) 'Everything.exe'))
        }

        foreach ($exe in $candidates) {
            if ([string]::IsNullOrWhiteSpace($exe)) { continue }
            $full = [IO.Path]::GetFullPath($exe)
            if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { continue }
            if ($isLite) {
                $foundLite = $true
                [void] $litePaths.Add($full)
            }
            else {
                return [pscustomobject]@{
                    Installed = $true
                    ExecutablePath = $full
                    FoundLite = $false
                    Source = 'Registry'
                }
            }
        }
    }

    if (-not $SkipRuntimeChecks) {
        foreach ($process in (Get-Process -Name 'Everything' -ErrorAction SilentlyContinue)) {
            try {
                $exe = $process.Path
                if ($exe -and (Test-Path -LiteralPath $exe -PathType Leaf)) {
                    $full = [IO.Path]::GetFullPath($exe)
                    if (-not $litePaths.Contains($full)) {
                        return [pscustomobject]@{
                            Installed = $true
                            ExecutablePath = $full
                            FoundLite = $foundLite
                            Source = 'Process'
                        }
                    }
                }
            }
            catch { Write-Verbose "Could not inspect running Everything process: $_" }
        }

        $serviceProps = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\Everything' -Name 'ImagePath' -ErrorAction SilentlyContinue
        if ($serviceProps -and $serviceProps.ImagePath) {
            $serviceExe = Resolve-EverythingExecutablePath $serviceProps.ImagePath
            if ($serviceExe -and (Test-Path -LiteralPath $serviceExe -PathType Leaf)) {
                $full = [IO.Path]::GetFullPath($serviceExe)
                if (-not $litePaths.Contains($full)) {
                    return [pscustomobject]@{
                        Installed = $true
                        ExecutablePath = $full
                        FoundLite = $foundLite
                        Source = 'Service'
                    }
                }
            }
        }

        $cmd = Get-Command 'Everything.exe' -ErrorAction SilentlyContinue
        if ($cmd -and $cmd.Source -and (Test-Path -LiteralPath $cmd.Source -PathType Leaf)) {
            $full = [IO.Path]::GetFullPath($cmd.Source)
            if (-not $litePaths.Contains($full)) {
                return [pscustomobject]@{
                    Installed = $true
                    ExecutablePath = $full
                    FoundLite = $foundLite
                    Source = 'Path'
                }
            }
        }
    }

    foreach ($candidate in $CandidatePaths) {
        if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $full = [IO.Path]::GetFullPath($candidate)
            if (-not $litePaths.Contains($full)) {
                return [pscustomobject]@{
                    Installed = $true
                    ExecutablePath = $full
                    FoundLite = $foundLite
                    Source = 'Directory'
                }
            }
        }
    }

    return [pscustomobject]@{
        Installed = $false
        ExecutablePath = $null
        FoundLite = $foundLite
        Source = $null
    }
}

function Install-EverythingDependency {
    param(
        [string] $InstallerPath,
        [Parameter(Mandatory)]
        [string] $WorkDirectory
    )

    $existing = Get-EverythingInstallation
    if ($existing.Installed) {
        Write-Host "Everything is already installed: $($existing.ExecutablePath)"
        $currentSession = [Diagnostics.Process]::GetCurrentProcess().SessionId
        $runningInSession = @(Get-Process -Name 'Everything' -ErrorAction SilentlyContinue |
            Where-Object { $_.SessionId -eq $currentSession })
        if ($runningInSession.Count -eq 0) {
            Write-Host 'Note: Everything is not currently running in this user session. Start Everything if indexed search is needed.'
        }
        return
    }

    if ($existing.FoundLite) {
        Write-Host 'Everything Lite was detected, which does not support IPC. Installing standard Everything 1.4.1 (x64)...'
    }
    else {
        Write-Host 'Everything is not installed. Installing Everything 1.4.1 (x64) for fast indexed file search...'
    }

    $setupExe = $null
    if ($InstallerPath -and (Test-Path -LiteralPath $InstallerPath -PathType Leaf)) {
        if (-not (Test-EverythingInstallerHash $InstallerPath)) {
            throw "Bundled Everything installer failed SHA-256 verification: $InstallerPath"
        }
        $setupExe = $InstallerPath
    }
    else {
        $setupExe = Join-Path $WorkDirectory $script:EverythingInstallerName
        Write-Host "Downloading $($script:EverythingInstallerName) from voidtools.com..."
        Save-EverythingInstaller $setupExe
    }

    # Omit -NoNewWindow so ShellExecute can display the Windows UAC elevation prompt when needed.
    $installArgs = '/S -install-options "-app-data -install-run-on-system-startup -install-service"'
    $process = Start-Process -FilePath $setupExe -ArgumentList $installArgs -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        throw "Everything installer exited with code $($process.ExitCode)."
    }

    $installed = Get-EverythingInstallation
    if (-not $installed.Installed) {
        throw 'Everything installer finished, but Everything.exe could not be located.'
    }

    Write-Host "Everything installed: $($installed.ExecutablePath)"
    Write-Host 'Starting Everything in the background (-startup) so search indexing begins immediately...'
    Start-Process -FilePath $installed.ExecutablePath -ArgumentList '-startup' -WorkingDirectory (Split-Path -Parent $installed.ExecutablePath)
}

function Stop-PaneDockProcesses {
    [CmdletBinding()]
    param(
        [string] $TargetDirectory,
        [string] $ProcessName = 'PaneDock',
        [int] $GracefulTimeoutSeconds = 5
    )

    $normalizedPrefix = $null
    if (-not [string]::IsNullOrWhiteSpace($TargetDirectory)) {
        $normalizedPrefix = [IO.Path]::GetFullPath($TargetDirectory).TrimEnd('\') + '\'
    }

    $candidates = @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue)
    if ($candidates.Count -eq 0) { return 0 }

    $targets = New-Object 'System.Collections.Generic.List[Diagnostics.Process]'
    try {
        foreach ($proc in $candidates) {
            $keep = $false
            try {
                if ($proc.HasExited) { continue }
                if ($normalizedPrefix) {
                    $exePath = $proc.Path
                    if ($exePath) {
                        $fullExe = [IO.Path]::GetFullPath($exePath)
                        if ($fullExe.StartsWith($normalizedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
                            $keep = $true
                        }
                    }
                }
                else {
                    $keep = $true
                }
            }
            catch {
                if (-not $normalizedPrefix) { $keep = $true }
            }
            if ($keep) { $targets.Add($proc) }
            else { $proc.Dispose() }
        }

        if ($targets.Count -eq 0) { return 0 }
        Write-Host "Closing $($targets.Count) running $ProcessName process(es)..."

        $targetIds = New-Object 'System.Collections.Generic.List[int]'
        foreach ($proc in $targets) {
            $targetIds.Add($proc.Id)
            try {
                if (-not $proc.HasExited -and $proc.MainWindowHandle -ne [IntPtr]::Zero) {
                    [void] $proc.CloseMainWindow()
                }
            }
            catch { Write-Verbose "Graceful close signal failed for PID $($proc.Id): $_" }
        }

        $deadline = [DateTime]::UtcNow.AddSeconds([Math]::Max(0, $GracefulTimeoutSeconds))
        while ([DateTime]::UtcNow -lt $deadline) {
            $remaining = @($targetIds | Where-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue })
            if ($remaining.Count -eq 0) { break }
            Start-Sleep -Milliseconds 150
        }

        foreach ($id in $targetIds) {
            if (-not (Get-Process -Id $id -ErrorAction SilentlyContinue)) { continue }
            Write-Host "Force closing $ProcessName (PID $id)..."
            Stop-Process -Id $id -Force -ErrorAction SilentlyContinue
            $forceDeadline = [DateTime]::UtcNow.AddSeconds(5)
            while ([DateTime]::UtcNow -lt $forceDeadline) {
                if (-not (Get-Process -Id $id -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 100
            }
            if (Get-Process -Id $id -ErrorAction SilentlyContinue) {
                throw "Could not close running $ProcessName process (PID $id). Close $ProcessName manually and try again."
            }
        }
        # Allow Windows a brief moment to release executable/directory handles after process teardown.
        Start-Sleep -Milliseconds 250
        return $targets.Count
    }
    finally {
        foreach ($proc in $targets) { $proc.Dispose() }
    }
}

function Move-PaneDockStagingToTarget {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string] $StagingDirectory,
        [Parameter(Mandatory)]
        [string] $InstallDirectory,
        [Parameter(Mandatory)]
        [string] $BackupDirectory
    )

    if (-not (Test-Path -LiteralPath $InstallDirectory)) {
        Move-Item -LiteralPath $StagingDirectory -Destination $InstallDirectory
        return $null
    }

    $swapped = $false
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        try {
            Move-Item -LiteralPath $InstallDirectory -Destination $BackupDirectory
            $swapped = $true
            break
        }
        catch {
            if ($attempt -lt 2) { Start-Sleep -Milliseconds 200 }
        }
    }

    if ($swapped) {
        try {
            Move-Item -LiteralPath $StagingDirectory -Destination $InstallDirectory
            return $BackupDirectory
        }
        catch {
            if (-not (Test-Path -LiteralPath $InstallDirectory) -and (Test-Path -LiteralPath $BackupDirectory)) {
                Move-Item -LiteralPath $BackupDirectory -Destination $InstallDirectory -ErrorAction SilentlyContinue
            }
            throw
        }
    }

    # The root folder handle itself may be held by Explorer or a shell even when no
    # files inside it are locked. Replace verified managed contents in place instead.
    New-Item -ItemType Directory -Path $BackupDirectory -Force | Out-Null
    $movedOut = New-Object 'System.Collections.Generic.List[string]'
    try {
        foreach ($item in @(Get-ChildItem -LiteralPath $InstallDirectory -Force)) {
            Move-Item -LiteralPath $item.FullName -Destination $BackupDirectory
            $movedOut.Add($item.Name)
        }
    }
    catch {
        foreach ($name in $movedOut) {
            $backed = Join-Path $BackupDirectory $name
            if (Test-Path -LiteralPath $backed) {
                Move-Item -LiteralPath $backed -Destination $InstallDirectory -ErrorAction SilentlyContinue
            }
        }
        if (@(Get-ChildItem -LiteralPath $BackupDirectory -Force).Count -eq 0) {
            Remove-Item -LiteralPath $BackupDirectory -Force -ErrorAction SilentlyContinue
        }
        throw "Could not replace '$InstallDirectory' because a file inside it is in use by another process. ($($_.Exception.Message))"
    }

    $movedIn = New-Object 'System.Collections.Generic.List[string]'
    try {
        foreach ($item in @(Get-ChildItem -LiteralPath $StagingDirectory -Force)) {
            Move-Item -LiteralPath $item.FullName -Destination $InstallDirectory
            $movedIn.Add($item.Name)
        }
        Remove-Item -LiteralPath $StagingDirectory -Force
        return $BackupDirectory
    }
    catch {
        foreach ($name in $movedIn) {
            $placed = Join-Path $InstallDirectory $name
            if (Test-Path -LiteralPath $placed) {
                Move-Item -LiteralPath $placed -Destination $StagingDirectory -ErrorAction SilentlyContinue
            }
        }
        foreach ($name in $movedOut) {
            $backed = Join-Path $BackupDirectory $name
            if (Test-Path -LiteralPath $backed) {
                Move-Item -LiteralPath $backed -Destination $InstallDirectory -ErrorAction SilentlyContinue
            }
        }
        throw
    }
}

function Start-PaneDockExecutable {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string] $InstallDirectory,
        [string] $ExecutableName = 'PaneDock.exe'
    )

    $exePath = Join-Path $InstallDirectory $ExecutableName
    if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
        return $null
    }
    Write-Host "Relaunching PaneDock: $exePath"
    return (Start-Process -FilePath $exePath -WorkingDirectory $InstallDirectory -PassThru)
}
