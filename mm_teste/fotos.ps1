# MM Remoto: installs the package on a THROWAWAY machine (GitHub Actions) and photographs the
# real windows. Refuses to run anywhere else: it installs, changes the theme and uninstalls.
param([Parameter(Mandatory)][string]$Pacote, [Parameter(Mandatory)][string]$Saida)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Este teste so roda na maquina descartavel do GitHub Actions.' }
New-Item -ItemType Directory -Force $Saida | Out-Null
$rel = Join-Path $Saida 'resultado.txt'
$script:falhas = 0
function Diz($t) { Write-Host $t; Add-Content $rel $t -Encoding UTF8 }
function Confere($nome, $ok) { if ($ok) { Diz "OK     $nome" } else { Diz "FALHOU $nome"; $script:falhas++ } }

Add-Type -AssemblyName System.Drawing
Add-Type @'
using System; using System.Text; using System.Runtime.InteropServices;
public static class W {
  public delegate bool F(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(F f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int a, bool b);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
}
'@
function Janelas {
  $ids = @(Get-Process MMRemoto, rustdesk, mm-remoto* -ErrorAction SilentlyContinue | ForEach-Object Id)
  $l = New-Object Collections.ArrayList
  [void][W]::EnumWindows({ param($h, $x)
      $p = 0; [void][W]::GetWindowThreadProcessId($h, [ref]$p)
      if (($ids -contains $p) -and [W]::IsWindowVisible($h)) {
        $r = New-Object W+R; [void][W]::GetWindowRect($h, [ref]$r)
        if (($r.Rt - $r.L) -gt 200 -and ($r.B - $r.T) -gt 150) {
          $s = New-Object Text.StringBuilder 200; [void][W]::GetWindowText($h, $s, 200)
          [void]$l.Add([pscustomobject]@{ H = $h; P = $p; T = $s.ToString(); W = $r.Rt - $r.L; A = $r.B - $r.T }) } }
      $true }, [IntPtr]::Zero)
  , $l
}
function Espera-Janela($seg = 60) {
  for ($i = 0; $i -lt $seg; $i++) { $j = Janelas; if ($j.Count) { Start-Sleep 5; return (Janelas)[0] }; Start-Sleep 1 }
  $null
}
function Tela($nome) {
  $b = New-Object Drawing.Bitmap 1024, 768; $g = [Drawing.Graphics]::FromImage($b)
  $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$Saida\$nome.png"); $g.Dispose(); $b.Dispose()
}
function Foto($h, $nome, $w = 800, $a = 600) {
  [void][W]::MoveWindow($h, 60, 40, $w, $a, $true); [void][W]::SetForegroundWindow($h); [void][W]::SetCursorPos(1000, 740); Start-Sleep 3
  $r = New-Object W+R; [void][W]::GetWindowRect($h, [ref]$r)
  $b = New-Object Drawing.Bitmap ($r.Rt - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b)
  $g.CopyFromScreen($r.L, $r.T, 0, 0, $b.Size); $b.Save("$Saida\$nome.png")
  $cores = @{}; for ($i = 0; $i -lt 400; $i++) { $cores[$b.GetPixel(($i * 37) % $b.Width, ($i * 53) % $b.Height).ToArgb()] = 1 }
  $g.Dispose(); $b.Dispose()
  Confere "foto $nome ($($r.Rt - $r.L)x$($r.B - $r.T))" ($cores.Count -gt 3)
}
# A click that misses must not count as a photo of the next screen
function Diferente($a, $b) {
  $x = New-Object Drawing.Bitmap "$Saida\$a.png"; $y = New-Object Drawing.Bitmap "$Saida\$b.png"; $n = 0
  for ($i = 20; $i -lt 780; $i += 8) { for ($k = 40; $k -lt 580; $k += 8) { if ($x.GetPixel($i, $k) -ne $y.GetPixel($i, $k)) { $n++ } } }
  $x.Dispose(); $y.Dispose(); $n -gt 150
}
function Clica($h, $x, $y) {
  $r = New-Object W+R; [void][W]::GetWindowRect($h, [ref]$r); [void][W]::SetForegroundWindow($h)
  [void][W]::SetCursorPos($r.L + $x, $r.T + $y); Start-Sleep -Milliseconds 400
  [W]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [W]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 3
}
function Tema($claro) {
  $k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
  New-Item $k -Force -ErrorAction SilentlyContinue | Out-Null
  Set-ItemProperty $k AppsUseLightTheme ([int]$claro) -Type DWord
}
function Fecha-Janelas { foreach ($j in (Janelas)) { Stop-Process -Id $j.P -Force -ErrorAction SilentlyContinue }; Start-Sleep 3 }

# 1. This machine must never reach the MM server
New-NetFirewallRule -DisplayName 'teste sem servidor MM' -Direction Outbound -Action Block -RemoteAddress 164.152.242.88 | Out-Null
Add-Content "$env:WINDIR\System32\drivers\etc\hosts" "`r`n127.0.0.1 remoto.mmassistencia.com.br"
Confere 'servidor da MM bloqueado nesta maquina' (-not (Test-NetConnection 164.152.242.88 -Port 443 -InformationLevel Quiet -WarningAction SilentlyContinue))

# 2. Test server on this same machine
$z = "$env:RUNNER_TEMP\hbbs.zip"
Invoke-WebRequest https://github.com/rustdesk/rustdesk-server/releases/download/1.1.16/rustdesk-server-windows-x86_64-unsigned.zip -OutFile $z
if ((Get-FileHash $z -Algorithm SHA256).Hash -ne 'b865a3a62fc8755b45480c508f1c4871c3338590408dda8c58c7e9c373b7adb0') { throw 'servidor de teste: soma nao confere' }
$srv = "$env:RUNNER_TEMP\hbbs"; Expand-Archive $z $srv
$hbbs = (Get-ChildItem $srv -Recurse -Filter hbbs.exe)[0].FullName; $dir = Split-Path $hbbs
Start-Process $hbbs -ArgumentList '-r', '127.0.0.1' -WorkingDirectory $dir -WindowStyle Hidden
Start-Process "$dir\hbbr.exe" -WorkingDirectory $dir -WindowStyle Hidden
for ($i = 0; $i -lt 30 -and -not (Test-Path "$dir\id_ed25519.pub"); $i++) { Start-Sleep 1 }
$chave = (Get-Content "$dir\id_ed25519.pub" -Raw).Trim()

# 3. Portuguese, like the clients
foreach ($d in "$env:APPDATA\MMRemoto\config") {
  New-Item -ItemType Directory -Force $d | Out-Null
  Set-Content "$d\MMRemoto_local.toml" "[options]`nlang = 'pt-br'`n" -Encoding ASCII
}

# 4. Not installed yet: warning card
Tema $true
Start-Process $Pacote
$j = Espera-Janela 90
if ($j) { Foto $j.H '01_aviso_instalar_claro' } else { Confere 'janela sem instalar' $false; Tela 'tela_sem_instalar' }
Fecha-Janelas; Get-Process MMRemoto, rustdesk, mm-remoto* -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

# 5. Install
$exe = 'C:\Program Files\MMRemoto\MMRemoto.exe'
Start-Process $Pacote -ArgumentList '--silent-install'
for ($i = 0; $i -lt 90 -and -not ((Test-Path $exe) -and (Get-Service MMRemoto -ErrorAction SilentlyContinue).Status -eq 'Running'); $i++) { Start-Sleep 2 }
Start-Sleep 8
Confere 'instalou e o servico esta rodando' ((Get-Service MMRemoto -ErrorAction SilentlyContinue).Status -eq 'Running')
$serie = Get-Content 'C:\Program Files\MMRemoto\data\flutter_assets\assets\mm_serie.txt' -ErrorAction SilentlyContinue
Confere "serie da MM no pacote instalado: $serie" ([int]("0$serie") -gt 0)
function Invoke-MM { (& $exe @args | Out-String).Trim() }
foreach ($o in @('custom-rendezvous-server', '127.0.0.1'), @('relay-server', '127.0.0.1'), @('key', $chave), @('api-server', 'http://127.0.0.1:21114')) { [void](Invoke-MM --option $o[0] $o[1]) }
$id = Invoke-MM --get-id
Confere 'programa informa o ID' ($id -match '^\d{6,}$')
Restart-Service MMRemoto; Start-Sleep 12

# 6. Real windows, light and dark, normal and narrow
foreach ($t in @('claro', $true), @('escuro', $false)) {
  Fecha-Janelas; Tema $t[1]; Start-Process $exe; $j = Espera-Janela
  if (-not $j) { Confere "janela $($t[0])" $false; Tela "tela_$($t[0])"; continue }
  Start-Sleep 5
  Foto $j.H "principal_$($t[0])_normal"; Foto $j.H "principal_$($t[0])_estreita" 520 600
  [void][W]::MoveWindow($j.H, 60, 40, 800, 600, $true); Start-Sleep 2
  Clica $j.H 182 214                       # the three dots beside the ID open Settings
  Foto $j.H "configuracoes_$($t[0])_normal"
  Confere "abriu Configuracoes ($($t[0]))" (Diferente "principal_$($t[0])_normal" "configuracoes_$($t[0])_normal")
  foreach ($y in 0..8) { Clica $j.H 90 (102 + 42 * $y) }  # last page that exists = About
  Foto $j.H "sobre_$($t[0])_normal"
  Confere "abriu Sobre ($($t[0]))" (Diferente "configuracoes_$($t[0])_normal" "sobre_$($t[0])_normal")
  Foto $j.H "sobre_$($t[0])_estreita" 520 600
}

# 6b. "Stop service" must not be in the tray icon menu (it deletes the service and cuts remote access)
Add-Type @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class Menu {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr m);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetMenuString(IntPtr m, uint i, StringBuilder s, int n, uint f);
  public static string Visto = "";
  public static List<string> Itens(uint pid) {          // right click on the icon, then read the open menu
    for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "tray_icon_app", null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, "tray_icon_app", null)) {
      uint p; GetWindowThreadProcessId(h, out p); if (p != pid) continue;
      Visto += " janela do icone " + h + ";";
      PostMessage(h, 6002, IntPtr.Zero, (IntPtr)0x0204); PostMessage(h, 6002, IntPtr.Zero, (IntPtr)0x0205);
      for (int t = 0; t < 30; t++) {
        System.Threading.Thread.Sleep(200);
        for (IntPtr w = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "#32768", null); w != IntPtr.Zero; w = FindWindowEx(IntPtr.Zero, w, "#32768", null)) {
          uint q; GetWindowThreadProcessId(w, out q); if (q != pid) continue;
          IntPtr m = SendMessage(w, 0x01E1, IntPtr.Zero, IntPtr.Zero); var l = new List<string>();
          for (int i = 0; i < GetMenuItemCount(m); i++) { var s = new StringBuilder(200); GetMenuString(m, (uint)i, s, 200, 0x400); l.Add(s.ToString()); }
          PostMessage(h, 0x001F, IntPtr.Zero, IntPtr.Zero); return l;
        }
      }
    }
    return new List<string>();
  }
}
'@
function Icone { @(Get-CimInstance Win32_Process -Filter "Name='MMRemoto.exe'" | Where-Object CommandLine -match '--tray') }
# The icon only answers a click when the taskbar has it: start both if missing, and try again after restarting the taskbar
$itens = @()
foreach ($vez in 1..3) {
  if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer; Start-Sleep 10 }
  if (-not (Icone)) { Start-Process $exe -ArgumentList '--tray'; Start-Sleep 8 }
  [Menu]::Visto = ''
  $itens = @(Icone | ForEach-Object { [Menu]::Itens($_.ProcessId) })
  Diz "Tentativa ${vez}: processos do icone $((Icone).Count), sessao $((Get-Process -Id $PID).SessionId), barra $(@(Get-Process explorer -ErrorAction SilentlyContinue).Count);$([Menu]::Visto)"
  if ($itens.Count) { break }
  Tela "menu_tentativa_$vez"
  Icone | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
  Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 10
}
Diz "Menu do icone: $($itens -join ' | ')"
Confere 'menu do icone so tem Abrir, sem parar o servico' ($itens.Count -eq 1)
Confere 'servico continua rodando' ((Get-Service MMRemoto -ErrorAction SilentlyContinue).Status -eq 'Running')

