param(
    [string]$TouchWinProDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$cscCandidates = @(
    "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe",
    "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe",
    "C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe",
    "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe"
)
$cscExe = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
$cscDll = $null
if (-not $cscExe) {
    $sdkRoot = "C:\Program Files\dotnet\sdk"
    if (Test-Path $sdkRoot) {
        $cscDll = Get-ChildItem $sdkRoot -Directory | Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "Roslyn\bincore\csc.dll" } |
            Where-Object { Test-Path $_ } | Select-Object -First 1
    }
}
if (-not $cscExe -and -not $cscDll) { throw "Roslyn compiler (VS csc.exe or .NET SDK csc.dll) not found. Install .NET 8 SDK or VS BuildTools." }

function Invoke-Csc {
    param([string[]]$CompilerArgs)
    if ($cscExe) {
        & $cscExe @CompilerArgs
    } else {
        & dotnet exec $cscDll @CompilerArgs
    }
    if ($LASTEXITCODE -ne 0) { throw "C# compilation failed (exit $LASTEXITCODE)." }
}

$fw = "C:\Windows\Microsoft.NET\Framework\v4.0.30319"

# 1. Build XinjeXdp.Worker (net48 x86, cross-version dynamic symbol resolver)
Write-Host "[1/3] Building XinjeXdp.Worker.exe..."
$xdpSrc = Join-Path $root "src\XinjeXdp.Worker"
$xdpOut1 = Join-Path $xdpSrc "bin\Release\net48\XinjeXdp.Worker.exe"
$xdpOut2 = Join-Path $root "publish\xdppro\XinjeXdp.Worker.exe"
New-Item -ItemType Directory -Force -Path (Split-Path $xdpOut1) | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path $xdpOut2) | Out-Null

Invoke-Csc @(
    "/nologo", "/target:exe", "/platform:x86", "/langversion:latest", "/optimize+",
    "/out:$xdpOut1",
    "/r:$fw\mscorlib.dll",
    "/r:$fw\System.dll",
    "/r:$fw\System.Core.dll",
    "/r:$fw\System.Windows.Forms.dll",
    "/r:$fw\System.Web.Extensions.dll",
    "/r:$fw\System.IO.Compression.dll",
    "/r:$fw\System.IO.Compression.FileSystem.dll",
    "$xdpSrc\Program.cs",
    "$xdpSrc\XdpSymbolResolver.cs",
    "$xdpSrc\XdpEngine.cs"
)
Copy-Item $xdpOut1 $xdpOut2 -Force
Write-Host "  OK: $xdpOut2"

# 2. Build XinjeTouchWinPro.McpServer (net48 x86, BYOI TouchWin Pro host)
if (-not $TouchWinProDir) {
    $regTwp = Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
        Where-Object { $_.DisplayName -match 'TouchWin Pro' -and $_.InstallLocation } |
        Select-Object -First 1 -ExpandProperty InstallLocation
    $TouchWinProDir = @($env:TOUCHWIN_PRO_DIR, $env:TOUCHWINPRO_DIR, $regTwp, "D:\TouchWin Pro", "C:\TouchWin Pro", "D:\Xinje\TouchWin Pro", "D:\xinjie\TouchWin Pro", "C:\Program Files (x86)\Xinje\TouchWin Pro") |
        Where-Object { $_ -and (Test-Path (Join-Path $_ "Newtonsoft.Json.dll")) } | Select-Object -First 1
}
if (-not $TouchWinProDir) { throw "TouchWin Pro directory with Newtonsoft.Json.dll not found. Pass -TouchWinProDir." }

Write-Host "[2/3] Building xinje-touchwinpro-mcp.exe (using $TouchWinProDir\Newtonsoft.Json.dll)..."
$twpSrc = Join-Path $root "src\XinjeTouchWinPro.McpServer"
$twpOut1 = Join-Path $twpSrc "bin\Release\net48\xinje-touchwinpro-mcp.exe"
$twpOut2 = Join-Path $root "publish\touchwinpro\xinje-touchwinpro-mcp.exe"
New-Item -ItemType Directory -Force -Path (Split-Path $twpOut1) | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path $twpOut2) | Out-Null

Invoke-Csc @(
    "/nologo", "/target:exe", "/platform:x86", "/langversion:latest", "/optimize+",
    "/out:$twpOut1",
    "/r:$fw\mscorlib.dll",
    "/r:$fw\System.dll",
    "/r:$fw\System.Core.dll",
    "/r:$fw\System.Windows.Forms.dll",
    "/r:$fw\System.Drawing.dll",
    "/r:$fw\System.Web.Extensions.dll",
    "/r:$TouchWinProDir\Newtonsoft.Json.dll",
    "$twpSrc\TouchWinProLocator.cs",
    "$twpSrc\TouchWinProControlFactory.cs",
    "$twpSrc\TouchWinProRenderer.cs",
    "$twpSrc\TouchWinProBatchOptimizer.cs",
    "$twpSrc\TouchWinProDomainEngine.cs",
    "$twpSrc\McpToolCatalog.cs",
    "$twpSrc\Program.cs"
)
Copy-Item $twpOut1 $twpOut2 -Force
Write-Host "  OK: $twpOut2"

# 3. Build XinjeHmiStudio (net48 x86 WinForms visual desktop studio)
Write-Host "[3/3] Building XinjeHmiStudio.exe..."
$studioSrc = Join-Path $root "src\XinjeHmiStudio"
$studioOut1 = Join-Path $studioSrc "bin\Release\net48\XinjeHmiStudio.exe"
$studioOut2 = Join-Path $root "publish\studio\XinjeHmiStudio.exe"
New-Item -ItemType Directory -Force -Path (Split-Path $studioOut1) | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path $studioOut2) | Out-Null

Invoke-Csc @(
    "/nologo", "/target:winexe", "/platform:x86", "/langversion:latest", "/optimize+",
    "/out:$studioOut1",
    "/r:$fw\mscorlib.dll",
    "/r:$fw\System.dll",
    "/r:$fw\System.Core.dll",
    "/r:$fw\System.Windows.Forms.dll",
    "/r:$fw\System.Drawing.dll",
    "/r:$fw\System.Web.Extensions.dll",
    "$studioSrc\McpSessionClient.cs",
    "$studioSrc\HmiCanvasControl.cs",
    "$studioSrc\MainForm.cs",
    "$studioSrc\Program.cs"
)
Copy-Item $studioOut1 $studioOut2 -Force
Write-Host "  OK: $studioOut2"
