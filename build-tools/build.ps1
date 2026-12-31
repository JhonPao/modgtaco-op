#requires -Version 5.1
# build.ps1 - Compila OfflineCoopMod.asi (C++) y OfflineCoop.dll (C#) en dist\
# Compatible con PowerShell 5.1.

$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $PSScriptRoot
Set-Location $Root

$BuildDir = Join-Path $Root 'build'
$DistDir  = Join-Path $Root 'dist'
$DistScripts = Join-Path $DistDir 'scripts'

# Limpiar artefactos obsoletos antes de recrear directorios
if (Test-Path $BuildDir) { Remove-Item -Recurse -Force $BuildDir }
if (Test-Path $DistDir)  { Remove-Item -Recurse -Force $DistDir }

New-Item -ItemType Directory -Force -Path $BuildDir, $DistDir, $DistScripts | Out-Null

function Write-Step($msg) { Write-Host "==> $msg" -ForegroundColor Cyan }
function Write-Warn($msg) { Write-Host "AVISO: $msg" -ForegroundColor Yellow }

# ---------------------------------------------------------------------------
# 1) Localizar Visual Studio con vswhere y cargar vcvars64.bat
# ---------------------------------------------------------------------------
Write-Step 'Localizando Visual Studio (vswhere.exe)'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) {
    throw "No se encontro vswhere.exe en '$vswhere'. Instala Visual Studio 2019/2022 con herramientas C++."
}

$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsPath) {
    throw 'vswhere.exe no encontro una instalacion de Visual Studio con el conjunto de herramientas C++ x64.'
}
$vsPath = ($vsPath | Select-Object -First 1).Trim()
Write-Host "    Visual Studio: $vsPath"

$vcvars = Join-Path $vsPath 'VC\Auxiliary\Build\vcvars64.bat'
if (-not (Test-Path $vcvars)) {
    throw "No se encontro vcvars64.bat en '$vcvars'."
}

Write-Step 'Cargando entorno vcvars64.bat'
$envLines = & cmd.exe /c "call `"$vcvars`" >nul 2>&1 && set"
if ($LASTEXITCODE -ne 0) { throw "vcvars64.bat termino con codigo $LASTEXITCODE." }
foreach ($line in $envLines) {
    if ($line -match '^([^=]+)=(.*)$') {
        $name = $Matches[1]
        $value = $Matches[2]
        [System.Environment]::SetEnvironmentVariable($name, $value, 'Process')
    }
}

if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    throw 'cl.exe no esta disponible tras cargar vcvars64.bat.'
}

# ---------------------------------------------------------------------------
# 2) Compilar src/OfflineCoopMod/OfflineCoopMod.cpp -> dist/OfflineCoopMod.asi
# ---------------------------------------------------------------------------
Write-Step 'Compilando OfflineCoopMod.asi'

$modSrc = Join-Path $Root 'src\OfflineCoopMod\OfflineCoopMod.cpp'
if (-not (Test-Path $modSrc)) {
    throw "No se encontro el origen '$modSrc'."
}

$objFile    = Join-Path $BuildDir 'OfflineCoopMod.obj'
$pdbFile    = Join-Path $BuildDir 'OfflineCoopMod.pdb'
$implibFile = Join-Path $BuildDir 'OfflineCoopMod.lib'
$asiOut     = Join-Path $DistDir  'OfflineCoopMod.asi'

& cl.exe /nologo /LD /O2 /EHsc /D_CRT_SECURE_NO_WARNINGS `
    /Fo"$objFile" /Fd"$pdbFile" `
    "$modSrc" `
    /Fe"$asiOut" `
    /link /IMPLIB:"$implibFile" `
    d3d12.lib dxgi.lib d3dcompiler.lib user32.lib

if ($LASTEXITCODE -ne 0) { throw "Fallo la compilacion de OfflineCoopMod.cpp (codigo $LASTEXITCODE)." }
if (-not (Test-Path $asiOut)) { throw "No se genero '$asiOut'." }
Write-Host "    OK: $asiOut"

# ---------------------------------------------------------------------------
# 3) Compilar src/xinputblock/*.cpp si existen
# ---------------------------------------------------------------------------
$xinputDir = Join-Path $Root 'src\xinputblock'
$xinputSources = @()
if (Test-Path $xinputDir) {
    $xinputSources = @(Get-ChildItem -Path $xinputDir -Filter '*.cpp' -File)
}

if ($xinputSources.Count -gt 0) {
    Write-Step 'Compilando xinputblock'
    $xinputOut = Join-Path $DistDir 'xinputblock.asi'
    $xinputPdb = Join-Path $BuildDir 'xinputblock.pdb'
    $xinputImplib = Join-Path $BuildDir 'xinputblock.lib'
    $xinputSourcePaths = @($xinputSources | ForEach-Object { $_.FullName })
    & cl.exe /nologo /LD /O2 /EHsc /D_CRT_SECURE_NO_WARNINGS `
        /Fo"$BuildDir\\" /Fd"$xinputPdb" `
        $xinputSourcePaths `
        /Fe"$xinputOut" `
        /link /IMPLIB:"$xinputImplib" `
        user32.lib
    if ($LASTEXITCODE -ne 0) { throw "Fallo la compilacion de xinputblock (codigo $LASTEXITCODE)." }
    Write-Host "    OK: $xinputOut"
} else {
    Write-Host '==> src/xinputblock sin .cpp todavia; se omite.' -ForegroundColor DarkGray
}

# ---------------------------------------------------------------------------
# 4) Compilar OfflineCoop.csproj si existe ScriptHookVDotNet3.dll
# ---------------------------------------------------------------------------
$csproj = Join-Path $Root 'src\OfflineCoop\OfflineCoop.csproj'
$shvdn  = Join-Path $Root 'lib\ScriptHookVDotNet3.dll'

if (Test-Path $shvdn) {
    Write-Step 'Compilando OfflineCoop.csproj'
    & dotnet build "$csproj" -c Release -o "$DistScripts"
    if ($LASTEXITCODE -ne 0) { throw "Fallo dotnet build de OfflineCoop.csproj (codigo $LASTEXITCODE)." }
} else {
    Write-Warn 'Falta lib\ScriptHookVDotNet3.dll: se omite la compilacion de OfflineCoop.csproj. Copia ScriptHookVDotNet3.dll en lib\ y vuelve a ejecutar build.ps1.'
}

# ---------------------------------------------------------------------------
# 5) Copiar LemonUI y config a dist/scripts
# ---------------------------------------------------------------------------
Write-Step 'Copiando recursos a dist\scripts'

$lemon = Join-Path $Root 'lib\LemonUI.SHVDN3.dll'
if (Test-Path $lemon) {
    Copy-Item -Force $lemon (Join-Path $DistScripts 'LemonUI.SHVDN3.dll')
} else {
    Write-Warn 'No se encontro lib\LemonUI.SHVDN3.dll; no se copio.'
}

$ini = Join-Path $Root 'config\OfflineCoop.ini'
if (Test-Path $ini) {
    Copy-Item -Force $ini (Join-Path $DistScripts 'OfflineCoop.ini')
} else {
    Write-Host '    config\OfflineCoop.ini no existe; se omite la copia.' -ForegroundColor DarkGray
}

Write-Step 'Build finalizado'
Write-Host "    Salida: $DistDir"
exit 0
