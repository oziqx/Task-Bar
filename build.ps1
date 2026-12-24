$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"
$outExe = Join-Path $root "TaskDock.exe"

# Stop running instance if present so executable can be updated
Get-Process -Name "TaskDock" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 200

$sources = @(
    (Join-Path $root "src\Models.cs"),
    (Join-Path $root "src\NativeMethods.cs"),
    (Join-Path $root "src\StartupService.cs"),
    (Join-Path $root "src\StorageService.cs"),
    (Join-Path $root "src\JiraService.cs"),
    (Join-Path $root "src\UiHelpers.cs"),
    (Join-Path $root "src\FloatingTriggerWindow.cs"),
    (Join-Path $root "src\TaskPanelWindow.cs"),
    (Join-Path $root "src\Program.cs")
)

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/utf8output",
    "/codepage:65001",
    "/out:$outExe",
    "/r:$fw\System.Windows.Forms.dll",
    "/r:$fw\System.Drawing.dll",
    "/r:$fw\System.Security.dll"
) + $sources

Write-Host "TaskDock (Minimal Native) derleniyor..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Derleme hatasi olustu (ExitCode: $LASTEXITCODE)"
}

Write-Host "Derleme basarili: $outExe"
