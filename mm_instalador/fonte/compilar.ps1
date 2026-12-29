# Compila o instalador "MM Remoto".
# Uso: powershell -ExecutionPolicy Bypass -File fonte\compilar.ps1 -Pacote pasta -Atualizador exe [-Saida caminho.exe] [-SemManifesto]
#   -SemManifesto: gera sem pedir administrador (so para testar o visual com --preview/--snapshot)
param(
    [string]$Saida,
    [switch]$SemManifesto,
    [string]$Pacote,       # pasta com mm-remoto.txt (assinado) e o .zip que ele cita
    [string]$Atualizador   # AtualizadorMM.exe
)
$ErrorActionPreference = 'Stop'
$raiz  = Split-Path $PSScriptRoot -Parent
$csc   = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$versao = Join-Path $Pacote 'mm-remoto.txt'
$zip = Join-Path $Pacote ((Get-Content $versao | Where-Object { $_ -like 'arquivo=*' }) -replace '^arquivo=', '')
$icone = Join-Path $raiz 'marca\mm-remoto.ico'
$logo  = Join-Path $raiz 'marca\logomarca.png'
$logoEscuro = Join-Path $raiz 'marca\logomarca-escuro.png'
if (-not $Saida) { $Saida = Join-Path $raiz 'Instalar-MM-Remoto.exe' }

if (-not (Test-Path $icone)) { & (Join-Path $PSScriptRoot 'gerar-marca.ps1') | Out-Null }
foreach ($f in $versao, $zip, $Atualizador, $icone, $logo, $logoEscuro) { if (-not (Test-Path $f)) { throw "Arquivo nao encontrado: $f" } }

$a = @(
    '/nologo', '/target:winexe', '/optimize+', '/codepage:65001', '/platform:anycpu',
    "/out:$Saida",
    "/win32icon:$icone",
    "/resource:$versao,mm-remoto.txt", "/resource:$zip,pacote.zip", "/resource:$Atualizador,AtualizadorMM.exe",
    "/resource:$logo,logo.png",
    "/resource:$logoEscuro,logo-escuro.png",
    "/resource:$icone,mm-remoto.ico",
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll',
    '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll'
)
if (-not $SemManifesto) { $a += "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')" }
$a += (Join-Path $PSScriptRoot 'InstaladorRustDesk.cs')

& $csc @a
if ($LASTEXITCODE -ne 0) { throw "csc falhou ($LASTEXITCODE)" }
Get-Item $Saida | Select-Object FullName, Length
