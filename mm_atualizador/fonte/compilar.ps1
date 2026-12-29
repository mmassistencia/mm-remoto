# Compila o Atualizador MM. -Config: arquivo com endereco, conexao, serie, chave1 e chave2 (so chaves PUBLICAS).
# -Teste liga os ganchos de interrupcao; nunca usar em pacote de cliente.
param([Parameter(Mandatory)][string]$Config, [Parameter(Mandatory)][string]$Saida, [switch]$Teste, [string]$Icone)
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$a = @('/nologo', '/target:winexe', '/optimize+', '/codepage:65001', '/platform:x64', "/out:$Saida", "/resource:$Config,config.txt",
    '/reference:System.ServiceProcess.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll')
if ($Icone) { $a += "/win32icon:$Icone" }
if ($Teste) { $a += '/define:TESTE' }
& $csc @a (Join-Path $PSScriptRoot 'AtualizadorMM.cs')
if ($LASTEXITCODE -ne 0) { throw "csc falhou ($LASTEXITCODE)" }
