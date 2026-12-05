$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fx\WPF"
$winmd = "C:\Windows\System32\WinMetadata"
$outExe = Join-Path $root "VNTranslator.exe"

if (-not (Test-Path $csc)) {
    throw "找不到 C# 編譯器: $csc"
}

$sources = Get-ChildItem -Path (Join-Path $root "src") -Filter "*.cs" -Recurse | Select-Object -ExpandProperty FullName

$argsList = @(
    "/nologo"
    "/target:winexe"
    "/optimize+"
    "/platform:x64"
    "/out:$outExe"
    "/win32manifest:$(Join-Path $root 'src\app.manifest')"
    "/r:$wpf\PresentationCore.dll"
    "/r:$wpf\PresentationFramework.dll"
    "/r:$wpf\WindowsBase.dll"
    "/r:$fx\System.Xaml.dll"
    "/r:$fx\System.Core.dll"
    "/r:$fx\System.Drawing.dll"
    "/r:$fx\System.Windows.Forms.dll"
    "/r:$fx\System.Net.Http.dll"
    "/r:$fx\System.Web.Extensions.dll"
    "/r:$fx\System.Runtime.dll"
    "/r:$fx\System.Threading.Tasks.dll"
    "/r:$winmd\Windows.Foundation.winmd"
    "/r:$winmd\Windows.Media.winmd"
    "/r:$winmd\Windows.Graphics.winmd"
    "/r:$winmd\Windows.Globalization.winmd"
    "/r:$winmd\Windows.Storage.winmd"
) + $sources

Write-Host "正在編譯 VNTranslator.exe ..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "編譯失敗 (ExitCode=$LASTEXITCODE)"
}

Write-Host "編譯完成：$outExe"
