<#
.SYNOPSIS
    Builds ITGmaniaLauncher.exe, deploys companion scripts & theme overlays,
    applies the 5 Simply Love hooks cleanly, and creates a Desktop shortcut
    without touching Songs/, Save/, Program/ITGmania.exe, or rotation state.

.EXAMPLE
    .\install.ps1
    .\install.ps1 -ItgRoot "D:\Games\ITGmania"
#>
[CmdletBinding()]
param(
    [string]$ItgRoot = "C:\Games\ITGmania",
    [switch]$SkipTheme,
    [switch]$SkipCompanion,
    [switch]$SkipLauncher
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path

if (-not (Test-Path $ItgRoot)) {
    Write-Error "ITGmania directory not found at '$ItgRoot'. Install official ITGmania (v1.3.0+) first or pass -ItgRoot <path>."
    exit 1
}

$running = Get-Process -Name "ITGmania","ITGmaniaLauncher" -ErrorAction SilentlyContinue
if ($running) {
    Write-Error "ITGmania or ITGmaniaLauncher is currently running. Please close them before running install.ps1."
    exit 1
}

$csproj = Join-Path $RepoRoot "launcher\ITGmaniaLauncher.csproj"
$distDir = Join-Path $RepoRoot "launcher\dist"
$builtExe = Join-Path $distDir "ITGmaniaLauncher.exe"

if (-not $SkipLauncher -or -not $SkipTheme) {
    Write-Host "[Launcher] Building ITGmaniaLauncher.exe..." -ForegroundColor Cyan
    & dotnet publish $csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $distDir | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Failed to build ITGmaniaLauncher.exe."
        exit 1
    }
}

if (-not $SkipTheme) {
    $themeDest = Join-Path $ItgRoot "Themes\Simply Love"
    if (-not (Test-Path (Join-Path $themeDest "ThemeInfo.ini"))) {
        Write-Error "Simply Love theme not found at '$themeDest'. Use ITGmaniaLauncher.exe to download upstream Simply Love first."
        exit 1
    }
    Write-Host "[Theme] Copying standalone Lua overlays into '$themeDest'..." -ForegroundColor Cyan
    Copy-Item -Path (Join-Path $RepoRoot "theme-overlay\*") -Destination $themeDest -Recurse -Force

    Write-Host "[Theme] Applying & verifying Simply Love hooks..." -ForegroundColor Cyan
    $p = Start-Process -FilePath $builtExe -ArgumentList "--verify-patch `"$themeDest`"" -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) {
        Write-Error "Theme hook verification failed (exit code $($p.ExitCode))."
        exit 1
    }
    Write-Host "[Theme] Overlays and hooks verified cleanly." -ForegroundColor Green
}

if (-not $SkipCompanion) {
    $dataDest = Join-Path $ItgRoot "Data"
    New-Item -ItemType Directory -Path $dataDest -Force | Out-Null

    Write-Host "[Companion] Copying Python scripts to '$dataDest'..." -ForegroundColor Cyan
    Get-ChildItem -Path (Join-Path $RepoRoot "companion\Data") -File | ForEach-Object {
        Copy-Item -Path $_.FullName -Destination (Join-Path $dataDest $_.Name) -Force
    }

    # Remove obsolete files from the earlier fork-updater architecture if present
    foreach ($old in @("fork_self_updater.py", "fork_update_state.json")) {
        $oldPath = Join-Path $dataDest $old
        if (Test-Path $oldPath) {
            Remove-Item -Path $oldPath -Force
            Write-Host "[Cleanup] Removed obsolete Data\$old" -ForegroundColor DarkGray
        }
    }

    # Record current extensions commit SHA + latest upstream Simply Love SHA in Data\launcher_state.json
    $extSha = ""
    $headFile = Join-Path $RepoRoot ".git\HEAD"
    if (Test-Path $headFile) {
        $headTxt = (Get-Content $headFile -Raw).Trim()
        if ($headTxt -match "^ref:\s+(.+)$") {
            $refPath = Join-Path $RepoRoot (".git\" + ($Matches[1] -replace "/", "\"))
            if (Test-Path $refPath) { $extSha = (Get-Content $refPath -Raw).Trim() }
        } elseif ($headTxt -match "^[0-9a-fA-F]{40}$") {
            $extSha = $headTxt
        }
    }

    $upstreamSha = ""
    try {
        $upResp = Invoke-RestMethod "https://api.github.com/repos/Simply-Love/Simply-Love-SM5/commits/itgmania-release" -Headers @{"User-Agent"="ITGmania-Launcher/1.0"} -TimeoutSec 5
        $upstreamSha = $upResp.sha
    } catch {}

    if ($extSha) {
        $statePath = Join-Path $dataDest "launcher_state.json"
        $stateObj = @{
            upstream_theme_sha = $upstreamSha
            extensions_sha = $extSha
            last_updated = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        }
        $jsonOut = ($stateObj | ConvertTo-Json -Depth 4) + "`n"
        [System.IO.File]::WriteAllText($statePath, $jsonOut, [System.Text.UTF8Encoding]::new($false))
        Write-Host "[State] Recorded extensions SHA $($extSha.Substring(0,8)) in Data\launcher_state.json." -ForegroundColor DarkCyan
    }

    Write-Host "[Companion] Deployed companion scripts successfully." -ForegroundColor Green
}

if (-not $SkipLauncher) {
    $destExe = Join-Path $ItgRoot "ITGmaniaLauncher.exe"
    Copy-Item -Path $builtExe -Destination $destExe -Force
    Write-Host "[Launcher] Deployed '$destExe' successfully." -ForegroundColor Green

    try {
        $desktop = [Environment]::GetFolderPath("Desktop")
        $shell = New-Object -ComObject WScript.Shell
        $lnkPath = Join-Path $desktop "ITGmania Launcher.lnk"
        $sc = $shell.CreateShortcut($lnkPath)
        $sc.TargetPath = $destExe
        $sc.WorkingDirectory = $ItgRoot
        $sc.IconLocation = "$destExe,0"
        $sc.Description = "ITGmania Launcher"
        $sc.Save()
        Write-Host "[Launcher] Updated Desktop shortcut: $lnkPath" -ForegroundColor Green
    } catch {
        Write-Warning "Could not update Desktop shortcut: $_"
    }
}

Write-Host "`nAll done! Launch via '$ItgRoot\ITGmaniaLauncher.exe' or the 'ITGmania Launcher' Desktop shortcut." -ForegroundColor Yellow
