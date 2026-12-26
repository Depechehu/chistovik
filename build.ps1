# Сборка TihayaChistka.exe (Windows, .NET Framework 4.x, компилятор csc.exe из состава Windows)
# Запуск: powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "Не найден компилятор C# (.NET Framework 4.x): $csc"
}

$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$exe = Join-Path $dist "TihayaChistka.exe"

$cscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/debug-",
    "/warn:4",
    "/win32manifest:$root\app.manifest",
    "/win32icon:$root\assets\icon.ico",
    "/resource:$root\EULA.txt,TihayaChistka.EULA.txt",
    "/resource:$root\LICENSE,TihayaChistka.LICENSE",
    "/resource:$root\THIRD_PARTY_NOTICES.txt,TihayaChistka.THIRD_PARTY_NOTICES.txt",
    "/out:$exe",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "$root\Core.cs",
    "$root\Program.cs",
    "$root\AssemblyInfo.cs"
)

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "Компиляция завершилась с ошибкой ($LASTEXITCODE)."
}

$item = Get-Item $exe
$hash = (Get-FileHash -Algorithm SHA256 -Path $exe).Hash.ToLower()
[IO.File]::WriteAllText((Join-Path $dist "TihayaChistka.exe.sha256"), "$hash  TihayaChistka.exe`n", [Text.Encoding]::ASCII)

Write-Output ("Собрано: {0} ({1} байт)" -f $exe, $item.Length)
Write-Output ("SHA256:  {0}" -f $hash)
