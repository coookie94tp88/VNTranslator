$ErrorActionPreference = "Stop"

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host "  VNTranslator 本機離線翻譯模型安裝精靈 (Argos NMT)" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$candidates = @(
    "$env:LOCALAPPDATA\Programs\Python\Python313\python.exe",
    "$env:LOCALAPPDATA\Programs\Python\Python312\python.exe",
    "$env:LOCALAPPDATA\Programs\Python\Python311\python.exe",
    "$env:LOCALAPPDATA\Programs\Python\Python310\python.exe",
    "C:\Python313\python.exe",
    "C:\Python312\python.exe"
)

$py = $null
foreach ($c in $candidates) {
    if (Test-Path $c) { $py = $c; break }
}

if (-not $py) {
    Write-Host "找不到本機 Python（建議 3.10~3.13）。請先安裝 Python 後再執行。" -ForegroundColor Red
    Read-Host "按 Enter 鍵結束"
    exit 1
}

Write-Host "使用 Python：$py" -ForegroundColor Green
Write-Host "步驟 1/2：安裝 argostranslate（首次安裝需下載套件，請稍候）..." -ForegroundColor Yellow
& $py -m pip install --upgrade argostranslate

Write-Host ""
Write-Host "步驟 2/2：下載離線翻譯語言模型（日文 <-> 英文 <-> 繁體中文）..." -ForegroundColor Yellow
& $py -c @"
import argostranslate.package as pkg
pkg.update_package_index()
avail = pkg.get_available_packages()
wanted = [('ja', 'en'), ('en', 'zt'), ('en', 'ja'), ('zt', 'en')]
for f_code, t_code in wanted:
    matches = [p for p in avail if p.from_code == f_code and p.to_code == t_code]
    if matches:
        print(f'下載並安裝離線模型：{f_code} -> {t_code} ...')
        path = matches[0].download()
        pkg.install_from_path(path)
    else:
        print(f'略過（索引無此組合）：{f_code} -> {t_code}')
print('所有本機離線翻譯模型安裝完成！之後可完全不連網翻譯。')
"@

Write-Host ""
Write-Host "安裝完成！現在回到 VNTranslator 選擇「OfflineLocal（本機完全離線翻譯）」即可使用。" -ForegroundColor Green
Read-Host "按 Enter 鍵關閉視窗"
