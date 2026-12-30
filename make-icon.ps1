# Draws app.ico: an orange-labelled record on a dark tile, in every size Windows asks for.
Add-Type -AssemblyName System.Drawing
$pngs = @()
$sizes = 256, 64, 48, 40, 32, 24, 20, 16
foreach ($s in $sizes) {
  $b = New-Object Drawing.Bitmap $s, $s
  $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  function Disc($color, [double]$r) { $br = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($color)); $g.FillEllipse($br, [float]($s/2-$r*$s), [float]($s/2-$r*$s), [float](2*$r*$s), [float](2*$r*$s)); $br.Dispose() }
  Disc '#8C8494' 0.495; Disc '#17141B' 0.465
  if ($s -ge 40) { foreach ($r in 0.41, 0.35, 0.29) { Disc '#3A3344' $r; Disc '#17141B' ($r - 0.012) } }
  $rect = New-Object Drawing.RectangleF ([float]($s*0.28)), ([float]($s*0.28)), ([float]($s*0.44)), ([float]($s*0.44))
  $lg = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.ColorTranslator]::FromHtml('#FFA24C')), ([Drawing.ColorTranslator]::FromHtml('#FF5C5C')), 45.0
  $g.FillEllipse($lg, $rect); Disc '#17141B' 0.05
  $m = New-Object IO.MemoryStream; $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); $pngs += ,$m.ToArray(); $g.Dispose(); $b.Dispose()
}
$o = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $o
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $d = [byte]($sizes[$i] % 256); $w.Write($d); $w.Write($d); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$at); $at += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p) }
[IO.File]::WriteAllBytes("$PSScriptRoot\app.ico", $o.ToArray())
