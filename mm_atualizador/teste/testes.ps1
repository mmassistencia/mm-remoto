# Testes obrigatorios do Atualizador MM (desenho 0003, secao 8). SO em maquina descartavel do GitHub Actions:
# instala, desinstala, enche o disco e derruba servicos. As chaves nascem e morrem aqui.
param([Parameter(Mandatory)][ValidateSet('A','B','C','D')][string]$Grupo, [Parameter(Mandatory)][string]$Novo, [Parameter(Mandatory)][string]$Velho, [Parameter(Mandatory)][string]$Saida)
$ErrorActionPreference = 'Stop'
# IP da propria maquina: vindo de 127.0.0.1, o servidor de conexao trata o pedido como comando de manutencao e nao responde
$placa = (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).InterfaceIndex
$ip = (Get-NetIPAddress -InterfaceIndex $placa -AddressFamily IPv4 | Select-Object -First 1).IPAddress
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'So roda na maquina descartavel do GitHub Actions.' }
$raiz = Split-Path $PSScriptRoot -Parent                      # mm_atualizador
$t = 'C:\mmteste'; $web = "$t\web"; $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force $t, $web, $Saida | Out-Null
$rel = "$Saida\resultado-$Grupo.txt"; $script:falhas = 0
$pf = $env:ProgramFiles; $app = "$pf\MMRemoto"; $exe = "$app\MMRemoto.exe"; $atu = "$pf\Atualizador MM"; $dados = "$atu\dados"; $aexe = "$atu\AtualizadorMM.exe"
$cfg = "$env:WINDIR\ServiceProfiles\LocalService\AppData\Roaming\MMRemoto\config"
function Diz($x) { Write-Host $x; Add-Content $rel $x -Encoding UTF8 }
function Confere($nome, $ok, $extra = '') { if ($ok) { Diz "OK     $nome $extra" } else { Diz "FALHOU $nome $extra"; $script:falhas++ } }
function Titulo($x) { Diz "--- $x" }

# ---------- ambiente isolado ----------
New-NetFirewallRule -DisplayName 'teste sem servidor MM' -Direction Outbound -Action Block -RemoteAddress 164.152.242.88 | Out-Null
Add-Content "$env:WINDIR\System32\drivers\etc\hosts" "`r`n$ip remoto.mmassistencia.com.br`r`n$ip atualizador.teste"
Confere 'servidor da MM bloqueado nesta maquina' (-not (Test-NetConnection 164.152.242.88 -Port 443 -InformationLevel Quiet -WarningAction SilentlyContinue))
foreach ($n in 'Assinador', 'ServidorTeste', 'Falso') { & $csc /nologo "/out:$t\$n.exe" /reference:System.ServiceProcess.dll "$PSScriptRoot\$n.cs"; if ($LASTEXITCODE) { throw "csc $n" } }
$pub1 = & "$t\Assinador.exe" chave "$t\k1.bin"; $pub2 = & "$t\Assinador.exe" chave "$t\k2.bin"; $null = & "$t\Assinador.exe" chave "$t\k3.bin"
function Compila-Atualizador($serie, $saida, $endereco = 'https://atualizador.teste:8443/') {
  Set-Content "$t\config.txt" "endereco=$endereco`r`nconexao=$ip`r`nserie=$serie`r`nchave1=$pub1`r`nchave2=$pub2" -Encoding ASCII
  & "$raiz\fonte\compilar.ps1" -Config "$t\config.txt" -Saida $saida -Teste
}
Compila-Atualizador 1 "$t\AtualizadorMM.exe"
$cert = New-SelfSignedCertificate -DnsName 'atualizador.teste', 'remoto.mmassistencia.com.br' -CertStoreLocation Cert:\LocalMachine\My
$st = New-Object Security.Cryptography.X509Certificates.X509Store 'Root', 'LocalMachine'; $st.Open('ReadWrite'); $st.Add($cert); $st.Close()
foreach ($p in 8444, 443) { netsh http add sslcert ipport=0.0.0.0:$p certhash=$($cert.Thumbprint) appid='{5f1c2a52-6d0c-4c56-9d0a-0f4d3c1b2a10}' | Out-Null }
function Liga-Servidor {
  $script:srv = Start-Process "$t\ServidorTeste.exe" -ArgumentList $web, 'https://+:8444/', 'https://+:443/' -WindowStyle Hidden -PassThru
  $script:cnt = Start-Process "$t\ServidorTeste.exe" -ArgumentList 'contar', 8443, 8444, "$t\bytes.txt" -WindowStyle Hidden -PassThru
  Start-Sleep 2
}
Liga-Servidor
$z = "$t\hbbs.zip"; Invoke-WebRequest https://github.com/rustdesk/rustdesk-server/releases/download/1.1.16/rustdesk-server-windows-x86_64-unsigned.zip -OutFile $z
if ((Get-FileHash $z -Algorithm SHA256).Hash -ne 'b865a3a62fc8755b45480c508f1c4871c3338590408dda8c58c7e9c373b7adb0') { throw 'servidor de conexao: soma nao confere' }
Expand-Archive $z "$t\hbbs"; $hb = Split-Path (Get-ChildItem "$t\hbbs" -Recurse -Filter hbbs.exe)[0].FullName
Start-Process "$hb\hbbs.exe" -ArgumentList '-r', $ip -WorkingDirectory $hb -WindowStyle Hidden
Start-Process "$hb\hbbr.exe" -WorkingDirectory $hb -WindowStyle Hidden
for ($i = 0; $i -lt 30 -and -not (Test-Path "$hb\id_ed25519.pub"); $i++) { Start-Sleep 1 }
$chave = (Get-Content "$hb\id_ed25519.pub" -Raw).Trim()
New-Item -ItemType Directory -Force "$env:APPDATA\MMRemoto\config" | Out-Null
Set-Content "$env:APPDATA\MMRemoto\config\MMRemoto_local.toml" "[options]`nlang = 'pt-br'`n" -Encoding ASCII

