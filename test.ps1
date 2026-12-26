# Тесты ядра «Тихой чистки» без установки чего-либо:
# компилирует Core.cs и CoreTests.cs во временный exe и запускает его.
# Запуск: powershell -ExecutionPolicy Bypass -File test.ps1
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "Не найден компилятор C# (.NET Framework 4.x): $csc"
}

$outExe = Join-Path $env:TEMP ("TihayaChistkaTests-" + [guid]::NewGuid().ToString("N") + ".exe")
try {
    & $csc /nologo /target:exe /optimize+ /out:$outExe /r:System.dll /r:System.Core.dll (Join-Path $root "Core.cs") (Join-Path $root "CoreTests.cs")
    if ($LASTEXITCODE -ne 0) {
        throw "Не удалось скомпилировать тесты ($LASTEXITCODE)."
    }
    & $outExe
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        throw "Тесты не пройдены (код $code)."
    }
} finally {
    Remove-Item -LiteralPath $outExe -Force -ErrorAction SilentlyContinue
}