# 7. Same config after installing over itself
$antes = Invoke-MM --get-id
Fecha-Janelas
$h1 = (Get-Item $exe).LastWriteTimeUtc
Start-Process $Pacote -ArgumentList '--silent-install'; Start-Sleep 60
for ($i = 0; $i -lt 30 -and (Get-Service MMRemoto -ErrorAction SilentlyContinue).Status -ne 'Running'; $i++) { Start-Sleep 2 }
Start-Sleep 6
Confere 'instalar por cima mantem o ID' ((Invoke-MM --get-id) -eq $antes)
Confere 'instalar por cima mantem o servidor configurado' ((Invoke-MM --option custom-rendezvous-server) -eq '127.0.0.1')

# 8. Uninstall removes the MM shortcuts and keeps the PC key
$desk = "$env:PUBLIC\Desktop\MM Remoto.lnk"; $menu = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\MM Remoto.lnk"
Set-Content $desk 'x'; Set-Content $menu 'x'
New-Item -ItemType Directory -Force "$env:ProgramData\MM Remoto\privado" | Out-Null; Set-Content "$env:ProgramData\MM Remoto\privado\chave-pc.txt" 'teste'
Start-Process $exe -ArgumentList '--uninstall'
for ($i = 0; $i -lt 45 -and ((Test-Path $exe) -or (Test-Path $menu)); $i++) { Start-Sleep 2 }
Confere 'desinstalou o programa' (-not (Test-Path $exe))
Confere 'servico removido' (-not (Get-Service MMRemoto -ErrorAction SilentlyContinue))
Confere 'atalhos MM Remoto removidos' (-not ((Test-Path $desk) -or (Test-Path $menu)))
Confere 'chave do PC mantida' (Test-Path "$env:ProgramData\MM Remoto\privado\chave-pc.txt")

Diz "Falhas: $script:falhas"
if ($script:falhas) { exit 1 }
