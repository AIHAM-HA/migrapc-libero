<#
.SYNOPSIS
  Compila MigraPC Libero con il compilatore C# di Windows (.NET Framework 4.8), lancia i test e prepara dist\.
.DESCRIPTION
  Usa SOLO C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe (C# 5). Nessun .NET SDK, NuGet o MSBuild.
  Passi: compila -> test (inclusa copia reale salva/ripristina) -> --autotest delle schermate -> firma (opzionale) -> dist\ (exe, zip, SHA256).
.PARAMETER Thumbprint
  Impronta del certificato di firma Authenticode. Se manca (o manca signtool) l'exe resta non firmato.
.PARAMETER TimestampUrl
  Server di marca temporale RFC 3161 usato da signtool (/tr).
.PARAMETER SkipTests
  Salta test e autotest (solo per prove rapide: la consegna richiede che passino).
#>
[CmdletBinding()]
param(
    [string]$Thumbprint = '',
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$root = $PSScriptRoot
Set-Location $root

function Fail([string]$msg) { Write-Host "ERRORE: $msg" -ForegroundColor Red; exit 1 }
function Step([string]$msg) { Write-Host "== $msg" -ForegroundColor Cyan }

# --- 1. compilatore -------------------------------------------------------------------------
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    Fail "csc.exe del .NET Framework 4.x non trovato in '$csc'. Serve Windows con .NET Framework 4.8 (gia' presente su Windows 10 1903+ e Windows 11). Non si usano SDK o MSBuild."
}
Step "Compilatore: $csc"

$version = (Get-Content -LiteralPath (Join-Path $root 'version.txt') -TotalCount 1).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { Fail "version.txt deve contenere X.Y.Z (trovato '$version')." }
$asmVersion = "$version.0"

$obj  = Join-Path $root 'obj'
$bin  = Join-Path $root 'bin'
$dist = Join-Path $root 'dist'
foreach ($d in @($obj, $bin)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory -Force -Path $dist | Out-Null

# --- 2. file generati: informazioni di versione --------------------------------------------
$verFile = Join-Path $obj 'VersionInfo.g.cs'
@"
// File generato da build.ps1: non modificare.
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
[assembly: AssemblyTitle("MigraPC Libero")]
[assembly: AssemblyDescription("Copia i dati di un utente da un PC a un altro (solo dati, nessun programma, nessun registro).")]
[assembly: AssemblyCompany("Aiham")]
[assembly: AssemblyProduct("MigraPC Libero")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Aiham - Licenza MIT")]
[assembly: AssemblyVersion("$asmVersion")]
[assembly: AssemblyFileVersion("$asmVersion")]
[assembly: ComVisible(false)]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
"@ | Set-Content -LiteralPath $verFile -Encoding UTF8

# --- 3. icona (generata se manca) ------------------------------------------------------------
$ico = Join-Path $root 'resources\MigraPC.ico'
if (-not (Test-Path $ico)) {
    Step "Genero l'icona"
    $mk = Join-Path $obj 'MakeIcon.exe'
    & $csc /nologo /target:exe /out:$mk /r:System.dll /r:System.Drawing.dll (Join-Path $root 'tools\MakeIcon.cs')
    if ($LASTEXITCODE -ne 0) { Fail 'compilazione di MakeIcon fallita' }
    & $mk $ico
    if ($LASTEXITCODE -ne 0) { Fail 'generazione icona fallita' }
}

# --- 4. compilazione --------------------------------------------------------------------------
function Invoke-Csc([string]$name, [string[]]$options, [string[]]$sources) {
    $rsp = Join-Path $obj "$name.rsp"
    $lines = @($options) + @($sources | ForEach-Object { '"' + $_ + '"' })
    Set-Content -LiteralPath $rsp -Value $lines -Encoding UTF8
    & $csc "@$rsp"
    if ($LASTEXITCODE -ne 0) { Fail "compilazione di $name fallita (codice $LASTEXITCODE)" }
}
$common = @('/nologo', '/platform:anycpu', '/optimize+', '/debug-', '/warn:4', '/warnaserror+', '/langversion:5',
            '/codepage:65001', '/utf8output',
            '/r:System.dll', '/r:System.Core.dll', '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:System.Web.Extensions.dll')
$coreSrc = @(Get-ChildItem (Join-Path $root 'src\Core') -Filter *.cs | ForEach-Object FullName)
$uiSrc   = @(Get-ChildItem (Join-Path $root 'src\UI') -Filter *.cs | ForEach-Object FullName)
$mainSrc = @(Join-Path $root 'src\Program.cs')

Step 'Compilo MigraPC.exe'
$exe = Join-Path $bin 'MigraPC.exe'
Invoke-Csc 'app' ($common + @('/target:winexe', "/out:$exe", "/win32icon:$ico", "/win32manifest:$(Join-Path $root 'app.manifest')",
                              '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll')) ($coreSrc + $uiSrc + $mainSrc + @($verFile))

Step 'Compilo MigraPC.Tests.exe'
$testExe = Join-Path $bin 'MigraPC.Tests.exe'
$testSrc = @(Get-ChildItem (Join-Path $root 'tests') -Filter *.cs | ForEach-Object FullName)
Invoke-Csc 'tests' ($common + @('/target:exe', "/out:$testExe")) ($coreSrc + $testSrc + @($verFile))

# --- 5. test ------------------------------------------------------------------------------------
if (-not $SkipTests) {
    Step 'Lancio i test'
    & $testExe
    if ($LASTEXITCODE -ne 0) { Fail "test falliti (codice $LASTEXITCODE): niente dist\" }

    Step 'Lancio --autotest delle schermate (nessuna finestra visibile)'
    $auto = Join-Path $bin 'autotest.txt'
    if (Test-Path $auto) { Remove-Item $auto }
    $p = Start-Process -FilePath $exe -ArgumentList @('--autotest', "`"$auto`"") -Wait -PassThru -WindowStyle Hidden
    if (Test-Path $auto) { Get-Content -LiteralPath $auto | ForEach-Object { Write-Host "   $_" } }
    if ($p.ExitCode -ne 0 -or -not (Test-Path $auto)) { Fail "autotest fallito (codice $($p.ExitCode))" }
} else {
    Write-Host 'ATTENZIONE: test saltati (-SkipTests).' -ForegroundColor Yellow
}

# --- 6. firma opzionale -------------------------------------------------------------------------
$signed = $false
if ($Thumbprint) {
    $signtool = $null
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { $signtool = $cmd.Source }
    if (-not $signtool) {
        $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
        if (Test-Path $kits) {
            $signtool = Get-ChildItem $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
        }
    }
    if (-not $signtool) {
        Write-Host 'ATTENZIONE: signtool.exe non trovato (serve il Windows SDK): l''exe resta NON firmato.' -ForegroundColor Yellow
    } else {
        Step "Firmo con $signtool"
        & $signtool sign /sha1 $Thumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 /d 'MigraPC Libero' $exe
        if ($LASTEXITCODE -ne 0) { Fail 'firma fallita' }
        & $signtool verify /pa $exe
        if ($LASTEXITCODE -ne 0) { Fail 'verifica della firma fallita' }
        $signed = $true
    }
}

# --- 7. dist: exe, zip, SHA256 -----------------------------------------------------------------
Step 'Preparo dist\'
$stage = Join-Path $obj 'stage'
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item $exe (Join-Path $stage 'MigraPC.exe')
foreach ($f in 'README.md', 'LICENSE', 'CHANGELOG.md') { Copy-Item (Join-Path $root $f) $stage }
Copy-Item (Join-Path $stage 'MigraPC.exe') (Join-Path $dist 'MigraPC.exe')
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $dist "MigraPC-Libero-$version.zip"
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
$sums = foreach ($f in @((Join-Path $dist 'MigraPC.exe'), $zip)) {
    $h = (Get-FileHash -Algorithm SHA256 -LiteralPath $f).Hash.ToLowerInvariant()
    "$h  $(Split-Path $f -Leaf)"
}
Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Value $sums -Encoding ASCII
$sums | ForEach-Object { Write-Host "   $_" }
Write-Host ''
Write-Host "FATTO: MigraPC Libero $version ($(if ($signed) { 'firmato' } else { 'NON firmato' })) in $dist" -ForegroundColor Green
