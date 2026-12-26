<#
.SYNOPSIS
    One-click BYOI installer for XINJIE-super-skill (PLC XDPPro + HMI TouchWin Pro TS5 + Classic TouchWin + XinjeHmiStudio).
.DESCRIPTION
    1. Auto-detects local official Xinje XDPPro and TouchWin Pro installations (BYOI - zero vendor DLLs committed).
    2. Builds all native workers, MCP servers, and XinjeHmiStudio.exe into .\publish\.
    3. Optionally builds the .NET 8 MCP host servers if `dotnet` SDK is installed.
    4. Prints ready-to-paste MCP JSON configuration for Antigravity, Claude Code, Cursor, and Codex,
       and optionally creates a Desktop shortcut to XinjeHmiStudio.exe.
#>
[CmdletBinding()]
param(
    [string]$XdpProDir = "",
    [string]$TouchWinProDir = "",
    [switch]$CreateDesktopShortcut
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "  XINJIE-super-skill  One-Click BYOI Installer" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Detect TouchWin Pro (optional, required for TS5 .xjp + XinjeHmiStudio)
if (-not $TouchWinProDir) {
    $regTwp = Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
        Where-Object { $_.DisplayName -match 'TouchWin Pro' -and $_.InstallLocation } |
        Select-Object -First 1 -ExpandProperty InstallLocation
    foreach ($cand in @($env:TOUCHWINPRO_DIR, $env:TOUCHWIN_PRO_DIR, $regTwp, 'D:\TouchWin Pro', 'D:\xinjie\TouchWin Pro', 'D:\Xinje\TouchWin Pro', 'C:\Program Files (x86)\Xinje\TouchWin Pro', 'C:\TouchWin Pro')) {
        if ($cand -and (Test-Path (Join-Path $cand 'Hmi.Project.dll'))) { $TouchWinProDir = $cand; break }
    }
}
if ($TouchWinProDir) { Write-Host "[OK] TouchWin Pro detected: $TouchWinProDir" -ForegroundColor Green }
else { Write-Host "[WARN] TouchWin Pro not auto-detected. Pass -TouchWinProDir <path> or set TOUCHWINPRO_DIR." -ForegroundColor Yellow }

# 2. Detect XDPPro (optional, required for XD/XDM/XDC/XDH/XL/XG .xdp)
if (-not $XdpProDir) {
    $xdpCands = @($env:XDPPRO_DIR, 'D:\XDPPro', 'C:\XDPPro', 'C:\Program Files (x86)\Xinje\XDPPro')
    foreach ($root in @('D:\', 'D:\Xinje\XDPPro', 'C:\', 'C:\Program Files (x86)\')) {
        if (Test-Path $root) {
            Get-ChildItem $root -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match 'XDPPro|3\.\d' } | ForEach-Object { $xdpCands += $_.FullName }
        }
    }
    foreach ($cand in ($xdpCands | Where-Object { $_ } | Select-Object -Unique)) {
        if (Test-Path (Join-Path $cand 'XDPPro.exe')) { $XdpProDir = $cand; break }
    }
}
if ($XdpProDir) { Write-Host "[OK] XDPPro detected:       $XdpProDir" -ForegroundColor Green }
else { Write-Host "[WARN] XDPPro not auto-detected. Pass -XdpProDir <path> or set XDPPRO_DIR." -ForegroundColor Yellow }

# 3. Build .NET Framework 4.8 binaries (XinjeXdp.Worker, xinje-touchwinpro-mcp, XinjeHmiStudio)
Write-Host "`n[Step 1/3] Building .NET 4.8 worker, TS5 MCP server, and XinjeHmiStudio..." -ForegroundColor Cyan
$buildArgs = @{}
if ($TouchWinProDir) { $buildArgs['TouchWinProDir'] = $TouchWinProDir }
& (Join-Path $PSScriptRoot 'build-workers.ps1') @buildArgs
if ($LASTEXITCODE -ne 0) { throw "build-workers.ps1 failed." }

# 4. Build .NET 8 MCP hosts if .NET 8 SDK is actually installed
Write-Host "`n[Step 2/3] Checking .NET 8 SDK for XDPPro & Classic TouchWin MCP hosts..." -ForegroundColor Cyan
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
$hasSdk = $false
if ($dotnet) {
    $sdks = & dotnet --list-sdks 2>$null
    if ($LASTEXITCODE -eq 0 -and ($sdks -match '^8\.')) { $hasSdk = $true }
}
if ($hasSdk) {
    & dotnet publish (Join-Path $repoRoot 'src\XinjeXdp.McpServer\XinjeXdp.McpServer.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $repoRoot 'publish\xdppro') | Out-Null
    & dotnet publish (Join-Path $repoRoot 'src\XinjeTouchWin.McpServer\XinjeTouchWin.McpServer.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $repoRoot 'publish\touchwin') | Out-Null
    Write-Host "  [OK] Published xinje-xdppro-mcp.exe and xinje-touchwin-mcp.exe" -ForegroundColor Green
} else {
    Write-Host "  [INFO] .NET 8 SDK not installed; keeping existing self-contained publish\ hosts." -ForegroundColor Yellow
}

# 5. Optional Desktop shortcut for XinjeHmiStudio.exe
$studioExe = Join-Path $repoRoot 'publish\studio\XinjeHmiStudio.exe'
if ($CreateDesktopShortcut -and (Test-Path $studioExe)) {
    $wshell = New-Object -ComObject WScript.Shell
    $lnk = $wshell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'XinjeHmiStudio.lnk'))
    $lnk.TargetPath = $studioExe
    $lnk.WorkingDirectory = Split-Path -Parent $studioExe
    $lnk.Description = 'XINJIE-super-skill Visual TS5 HMI Workbench'
    $lnk.Save()
    Write-Host "[OK] Desktop shortcut created: XinjeHmiStudio.lnk" -ForegroundColor Green
}

# 6. Output ready-to-paste MCP JSON snippet
Write-Host "`n[Step 3/3] Ready-to-paste MCP configuration (Antigravity / Claude Code / Cursor / Codex):" -ForegroundColor Cyan
$xdpExe = (Join-Path $repoRoot 'publish\xdppro\xinje-xdppro-mcp.exe').Replace('\', '\\')
$twpExe = (Join-Path $repoRoot 'publish\touchwinpro\xinje-touchwinpro-mcp.exe').Replace('\', '\\')
$twExe  = (Join-Path $repoRoot 'publish\touchwin\xinje-touchwin-mcp.exe').Replace('\', '\\')
$skillDir = Join-Path $repoRoot 'skills\xinje-super-skill'

$mcpSnippet = @"
{
  "mcpServers": {
    "xinje-xdppro": {
      "command": "$xdpExe",
      "args": ["serve"]
    },
    "xinje-touchwinpro": {
      "command": "$twpExe",
      "args": ["serve"]
    },
    "xinje-touchwin": {
      "command": "$twExe",
      "args": ["serve"]
    }
  }
}
"@
Write-Host $mcpSnippet -ForegroundColor White
Write-Host "`nSkill Directory : $skillDir" -ForegroundColor Green
Write-Host "Visual Studio   : $studioExe" -ForegroundColor Green
Write-Host "Install complete!" -ForegroundColor Cyan
