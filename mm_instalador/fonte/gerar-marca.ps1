# Gera a marca "MM Remoto": icone (.ico) e logos (.png) na pasta ..\marca
# Uso: powershell -ExecutionPolicy Bypass -File fonte\gerar-marca.ps1

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$out = Join-Path (Split-Path $PSScriptRoot -Parent) 'marca'
New-Item -ItemType Directory -Force $out | Out-Null

$Azul    = [Drawing.ColorTranslator]::FromHtml('#0a5ea8')
$Laranja = [Drawing.ColorTranslator]::FromHtml('#f2873a')
$Branco  = [Drawing.Color]::White

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

function New-Pen($color, [float]$width) {
    $pen = New-Object Drawing.Pen($color, $width)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $pen
}

# Desenha o icone num quadrado de lado $s a partir de ($ox,$oy). Coordenadas base: 64x64.
function Draw-Icon($g, [float]$ox, [float]$oy, [float]$s) {
    $k = $s / 64.0
    $state = $g.Save()
    $g.TranslateTransform($ox, $oy)
    $g.ScaleTransform($k, $k)

    $fundo = New-RoundRect 0 0 64 64 14
    $g.FillPath((New-Object Drawing.SolidBrush($Azul)), $fundo)

    # Botao power laranja, centro (27,37)
    $cx = 27; $cy = 37
    $g.FillEllipse((New-Object Drawing.SolidBrush($Laranja)), ($cx - 18), ($cy - 18), 36, 36)
    $pw = New-Pen $Branco 4.4
    $g.DrawArc($pw, ($cx - 10), ($cy - 10), 20, 20, -50, 280)
    $g.DrawLine($pw, $cx, ($cy - 12), $cx, ($cy - 1))

    # Ondas de conexao, concentricas ao power (canto superior direito)
    $onda = New-Pen $Branco 4
    foreach ($r in 25, 33) { $g.DrawArc($onda, ($cx - $r), ($cy - $r), (2 * $r), (2 * $r), -78, 66) }

    $g.Restore($state)
}

function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object Drawing.Bitmap($w, $h, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([Drawing.Color]::Transparent)
    @($bmp, $g)
}

function New-IconBitmap([int]$t) {
    $bmp, $g = New-Canvas $t $t
    Draw-Icon $g 0 0 $t
    $g.Dispose()
    $bmp
}

function Save-Png([int]$t, [string]$arquivo) {
    $b = New-IconBitmap $t
    New-Item -ItemType Directory -Force (Split-Path $arquivo) | Out-Null
    $b.Save($arquivo, [Drawing.Imaging.ImageFormat]::Png)
}

# Cada imagem vai como PNG dentro do .ico (aceito pelo Windows Vista+, csc /win32icon e rc.exe)
function Save-Ico([int[]]$tamanhos, [string]$arquivo) {
    $dados = @()
    foreach ($t in $tamanhos) {
        $pm = New-Object IO.MemoryStream
        (New-IconBitmap $t).Save($pm, [Drawing.Imaging.ImageFormat]::Png)
        $dados += ,$pm.ToArray()
    }
    $ms = New-Object IO.MemoryStream
    $bw = New-Object IO.BinaryWriter($ms)
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$tamanhos.Count)
    $offset = 6 + 16 * $tamanhos.Count
    for ($i = 0; $i -lt $tamanhos.Count; $i++) {
        $b = if ($tamanhos[$i] -ge 256) { 0 } else { $tamanhos[$i] }
        $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$dados[$i].Length); $bw.Write([uint32]$offset)
        $offset += $dados[$i].Length
    }
    foreach ($d in $dados) { $bw.Write($d) }
    $bw.Flush()
    New-Item -ItemType Directory -Force (Split-Path $arquivo) | Out-Null
    [IO.File]::WriteAllBytes($arquivo, $ms.ToArray())
}

$todos = 16, 20, 24, 32, 40, 48, 64, 128, 256
Save-Ico $todos (Join-Path $out 'mm-remoto.ico')
Save-Png 256 (Join-Path $out 'icone-256.png')
Save-Png 64  (Join-Path $out 'favicon.png')

# ---------- Arquivos para o codigo do RustDesk (marca\rustdesk, mesma estrutura de pastas do repo) ----------
$rd = Join-Path $out 'rustdesk'
Save-Ico $todos (Join-Path $rd 'res\icon.ico')
Save-Ico 16, 20, 24, 32, 48 (Join-Path $rd 'res\tray-icon.ico')
Save-Png 512 (Join-Path $rd 'res\icon.png')
Save-Png 32  (Join-Path $rd 'res\32x32.png')
Save-Png 64  (Join-Path $rd 'res\64x64.png')
Save-Png 128 (Join-Path $rd 'res\128x128.png')
Save-Png 256 (Join-Path $rd 'res\128x128@2x.png')
Save-Ico $todos (Join-Path $rd 'flutter\windows\runner\resources\app_icon.ico')
Save-Png 256 (Join-Path $rd 'flutter\assets\icon.png')

# ---------- Logo horizontal (icone + MM REMOTO) ----------
function Save-Logo([string]$arquivo, [int]$escala, $corMM, $corRemoto) {
    $h = 64 * $escala
    $w = 176 * $escala
    $bmp, $g = New-Canvas $w $h
    Draw-Icon $g 0 0 $h
    $fmt = [Drawing.StringFormat]::GenericTypographic
    $fMM = New-Object Drawing.Font('Segoe UI Black', (38 * $escala), [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
    $fRem = New-Object Drawing.Font('Segoe UI', (19.5 * $escala), [Drawing.FontStyle]::Bold, [Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('MM', $fMM, (New-Object Drawing.SolidBrush($corMM)), (74 * $escala), (-5 * $escala), $fmt)
    $g.DrawString('REMOTO', $fRem, (New-Object Drawing.SolidBrush($corRemoto)), (75 * $escala), (38 * $escala), $fmt)
    $g.Dispose()
    $bmp.Save((Join-Path $out $arquivo), [Drawing.Imaging.ImageFormat]::Png)
}
Save-Logo 'logo-mm-remoto.png'        4 $Azul   $Laranja
Save-Logo 'logo-mm-remoto-branco.png' 4 $Branco $Laranja
# Logo da tela inicial do programa (max 300x60): claro e escuro
Copy-Item (Join-Path $out 'logo-mm-remoto.png')        (Join-Path $rd 'flutter\assets\logo.png') -Force
Copy-Item (Join-Path $out 'logo-mm-remoto-branco.png') (Join-Path $rd 'flutter\assets\logo_dark.png') -Force

Get-ChildItem $out | Select-Object Name, Length
Copy-Item (Join-Path $out 'mm-remoto.ico') (Join-Path $rd 'flutter\assets\icon.ico') -Force   # icone dos atalhos (cliente personalizado)
