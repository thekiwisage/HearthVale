# Draws the villager sprite sheets into Content\NPCs. Run again after changing colours or shapes.
# Art is drawn at 20x28 and doubled, because Terraria uses 2x2 pixel blocks. Sprites face left.
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\Content\NPCs'
$W = 20; $H = 28; $frames = 8
$villagers = @{
	Reeve  = @{ Tunic = '#7A2430'; Shade = '#571722'; Hat = '#3A2A4A'; Hair = '#8A8078'; Legs = '#3B3440'; Trim = '#D9B44A' }
	Mason  = @{ Tunic = '#6E7682'; Shade = '#505762'; Hat = '#9A6B3C'; Hair = '#5A3A22'; Legs = '#4A3B2E'; Trim = '#C9B48A' }
	Farmer = @{ Tunic = '#5E7F3A'; Shade = '#435E29'; Hat = '#D8B860'; Hair = '#A5642E'; Legs = '#5B4630'; Trim = '#8A5A30' }
}
# Leg offsets (front, back) and body bob for each frame: stand, airborne, six walking.
$front = 0, -2, -2, -1, 0, 2, 1, 0
$back  = 0,  2,  2,  1, 0, -2, -1, 0
$bob   = 0,  0,  0,  1, 0, 0, 1, 0

foreach ($name in $villagers.Keys) {
	$c = $villagers[$name]
	$bmp = New-Object Drawing.Bitmap ($W * 2), ($H * 2 * $frames)
	$g = [Drawing.Graphics]::FromImage($bmp)
	function Add-Box($x, $y, $w, $h, $color) {
		$b = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($color))
		$g.FillRectangle($b, $x * 2, ($y + $script:top) * 2, $w * 2, $h * 2)
		$b.Dispose()
	}
	for ($f = 0; $f -lt $frames; $f++) {
		$script:top = $f * $H
		$d = $bob[$f]; $dark = '#241C1C'; $skin = '#E3AE86'; $skinShade = '#BE8560'
		# Legs and boots
		Add-Box (10 + $back[$f]) 20 3 5 $c.Shade
		Add-Box (9 + $back[$f]) 25 4 2 $dark
		Add-Box (7 + $front[$f]) 20 3 5 $c.Legs
		Add-Box (6 + $front[$f]) 25 4 2 $dark
		# Tunic, outlined
		Add-Box 5 (11 + $d) 10 (10 - $d) $dark
		Add-Box 6 (11 + $d) 8 (9 - $d) $c.Tunic
		Add-Box 11 (11 + $d) 3 (9 - $d) $c.Shade
		Add-Box 6 (16 + $d) 8 1 $c.Trim
		# Arm and hand
		Add-Box (8 - $front[$f] / 2) (12 + $d) 3 5 $c.Shade
		Add-Box (8 - $front[$f] / 2) (17 + $d) 3 2 $skin
		# Head
		Add-Box 5 (3 + $d) 10 8 $dark
		Add-Box 6 (4 + $d) 8 7 $skin
		Add-Box 11 (5 + $d) 3 5 $c.Hair
		Add-Box 7 (7 + $d) 1 2 $dark
		Add-Box 6 (10 + $d) 6 1 $skinShade
		# Hat: a wide straw brim for the farmer, a close cap for the others
		Add-Box 6 (2 + $d) 8 3 $c.Hat
		if ($name -eq 'Farmer') { Add-Box 3 (5 + $d) 14 1 $c.Hat } else { Add-Box 5 (5 + $d) 10 1 $c.Trim }
	}
	$g.Dispose()
	$bmp.Save((Join-Path $out "$name.png"), [Drawing.Imaging.ImageFormat]::Png)
	$bmp.Dispose()
}