# ---------- MM Remoto ----------
function Invoke-MM { (& $exe @args | Out-String).Trim() }
function Servico { (Get-Service MMRemoto -ErrorAction SilentlyContinue).Status }
function Espera-Servico { for ($i = 0; $i -lt 60 -and -not ((Test-Path $exe) -and (Servico) -eq 'Running'); $i++) { Start-Sleep 2 }; Start-Sleep 8 }
function Instala-MM($pacote) {
  Start-Process $pacote -ArgumentList '--silent-install'; Espera-Servico
  if ((Servico) -ne 'Running') { throw 'MM Remoto nao instalou' }
}
function Configura-MM {
  foreach ($o in @('custom-rendezvous-server', $ip), @('relay-server', $ip), @('key', $chave), @('api-server', 'https://remoto.mmassistencia.com.br'), @('direct-server', 'Y'), @('direct-access-port', '21200'), @('verification-method', 'use-both-passwords')) { [void](Invoke-MM --option $o[0] $o[1]) }
  $script:senhaTeste = [guid]::NewGuid().ToString('N').Substring(0, 16)
  for ($i = 0; $i -lt 10 -and (Invoke-MM --password $senhaTeste) -notmatch 'Done'; $i++) { Start-Sleep 3 }
  Restart-Service MMRemoto; Start-Sleep 12
}
function Desinstala-MM {
  Start-Process $exe -ArgumentList '--uninstall'
  for ($i = 0; $i -lt 60 -and ((Test-Path $exe) -or (Servico)); $i++) { Start-Sleep 2 }; Start-Sleep 5
}
function Serie { $f = "$app\data\flutter_assets\assets\mm_serie.txt"; if (Test-Path $f) { [int](Get-Content $f) } else { 0 } }
# ID, senha e chaves guardados pelo servico (so a impressao, nunca o conteudo)
function Identidade {
  $l = Get-Content "$cfg\MMRemoto.toml" | Where-Object { $_ -match '^(enc_id|id|password|salt|key_pair)\s*=' }
  $h = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes(($l -join "`n"))); [BitConverter]::ToString($h).Substring(0, 23) + "/$(@($l).Count)"
}
$base = "$t\base"
Instala-MM $Novo
New-Item -ItemType Directory $base | Out-Null; robocopy $app $base /E /NFL /NDL /NJH /NJS /XF 'Uninstall MMRemoto.lnk' 'RuntimeBroker_rustdesk.exe' | Out-Null
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
function Novo-Pacote($serie, $modo = '') {
  $p = "$t\p$serie"; if (Test-Path $p) { Remove-Item $p -Recurse -Force }
  robocopy $base $p /E /NFL /NDL /NJH /NJS | Out-Null
  Set-Content "$p\data\flutter_assets\assets\mm_serie.txt" $serie -Encoding ASCII
  if ($modo -eq 'naoabre') { Set-Content "$p\MMRemoto.exe" 'isto nao e um programa' }
  elseif ($modo) { Copy-Item "$t\Falso.exe" "$p\MMRemoto.exe" -Force; Set-Content "$p\modo.txt" $modo }
  $z = "$web\mm-remoto-$serie.zip"; if (Test-Path $z) { Remove-Item $z }
  [IO.Compression.ZipFile]::CreateFromDirectory($p, $z, 'Fastest', $false)
  Remove-Item $p -Recurse -Force
}
$script:numero = 0
function Publica($serie, $m = @{}, $k = 'k1', $produto = 'mm-remoto', $saida = '') {
  $script:numero++
  $arq = if ($m.arquivo) { $m.arquivo } elseif ($produto -eq 'atualizador') { "AtualizadorMM-$serie.exe" } else { "mm-remoto-$serie.zip" }
  $f = "$web\$(Split-Path $arq -Leaf)"; $tam = 1; $sha = '0' * 64
  if (Test-Path $f) { $tam = (Get-Item $f).Length; $sha = (Get-FileHash $f -Algorithm SHA256).Hash.ToLower() }
  $d = [ordered]@{ produto = $produto; numero = $script:numero; serie = $serie; versao = '1.5.5'; arquivo = $arq; tamanho = $tam; sha256 = $sha; etapa = 'todos'; parte = 100; segurar = 0; recusar = ''
    emitido = (Get-Date).ToUniversalTime().AddMinutes(-5).ToString('yyyy-MM-ddTHH:mm:ssZ'); vale_ate = (Get-Date).ToUniversalTime().AddDays(30).ToString('yyyy-MM-ddTHH:mm:ssZ') }
  foreach ($c in $m.Keys) { $d[$c] = $m[$c] }
  [IO.File]::WriteAllText("$t\corpo.txt", (($d.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join "`n") + "`n")
  if (-not $saida) { $saida = "$web\$produto.txt" }
  & "$t\Assinador.exe" assina "$t\$k.bin" "$t\corpo.txt" $saida
}
# Roda pela tarefa agendada de verdade, como SYSTEM. Devolve o codigo de saida.
function Roda($nome = 'Atualizador MM', $max = 420) {
  if (Test-Path "$dados\estado.txt") { $e = @(Get-Content "$dados\estado.txt" | Where-Object { $_ -notmatch '^conferido=' }); [IO.File]::WriteAllLines("$dados\estado.txt", [string[]]$e) }
  Start-ScheduledTask $nome; Start-Sleep 1
  for ($i = 0; $i -lt $max -and (Get-ScheduledTask $nome -ErrorAction SilentlyContinue).State -eq 'Running'; $i++) { Start-Sleep 1 }
  $r = Get-ScheduledTaskInfo $nome -ErrorAction SilentlyContinue; if ($r) { $r.LastTaskResult } else { 'tarefa saiu' }
}
function Gancho($x) { Set-Content "$dados\teste.txt" $x -Encoding ASCII }
function Socorro { [bool](Get-ScheduledTask 'Atualizador MM - terminar troca' -ErrorAction SilentlyContinue) }
# Quanto tempo a porta de conexao direta do MM Remoto (21200; a 21118 e do servidor de teste) fica sem atender: tempo fora do ar visto de fora
# Conta o maior intervalo entre duas respostas seguidas: o Windows insiste uns 2 s antes de dar a conexao como recusada, e uma
# queda menor que isso nao apareceria como falha.
function Vigia-Porta {
  Remove-Item "$t\fim-porta" -ErrorAction SilentlyContinue
  $script:vigia = Start-Job { $w = [Diagnostics.Stopwatch]::StartNew(); $ultima = -1; $fora = 0; $ok = $false
    while (-not (Test-Path C:\mmteste\fim-porta)) {
      $ok = $false; $c = New-Object Net.Sockets.TcpClient; try { $c.Connect('127.0.0.1', 21200); $ok = $true } catch { } finally { $c.Close() }
      $a = $w.Elapsed.TotalSeconds; if ($ok) { if ($ultima -ge 0) { $fora = [math]::Max($fora, $a - $ultima) }; $ultima = $a }
      Start-Sleep -Milliseconds 100
    }
    if (-not $ok -or $ultima -lt 0) { 999 } else { [math]::Round($fora, 1) } }
  Start-Sleep 4
}
function Fim-Vigia { Start-Sleep 6; Set-Content "$t\fim-porta" 1; [double](Receive-Job $script:vigia -Wait) }
function Ultimas($n = 4) { Get-Content "$dados\registro.txt" -Tail $n | ForEach-Object { Diz "         | $_" } }
function Inteiro($nome, $serie) {
  $ok = (Serie) -eq $serie -and (Servico) -eq 'Running' -and (Invoke-MM --get-id) -eq $script:id -and (Identidade) -eq $script:ident -and -not (Test-Path "$app.nova") -and -not (Test-Path "$app.ruim") -and -not (Socorro) -and -not (Test-Path "$dados\privado")
  Confere $nome $ok "(serie $(Serie), servico $(Servico), mesmo ID $((Invoke-MM --get-id) -eq $script:id), mesma senha e chave $((Identidade) -eq $script:ident), sobras $((Test-Path "$app.nova") -or (Test-Path "$app.ruim") -or (Socorro)))"
  if (-not $ok) { Ultimas 12 }
}
function Marca-Identidade { $script:id = Invoke-MM --get-id; $script:ident = Identidade; Set-Content "$t\id.txt" $script:id }
# Confere os 3 gatilhos e tira o horario sorteado, para ele nao cair no meio de um teste
function Calma-Tarefa {
  $g = @((Get-ScheduledTask 'Atualizador MM').Triggers); $q = $g | Where-Object { $_.Repetition.Interval -eq 'PT6H' }
  Confere 'tarefa: a cada 6 h em minuto sorteado e ao ligar' ($g.Count -eq 3 -and $q) "(comeca $($q.StartBoundary))"
  Set-ScheduledTask 'Atualizador MM' -Trigger (New-ScheduledTaskTrigger -Once -At (Get-Date).AddDays(30)) | Out-Null
}
function Instala-Atualizador { $p = Start-Process "$t\AtualizadorMM.exe" -ArgumentList '--instalar', 'todos' -Wait -PassThru; Confere 'atualizador instala e cria a tarefa' ($p.ExitCode -eq 0 -and (Get-ScheduledTask 'Atualizador MM')); Calma-Tarefa }

if ($Grupo -ne 'D') {
  Desinstala-MM; Instala-MM $Velho; Configura-MM; Marca-Identidade
  Confere 'parte da versao antiga, sem serie' ((Serie) -eq 0 -and $id -match '^\d{6,}$')
  Instala-Atualizador
}

# ---------- A: arquivo de versao e download ----------
if ($Grupo -eq 'A') {
  Novo-Pacote 11; $tam = (Get-Item "$web\mm-remoto-11.zip").Length
  Diz "medida tamanho do pacote: $([math]::Round($tam/1MB,1)) MB"
  Confere 'sem arquivo no servidor: nao faz nada' ((Roda) -eq 10)
  Publica 11; $b = [IO.File]::ReadAllBytes("$web\mm-remoto.txt"); $b[$b.Length - 20] = $b[$b.Length - 20] -bxor 1; [IO.File]::WriteAllBytes("$web\mm-remoto.txt", $b)
  Confere 'arquivo de versao alterado: recusa' ((Roda) -eq 40); Ultimas 1
  Publica 11 @{} 'k3'; Confere 'assinado por outra chave: recusa' ((Roda) -eq 40); Ultimas 1
  Publica 11 @{ vale_ate = '2026-01-01T00:00:00Z' }; Confere 'vencido: recusa' ((Roda) -eq 40); Ultimas 1
  Publica 11 @{ produto = 'mm-backup' }; Confere 'de outro produto: recusa' ((Roda) -eq 40); Ultimas 1
  Publica 11 @{ arquivo = '..\mm-remoto-11.zip' }; Confere 'nome com pasta: recusa' ((Roda) -eq 40); Ultimas 1
  Publica 11 @{ arquivo = 'https://outro.lugar/x.zip' }; Confere 'nome com endereco: recusa' ((Roda) -eq 40); Ultimas 1
  Publica 11 @{ segurar = 1 }; Copy-Item "$web\mm-remoto.txt" "$t\antigo.txt"; Confere 'segurada: nao baixa' ((Roda) -eq 10 -and -not (Select-String -Path "$web\acessos.txt" -Pattern '\.zip' -Quiet))
  Publica 11 @{ segurar = 1 } 'k2'; Confere 'assinada pela chave reserva: aceita' ((Roda) -eq 10)
  Copy-Item "$t\antigo.txt" "$web\mm-remoto.txt" -Force; Confere 'arquivo antigo repetido: recusa' ((Roda) -eq 40); Ultimas 1
  $script:numero--; Publica 11 @{ segurar = 1; parte = 50 }; Confere 'mesmo numero com outro conteudo: recusa' ((Roda) -eq 40); Ultimas 1
  Publica 11 @{ etapa = 'teste' }; Confere 'etapa teste nao chega a quem e de todos' ((Roda) -eq 10)
  Publica 11 @{ parte = 0 }; Confere 'porcentagem 0 nao chega a ninguem' ((Roda) -eq 10)
  Confere 'ate aqui nenhum pacote foi baixado' (-not (Select-String -Path "$web\acessos.txt" -Pattern '\.zip' -Quiet))
  # pacote com 1 byte trocado depois de assinado
  Publica 11; $f = [IO.File]::Open("$web\mm-remoto-11.zip", 'Open', 'ReadWrite'); $f.Position = [int]($tam / 2); $x = $f.ReadByte(); $f.Position--; $f.WriteByte($x -bxor 1); $f.Close()
  Confere 'pacote com 1 byte trocado: recusa' ((Roda) -eq 40); Ultimas 1
  Confere 'segunda tentativa: recusa' ((Roda) -eq 40)
  $n = @(Select-String -Path "$web\acessos.txt" -Pattern 'mm-remoto-11\.zip').Count
  Confere 'terceira vez nao baixa mais (maximo 2 por serie)' ((Roda) -eq 10 -and @(Select-String -Path "$web\acessos.txt" -Pattern 'mm-remoto-11\.zip').Count -eq $n)
  # pacote assinado, mas com arquivo que tenta sair da pasta
  Novo-Pacote 12; $z = [IO.Compression.ZipFile]::Open("$web\mm-remoto-12.zip", 'Update'); $w = New-Object IO.StreamWriter $z.CreateEntry('../../fugiu.txt').Open(); $w.Write('x'); $w.Close(); $z.Dispose(); Publica 12
  Confere 'pacote com arquivo fora da pasta: recusa' ((Roda) -eq 40 -and -not (Test-Path "$pf\fugiu.txt") -and -not (Test-Path 'C:\fugiu.txt')); Ultimas 1
  Inteiro 'depois de todas as recusas o MM Remoto esta igual' 0
  # internet caindo
  Novo-Pacote 13; Publica 13; $tam = (Get-Item "$web\mm-remoto-13.zip").Length
  foreach ($c in 10, 50, 99) { Set-Content "$web\controle.txt" "cortar=$c"; Confere "internet cai aos $c%: para e espera" ((Roda) -eq 30); Ultimas 2 }
  Confere 'continua e troca' ((Roda) -eq 0); Ultimas 4
  $env2 = 0; Select-String -Path "$web\acessos.txt" -Pattern 'mm-remoto-13\.zip.*enviado=(\d+)' | ForEach-Object { $env2 += [long]$_.Matches[0].Groups[1].Value }
  Confere 'nao baixou de novo o que ja tinha' ($env2 -le $tam + 1MB) "(pacote $tam, enviado $env2)"
  Inteiro 'trocou da versao antiga para a serie 13' 13
  Confere 'pasta anterior guardada' (Test-Path "$app.anterior\MMRemoto.exe"); Diz "         | $(Select-String -Path "$dados\estado.txt" -Pattern '^anterior_ate')"
  $e = (Get-Content "$dados\estado.txt") -replace '^anterior_ate=.*', "anterior_ate=$((Get-Date).ToUniversalTime().AddMinutes(-1).ToString('s'))"; [IO.File]::WriteAllLines("$dados\estado.txt", [string[]]$e)
  $null = Roda; Confere 'passados os 7 dias a anterior e apagada' (-not (Test-Path "$app.anterior"))
  Stop-Process $srv.Id, $cnt.Id -Force; $w = [Diagnostics.Stopwatch]::StartNew(); $r = Roda; Confere 'servidor fora do ar: desiste sem insistir' ($r -eq 30 -and $w.Elapsed.TotalSeconds -lt 25) "($([math]::Round($w.Elapsed.TotalSeconds)) s)"
}

# ---------- B: desligar no meio de cada passo ----------
if ($Grupo -eq 'B') {
  $s = 20; $tenho = 0
  function Cai-Energia { Stop-Service MMRemoto -Force -ErrorAction SilentlyContinue; Get-Process MMRemoto, RuntimeBroker_rustdesk -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 1 }
  function Liga-PC { if (Test-Path $exe) { Start-Service MMRemoto -ErrorAction SilentlyContinue }; Gancho 'ligado_ha=1'; $r = Roda; Remove-Item "$dados\teste.txt" -ErrorAction SilentlyContinue; $r }
  foreach ($passo in 'baixando', 'montando', 'parando', 'antes', 'meio', 'trocado', 'confirmando', 'voltando', 'voltando-meio') {
    Titulo "desligar em: $passo"; $s++
    if ($passo -like 'voltando*') { Novo-Pacote $s 'semconexao' } else { Novo-Pacote $s }
    Publica $s; Gancho "parar_em=$passo"; $null = Roda
    Confere "interrompeu em $passo" (Select-String -Path "$dados\registro.txt" -Pattern "TESTE: interrompido em $passo$" -Quiet)
    Cai-Energia
    if ($passo -eq 'meio') { Confere 'neste momento nao ha MM Remoto no lugar' (-not (Test-Path $exe)) }
    $r = Liga-PC; Start-Sleep 5
    if ($passo -in 'trocado', 'confirmando') { $tenho = $s }
    Inteiro "ao ligar, tudo inteiro (codigo $r)" $tenho; Ultimas 3
    if ($passo -in 'baixando', 'montando') {
      $r = Roda; $tenho = $s; Inteiro "na conferencia seguinte termina (codigo $r)" $tenho; Ultimas 4
    }
    Remove-Item "$web\mm-remoto-$s.zip" -ErrorAction SilentlyContinue
  }
  Titulo 'atualizador morto no meio, sem desligar o PC'
  $s++; Novo-Pacote $s; Publica $s; Gancho 'parar_em=meio'; $null = Roda
  Confere 'ficou sem MM Remoto e com a tarefa de socorro' (-not (Test-Path $exe) -and (Socorro))
  $w = [Diagnostics.Stopwatch]::StartNew(); while ($w.Elapsed.TotalMinutes -lt 7 -and ((Socorro) -or (Servico) -ne 'Running')) { Start-Sleep 5 }
  Start-Sleep 5; Inteiro "sozinho, voltou em $([math]::Round($w.Elapsed.TotalMinutes,1)) min" $tenho; Ultimas 3
}

# ---------- C: versoes ruins, atendimento e obstaculos ----------
if ($Grupo -eq 'C') {
  Titulo 'versao nova com defeito'
  Novo-Pacote 31 'naoabre'; Publica 31; $pid0 = (Get-CimInstance Win32_Service -Filter "Name='MMRemoto'").ProcessId
  Confere 'versao que nao abre: recusa antes de parar o servico' ((Roda) -eq 40 -and (Get-CimInstance Win32_Service -Filter "Name='MMRemoto'").ProcessId -eq $pid0); Ultimas 1
  Novo-Pacote 32 'cai'; Publica 32; Confere 'versao que liga e cai: volta sozinha' ((Roda) -eq 51); Ultimas 3; Inteiro 'depois da volta' 0
  Confere 'segunda tentativa: volta de novo' ((Roda) -eq 51); Confere 'terceira vez nao tenta' ((Roda) -eq 10); Inteiro 'depois das 2 tentativas' 0
  Novo-Pacote 33 'semconexao'; Publica 33; Vigia-Porta; Confere 'versao que liga mas nao conecta: volta sozinha' ((Roda) -eq 51); $f = Fim-Vigia; Confere 'fora do ar ate 60 s mesmo nesse caso' ($f -ge 5 -and $f -le 60) "($f s, medido pela porta)"; Ultimas 3; Inteiro 'depois da volta' 0

  Titulo 'conexao de verdade'
  $velhoDir = "$t\tec-velho"; robocopy $app $velhoDir /E /NFL /NDL /NJH /NJS | Out-Null   # tecnico com a versao antiga
  Add-Type -AssemblyName System.Drawing
  function Tela($n) { $b = New-Object Drawing.Bitmap 1024, 768; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$Saida\$n.png"); $g.Dispose(); $b.Dispose() }
  function Conectado { [bool](Get-CimInstance Win32_Process -Filter "Name='MMRemoto.exe'" | Where-Object { $_.ExecutablePath -like "$app\*" -and $_.CommandLine -match '--cm' }) }
  function Conecta($dir, $nome) {
    foreach ($alvo in $script:id, '127.0.0.1') {
      $script:tec = Start-Process "$dir\MMRemoto.exe" -ArgumentList '--connect', $alvo, '--password', $senhaTeste -PassThru
      for ($i = 0; $i -lt 40 -and -not (Conectado); $i++) { Start-Sleep 1 }
      Start-Sleep 6; Tela "$nome-$(if ($alvo -eq '127.0.0.1') { 'ip' } else { 'id' })"
      if (Conectado) { Diz "         | conectado por $(if ($alvo -eq '127.0.0.1') { 'endereco' } else { 'ID, pelo servidor de teste' })"; return $true }
      Desconecta
    }
    $false
  }
  function Desconecta { Get-Process MMRemoto -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$t\*" } | Stop-Process -Force -ErrorAction SilentlyContinue; for ($i = 0; $i -lt 60 -and (Conectado); $i++) { Start-Sleep 1 } }
  Confere 'tecnico novo atende cliente antigo' (Conecta $base 'tecnico-novo-cliente-antigo')
  Novo-Pacote 34; Publica 34
  $r = Roda; Confere 'atendimento em andamento: nao troca' ($r -eq 20 -and (Conectado) -and (Serie) -eq 0) "(codigo $r)"; Ultimas 2
  Desconecta; Confere 'atendimento terminou' (-not (Conectado))
  Start-Process $exe; Start-Sleep 8; $r = Roda; Confere 'janela do programa aberta: nao troca' ($r -eq 20 -and (Serie) -eq 0) "(codigo $r)"; Ultimas 1
  Get-CimInstance Win32_Process -Filter "Name='MMRemoto.exe'" | Where-Object { $_.ExecutablePath -like "$app\*" -and $_.CommandLine -notmatch '--' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
  $bandeja = @(Get-CimInstance Win32_Process -Filter "Name='MMRemoto.exe'" | Where-Object { $_.CommandLine -match '--tray' }).Count
  if (-not $bandeja) { Start-Process $exe '--tray'; Start-Sleep 3 }
  $r = Roda; Confere 'depois do atendimento troca, sem baixar de novo' ($r -eq 0 -and @(Select-String -Path "$web\acessos.txt" -Pattern 'mm-remoto-34\.zip').Count -eq 1) "(codigo $r)"; Ultimas 4; Inteiro 'trocou' 34
  Start-Sleep 4; Confere 'icone perto do relogio reaberto, na sessao do usuario' ([bool](Get-CimInstance Win32_Process -Filter "Name='MMRemoto.exe'" | Where-Object { $_.CommandLine -match '--tray' -and $_.SessionId -ne 0 }))
  Confere 'tecnico antigo atende cliente novo' (Conecta $velhoDir 'tecnico-antigo-cliente-novo'); Desconecta

  Titulo 'retirada'
  Publica 34 @{ recusar = '34' }; $r = Roda; Confere 'serie retirada: volta para a anterior guardada' ($r -eq 0) "(codigo $r)"; Ultimas 3; Inteiro 'depois da retirada' 0
  Confere 'a serie retirada nao entra de novo' ((Roda) -eq 10)

  Titulo 'obstaculos'
  Novo-Pacote 35; Publica 35
  $livre = (Get-PSDrive C).Free; fsutil file createnew C:\enche.bin ($livre - 60MB) | Out-Null
  $r = Roda; Confere 'disco cheio: nem comeca' ($r -eq 40 -and (Serie) -eq 0) "(codigo $r)"; Ultimas 1; Remove-Item C:\enche.bin -Force
  $f = [IO.File]::Open("$app\data\icudtl.dat", 'Open', 'Read', 'Read'); $r = Roda; $f.Close()
  Confere 'arquivo preso por outro programa: nao troca e o servico volta' ($r -eq 50) "(codigo $r)"; Ultimas 2; Inteiro 'depois do arquivo preso' 0
  $e = @(Get-Content "$dados\estado.txt" | Where-Object { $_ -notmatch '^conferido=' }); [IO.File]::WriteAllLines("$dados\estado.txt", [string[]]$e)
  Start-ScheduledTask 'Atualizador MM'; Start-Sleep 3; $p = Start-Process $aexe -ArgumentList '--agora' -Wait -PassThru
  Confere 'duas execucoes ao mesmo tempo: a segunda sai' ($p.ExitCode -eq 60) "(codigo $($p.ExitCode))"
  while ((Get-ScheduledTask 'Atualizador MM').State -eq 'Running') { Start-Sleep 2 }; Inteiro 'a primeira terminou certo' 35
  Novo-Pacote 36; Publica 36; Stop-Service MMRemoto -Force; Start-Sleep 3; $r = Roda
  Confere 'servico parado de proposito: troca e continua parado' ($r -eq 0 -and (Serie) -eq 36 -and (Servico) -eq 'Stopped') "(codigo $r, serie $(Serie), servico $(Servico))"; Ultimas 3
  Start-Service MMRemoto; Start-Sleep 10; Inteiro 'ligado de novo, tudo igual' 36
}

# ---------- D: instalador, o proprio atualizador, medidas e desinstalacao ----------
if ($Grupo -eq 'D') {
  Titulo 'instalador'
  Desinstala-MM
  # O instalador fala com o endereco fixo da MM: aqui esse endereco passa a ser esta propria maquina.
  # O bloqueio de saida continua ligado: se o endereco nao ficar preso aqui, a conexao falha em vez de sair.
  # Na placa interna: na principal, o Windows desligaria a configuracao automatica e a maquina ficaria sem rede.
  try { New-NetIPAddress -InterfaceIndex 1 -IPAddress 164.152.242.88 -PrefixLength 32 -PolicyStore ActiveStore | Out-Null }
  catch { netsh interface ipv4 add address 1 164.152.242.88 255.255.255.255 | Out-Null }; Start-Sleep 5
  $c = New-Object Net.Sockets.TcpClient; $c.Connect('164.152.242.88', 443); $daqui = $c.Client.LocalEndPoint.Address.ToString() -eq '164.152.242.88'
  $c.ReceiveTimeout = $c.SendTimeout = 20000; $tls = New-Object Net.Security.SslStream $c.GetStream(); $tls.AuthenticateAsClient('atualizador.teste'); $meu = $tls.RemoteCertificate.GetCertHashString() -eq $cert.Thumbprint; $c.Close()
  Diz "         | conexao saiu do proprio endereco: $daqui; certificado de teste: $meu"
  if (-not ($daqui -and $meu)) { throw 'o endereco da MM nao esta preso nesta maquina' }
  Confere 'endereco da MM preso nesta maquina, com o bloqueio de saida ligado' $true
  Novo-Pacote 41; New-Item -ItemType Directory "$t\inst" | Out-Null; Copy-Item "$web\mm-remoto-41.zip" "$t\inst"; Publica 41 @{} 'k1' 'mm-remoto' "$t\inst\mm-remoto.txt"
  & "$raiz\..\mm_instalador\fonte\compilar.ps1" -Pacote "$t\inst" -Atualizador "$t\AtualizadorMM.exe" -Saida "$t\Instalar.exe" | Out-Null
  function Roda-Instalador { $p = Start-Process "$t\Instalar.exe" -ArgumentList '--silencioso' -PassThru; if (-not $p.WaitForExit(600000)) { return 'demorou' }; $p.ExitCode }
  function Cadastros { if (Test-Path "$web\cadastros.txt") { @(Get-Content "$web\cadastros.txt").Count } else { 0 } }
  $r = Roda-Instalador; Start-Sleep 5; Confere 'PC sem MM Remoto: instala, cadastra e poe o atualizador' ($r -eq 0 -and (Serie) -eq 41 -and (Cadastros) -eq 1 -and (Get-ScheduledTask 'Atualizador MM')) "(codigo $r, serie $(Serie), cadastros $(Cadastros))"; Calma-Tarefa
  Marca-Identidade; Copy-Item "$web\mm-remoto-41.zip" "$t\guarda.zip"
  $r = Roda-Instalador; Confere 'de novo no mesmo PC: nao muda ID, senha nem cadastro' ($r -eq 0 -and (Cadastros) -eq 1) "(codigo $r)"; Inteiro 'igual' 41
  Desinstala-MM; $null = Roda
  for ($i = 0; $i -lt 20 -and (Test-Path $atu); $i++) { Start-Sleep 1 }
  $sobra = @(Get-ScheduledTask | Where-Object TaskName -like 'Atualizador MM*').Count
  Confere 'desinstalar o MM Remoto: o atualizador sai junto, sem tarefa nem pasta' (-not $sobra -and -not (Test-Path $atu) -and -not (Test-Path "$app.anterior") -and -not (Test-Path $app)) "(tarefas $sobra, pasta $(Test-Path $atu))"
  Confere 'chave do PC mantida' (Test-Path "$env:ProgramData\MM Remoto\privado\chave-pc.txt")
  $pend = "$env:ProgramData\MM Remoto\privado\cadastro-pendente"; Confere 'cadastro feito nao deixa pendencia' (-not (Test-Path $pend))
  Set-Content "$web\sem-cadastro.txt" 1; $r = Roda-Instalador; Confere 'servidor recusa o cadastro: o instalador avisa' ($r -eq 2 -and (Cadastros) -eq 1 -and (Test-Path $pend)) "(codigo $r, cadastros $(Cadastros))"; $idAntes = Invoke-MM --get-id
  Remove-Item "$web\sem-cadastro.txt"; $r = Roda-Instalador; Confere 'abrir de novo cadastra, com o mesmo ID' ($r -eq 0 -and (Cadastros) -eq 2 -and (Invoke-MM --get-id) -eq $idAntes -and -not (Test-Path $pend)) "(codigo $r, cadastros $(Cadastros))"
  sc.exe stop MMRemoto | Out-Null; Start-Sleep 3; Get-Process MMRemoto -ErrorAction SilentlyContinue | Stop-Process -Force; sc.exe delete MMRemoto | Out-Null; Set-Content $pend ''; Remove-Item "$app\flutter_windows.dll"
  $r = Roda-Instalador; Confere 'instalacao parada no meio da copia: abrir de novo completa' ($r -eq 0 -and (Cadastros) -eq 3 -and (Test-Path "$app\flutter_windows.dll") -and (Servico) -eq 'Running' -and -not (Test-Path $pend)) "(codigo $r, cadastros $(Cadastros), servico $(Servico))"
  Desinstala-MM; $null = Roda; for ($i = 0; $i -lt 20 -and (Test-Path $atu); $i++) { Start-Sleep 1 }
  Instala-MM $Velho; Configura-MM; Marca-Identidade; $r = Roda-Instalador
  Confere 'PC com a versao antiga: troca so o programa' ($r -eq 0 -and (Cadastros) -eq 3) "(codigo $r, cadastros $(Cadastros))"; Inteiro 'mesmo ID, senha e chave' 41; Ultimas 4; Calma-Tarefa

  Titulo 'medidas'
  Publica 41
  function Mede($args2) {
    $p = New-Object Diagnostics.Process; $p.StartInfo.FileName = $aexe; $p.StartInfo.Arguments = $args2; $p.StartInfo.UseShellExecute = $false; [void]$p.Start(); $mem = 0
    while (-not $p.HasExited) { try { $p.Refresh(); $mem = [math]::Max($mem, $p.PeakWorkingSet64) } catch { }; Start-Sleep -Milliseconds 15 }
    [pscustomobject]@{ Codigo = $p.ExitCode; Seg = ($p.ExitTime - $p.StartTime).TotalSeconds; Cpu = $p.TotalProcessorTime.TotalSeconds; MB = $mem / 1MB }
  }
  Compila-Atualizador 1 "$t\atu-atual.exe"; Copy-Item "$t\atu-atual.exe" "$web\AtualizadorMM-1.exe"; Publica 1 @{} 'k1' 'atualizador'
  $kb = (Get-Item $aexe).Length / 1KB; Confere 'tamanho do atualizador ate 500 KB' ($kb -le 500) "($([math]::Round($kb)) KB)"
  $null = Mede '--agora'; Start-Sleep 2; Remove-Item "$t\bytes.txt" -ErrorAction SilentlyContinue
  $ms = 1..5 | ForEach-Object { Mede '--agora' }; Start-Sleep 2
  $x = $ms | Measure-Object Seg, Cpu, MB -Maximum
  Confere 'conferencia sem novidade ate 10 s' ($x[0].Maximum -le 10 -and -not ($ms | Where-Object Codigo -ne 10)) "(pior de 5: $([math]::Round($x[0].Maximum,2)) s)"
  Confere 'CPU da conferencia ate 1 s' ($x[1].Maximum -le 1) "(pior de 5: $([math]::Round($x[1].Maximum,2)) s)"
  Confere 'memoria da conferencia ate 60 MB' ($x[2].Maximum -le 60) "(pior de 5: $([math]::Round($x[2].Maximum,1)) MB)"
  $by = 0; Get-Content "$t\bytes.txt" | ForEach-Object { $by += [long]($_ -split ' ')[1] }; $dia = $by / 5 * 4 / 1KB
  Confere 'rede por dia sem novidade ate 100 KB' ($dia -le 100) "($([math]::Round($by/5/1KB,1)) KB por conferencia, $([math]::Round($dia)) KB por dia, com o certificado de teste)"
  Confere 'em repouso, nenhum processo' (-not (Get-Process AtualizadorMM -ErrorAction SilentlyContinue))
  Novo-Pacote 42; Publica 42; $zipMB = (Get-Item "$web\mm-remoto-42.zip").Length / 1MB; $antes = (Get-PSDrive C).Free
  $job = Start-Job { $m = [long]::MaxValue; while (-not (Test-Path C:\mmteste\fim)) { $m = [math]::Min($m, (New-Object IO.DriveInfo 'C').AvailableFreeSpace); Start-Sleep -Milliseconds 200 }; $m }; Start-Sleep 4
  Vigia-Porta; $m = Mede '--agora'; $porta = Fim-Vigia; Set-Content "$t\fim" 1; $min = Receive-Job $job -Wait
  Confere 'atualizacao completa' ($m.Codigo -eq 0) "(codigo $($m.Codigo), $([math]::Round($m.Seg)) s no total)"; Ultimas 4; Inteiro 'depois da atualizacao medida' 42
  Confere 'pacote ate 50 MB' ($zipMB -le 50) "($([math]::Round($zipMB,1)) MB)"
  Confere 'CPU da atualizacao ate 30 s' ($m.Cpu -le 30) "($([math]::Round($m.Cpu,1)) s)"
  Confere 'memoria da atualizacao ate 120 MB' ($m.MB -le 120) "($([math]::Round($m.MB,1)) MB)"
  $fora = [double](Select-String -Path "$dados\registro.txt" -Pattern 'servico parado por ([\d.]+) s' | Select-Object -Last 1).Matches[0].Groups[1].Value
  Confere 'MM Remoto fora do ar ate 60 s' ($fora -le 60 -and $porta -ge $fora -and $porta -le 60) "(servico parado $fora s; porta sem atender $porta s)"
  Diz "medida espaco usado no pico: $([math]::Round(($antes-$min)/1MB)) MB; guardado depois: $([math]::Round(($antes-(Get-PSDrive C).Free)/1MB)) MB"

  Titulo 'atualizacao do proprio atualizador'
  function SerieAtu { & $aexe --serie | Out-String | ForEach-Object { $_.Trim() } }
  Compila-Atualizador 2 "$web\AtualizadorMM-2.exe"; Publica 2 @{} 'k1' 'atualizador'
  Novo-Pacote 43; Publica 43; $r = Roda; Confere 'na mesma vez do MM Remoto, o atualizador espera' ($r -eq 0 -and (Serie) -eq 43 -and (SerieAtu) -eq '1') "(codigo $r)"
  $r = Roda; Confere 'na vez seguinte ele se atualiza' ($r -eq 0 -and (SerieAtu) -eq '2') "(codigo $r, serie $(SerieAtu))"; Ultimas 2
  Compila-Atualizador 3 "$web\AtualizadorMM-3.exe" 'https://endereco.errado.teste/'; Publica 3 @{} 'k1' 'atualizador'
  $r = Roda; Confere 'atualizador novo que nao alcanca o servidor: volta o anterior' ($r -eq 51 -and (SerieAtu) -eq '2') "(codigo $r, serie $(SerieAtu))"; Ultimas 2
  Compila-Atualizador 4 "$web\AtualizadorMM-4.exe"; Publica 4 @{} 'k1' 'atualizador'
  Gancho 'parar_em=proprio-meio'; $null = Roda; Confere 'interrompido no meio: falta o programa, sobra a tarefa de socorro' (-not (Test-Path $aexe) -and (Socorro))
  $r = Roda 'Atualizador MM - terminar troca'; Confere 'o socorro poe de volta' ((Test-Path $aexe) -and -not (Socorro)) "(serie $(SerieAtu))"; Ultimas 2
  $r = Roda; Confere 'e depois termina a atualizacao' ((SerieAtu) -eq '4') "(codigo $r, serie $(SerieAtu))"; Ultimas 2
  Inteiro 'o MM Remoto nao foi tocado' 43
  Diz "medida registro local: $([math]::Round((Get-ChildItem $dados -Filter 'registro*' | Measure-Object Length -Sum).Sum/1KB,1)) KB"
  1..60 | ForEach-Object { Add-Content "$dados\registro.txt" ('x' * 2000) }; $null = Roda; Confere 'registro nao passa de 200 KB' (((Get-ChildItem $dados -Filter 'registro*' | Measure-Object Length -Sum).Sum) -le 225KB) "($([math]::Round((Get-ChildItem $dados -Filter 'registro*' | Measure-Object Length -Sum).Sum/1KB)) KB, com 120 KB forcados pelo teste)"
  $p = Start-Process $aexe -ArgumentList '--desinstalar' -Wait -PassThru; for ($i = 0; $i -lt 20 -and (Test-Path $atu); $i++) { Start-Sleep 1 }
  Confere 'desinstalar so o atualizador: sem tarefa nem pasta, MM Remoto ligado' (-not (Test-Path $atu) -and -not (Get-ScheduledTask | Where-Object TaskName -like 'Atualizador MM*') -and (Servico) -eq 'Running')
}

# O registro nunca pode ter ID nem senha
if (Test-Path "$dados\registro.txt") {
  $txt = (Get-ChildItem $dados -Filter 'registro*' | Get-Content -Raw) -join ''
  Confere 'registro sem ID e sem senha' (-not $txt.Contains($id) -and -not ($senhaTeste -and $txt.Contains($senhaTeste)))
  Copy-Item "$dados\registro.txt" "$Saida\registro-$Grupo.txt"
}
Diz "Falhas: $script:falhas"
if ($script:falhas) { exit 1 }
exit 0
