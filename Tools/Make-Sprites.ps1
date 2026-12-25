# Draws every sprite in the mod. Run again after changing art or colours.
# Art is doubled on save because Terraria uses 2x2 pixel blocks. Villagers are 20x28 per frame and face left.
# 'o' marks an outline. Each material has its own dark outline colour, as vanilla townsfolk do.
param([string]$Preview)
Add-Type -AssemblyName System.Drawing
$content = Join-Path (Split-Path $PSScriptRoot) 'Content'
$W = 20; $H = 28

# Each part is: first row, then one string per row.
$head = 3, @(
'......ooooooo.......',
'....oolhlhhhhoo.....',
'....olhlhhhhHhHo....',
'...ohlhhhhHhHhHo....',
'...ohhhhhHhHhHHo....',
'...ohsshhhhHhHHo....',
'....oseWsshHhHo.....',
'....oseWsssHHHo.....',
'...osqssssSSHo......',
'....oSsssSSoo.......')
$torso = 13, @(
'......ottttTo.......',
'.....oLttttTTo......',
'.....oLtLttTTo......',
'.....ottttTTTo......',
'.....obbbbbBBo......',
'.....oLtttTTTo......',
'.....ottttTTTo......',
'.....ottTtTTTo......')
$robe = 20, @(
'.....oLttttTTo......',
'.....oLttTtTTo......',
'.....ottttTtTTo.....',
'....oLttTtTtTTo.....',
'....obbbbbbBBBo.....')
$apron = 14, @(
'......aaaaA.........',
'......aaaaA.........',
'......aaaAA.........',
'....................',
'......aaaaA.........',
'......aaaAA.........',
'......aaAaA.........')
$cloak = 13, @(
'...........oooo.....',
'............cCCo....',
'............cCCo....',
'............cCCo....',
'............ccCCo...',
'............ccCCo...',
'............ccCCo...',
'............ccCCo...',
'............ccCCo...',
'............cccCCo..',
'............ccCCCo..',
'............oooooo..')
$shield = 13, @(
'..ooooo.............',
'.odddfDDo...........',
'.odddfDDo...........',
'.offffFFo...........',
'.odddfDDo...........',
'.odddfDDo...........',
'..oddfDo............',
'..oddfDo............',
'...odDo.............',
'....oo..............')
$farArms = @{
down = 14, @(
'....oTo.............',
'...oTTo.............',
'...oTTo.............',
'...oTTo.............',
'...osSo.............',
'...osSo.............',
'....oo..............')
forward = 14, @(
'....ooTo............',
'..oosTTo............',
'.ossSTTo............',
'.ossSTo.............',
'..oooo..............')
}
$nearArms = @{
down = 13, @(
'..........ooo.......',
'.........oLttTo.....',
'.........oLttTo.....',
'.........ottTTo.....',
'.........ottTTo.....',
'.........oqsSSo.....',
'.........ossSSo.....',
'..........oooo......')
forward = 13, @(
'..........ooo.......',
'.........oLttTo.....',
'........oLttTTo.....',
'......ooottTTo......',
'......oqsStTo.......',
'......ossSoo........',
'.......ooo..........')
back = 13, @(
'..........ooo.......',
'.........oLttTo.....',
'.........oLttTTo....',
'..........ottTTo....',
'..........ooqsSo....',
'...........ossSo....',
'............ooo.....')
raised = 7, @(
'............ooo.....',
'...........oqsSo....',
'...........ossSo....',
'...........oLtTo....',
'...........oLtTo....',
'..........oLttTo....',
'..........oLtTTo....',
'..........ottTo.....',
'...........ooo......')
extended = 13, @(
'....ooo...ooo.......',
'...oqsSoooLttTo.....',
'...ossSLttttTTo.....',
'....ooSottTTTo......',
'......ooooooo.......')
lowered = 13, @(
'..........ooo.......',
'.........oLttTo.....',
'........oLttTTo.....',
'.......oLttTTo......',
'.....oooottTo.......',
'....oqsSTToo........',
'....ossSoo..........',
'.....ooo............')
}
$legs = @{
stand = 21, @(
'.....oppPoppPo......',
'.....oppPoppPo......',
'.....oppPoppPo......',
'.....okkKokkKo......',
'....okkkKokkKo......',
'....ooooooooo.......')
wide = 21, @(
'.....oppPppPPo......',
'....oppPooppPPo.....',
'....oppPo.oppPo.....',
'...okkKo..oKkkKo....',
'..okkkKo...oKkKo....',
'..ooooo.....ooo.....')
half = 21, @(
'.....oppPppPPo......',
'.....oppPoppPo......',
'....oppPo.oppPo.....',
'....okkKo.oKkKo.....',
'...okkkKo..oKkKo....',
'...ooooo....ooo.....')
pass = 21, @(
'.....oppPPPo........',
'......oppPPo........',
'......oppPPo........',
'......okkKKKo.......',
'.....okkkKoo........',
'.....ooooo..........')
sit = 21, @(
'...opppppPPPo.......',
'..okkpppPPPPo.......',
'..okKooooooo........',
'..okKo..............',
'..oooo..............')
}
$hats = @{
cap = 2, @(
'......ooooooo.......',
'....oovuvuuuUoo.....',
'...ovuvuuuuUuUUo....',
'...ouuuuuUuUuUUo....',
'...obbbbbbbBbBBo....')
coif = 3, @(
'......ooooooo.......',
'....oovuvuuuUoo.....',
'....ovuvuuuUuUUo....',
'...ovuuuuuUuUUUo....',
'...ouuuuuuuUuUUo....',
'...oUUhhhuUuUUUo....')
straw = 1, @(
'.......ooooo........',
'......ovuvuUo.......',
'.....ovuvuuUUo......',
'.....obbbbbBBo......',
'.oooovuvuuuUuUooo...',
'ovuvuvuuuUuUuUUUUo..',
'.ooooooooooooooooo..')
hood = 2, @(
'.......oooooo.......',
'.....oovuvuuUoo.....',
'....ovuvuuuUuUUo....',
'...ovuvuuuUuUuUUo...',
'...ouuuuuuuUuUUUo...',
'...oUUUUUuuuUuUUo...',
'...ohhshhUuuuUUUo...',
'....oseWssUuUuUUo...',
'....oseWssUuuUUUo...',
'...osqsssSUuUUUo....',
'....oSssSSUUUUUo....')
helmet = 0, @(
'.........oo.........',
'.......oomMoo.......',
'......ommmMMMo......',
'.....omimmmMMNo.....',
'....omimmmmMMMNo....',
'....ommmmmmMMMNo....',
'...obbbbbbbbBBBBo...',
'...omMshssNMNMNNo...',
'...omMsSSSMNMNMNo...',
'....oMeWssNMNMNo....',
'....oMeWssMNMNNo....',
'...osqsssSNMNMo.....',
'....oSssSSMNMNo.....')
floppy = 1, @(
'............oooo....',
'.....oooooooiwio....',
'...oovuvuuuUwio.....',
'..ovuvuuuuUwUUUo....',
'..ouuuuuuUuUuUUUo...',
'..obbbbbbbbBbBBBo...')
tonsure = 3, @(
'......ooooooo.......',
'....ooqqsssssoo.....',
'....oqqsssssSSSo....',
'...ohssssssSsShHo...',
'...ohhhhhHhHhHHo....')
band = 6, @(
'...obbbbbbbBbBBo....',
'...oBBBBBBBBBBBBo...')
}

function Set-Letters($part, [hashtable]$swap) {
	$table = New-Object 'Collections.Generic.Dictionary[char,char]'
	foreach ($pair in $swap.Values) { $table[[char]$pair[0]] = [char]$pair[1] }
	$rows = foreach ($row in $part[1]) {
		-join ($row.ToCharArray() | ForEach-Object { if ($table.ContainsKey($_)) { $table[$_] } else { $_ } })
	}
	return $part[0], @($rows)
}
# The far leg takes the darker shade, so swap shades when the other leg leads.
$otherLeg = @{ 1 = 'pP'; 2 = 'Pp'; 3 = 'kK'; 4 = 'Kk' }
$bareSkin = @{ 1 = 'Lq'; 2 = 'ts'; 3 = 'TS' }

# Colour ramps: light, mid, dark, outline. Hue shifts and contrast follow vanilla townsfolk.
$ramp = @{
	fair    = '#FFAD8C', '#EF845A', '#D65A31', '#37170C'
	pale    = '#FEDABD', '#F4C097', '#D57945', '#481E10'
	deep    = '#A9826C', '#8D6B59', '#6D4E47', '#2A1A16'
	brown   = '#D98B2F', '#AE650E', '#6E3E0E', '#361E07'
	umber   = '#7E6B5C', '#59452B', '#3F2F1C', '#1F170C'
	leather = '#A7735A', '#7D4A30', '#5A3322', '#2A170E'
	black   = '#4E5055', '#373439', '#26262B', '#141418'
	ginger  = '#EE8A3A', '#C04D18', '#8E3410', '#401A07'
	blond   = '#FFE75A', '#CEBD10', '#8F7610', '#43350A'
	grey    = '#DBD6D6', '#989595', '#676C70', '#2C2E33'
	linen   = '#C6C4AA', '#A7A67D', '#686854', '#323225'
	white   = '#F5F5F5', '#CAD2E0', '#8EA0BB', '#3F4C63'
	denim   = '#7F9FD5', '#5F7597', '#434E63', '#1F2430'
	red     = '#D8260C', '#A00A04', '#620000', '#2E0000'
	blue    = '#5C7BE6', '#2F4CB4', '#1E2F7C', '#0C1338'
	teal    = '#8CB2BD', '#4F8E9A', '#33606C', '#18232A'
	green   = '#7FB32A', '#4C7F12', '#2F5510', '#16290A'
	purple  = '#9530D9', '#6E1EA4', '#48146C', '#250A3A'
	gold    = '#FFD94A', '#E2AD0C', '#9A6A08', '#432C05'
	straw   = '#F2D667', '#CDA32F', '#8E6A1C', '#40300C'
	steel   = '#C3CBD6', '#8B95A3', '#5C6472', '#23272F'
}
# t tunic, p legs, h hair, u hat, b trim, a apron, c cloak, s skin, e eyes.
$folk = [ordered]@{
	Reeve      = @{ t = 'purple'; p = 'umber'; h = 'grey'; u = 'red'; b = 'gold'; c = 'red'; s = 'fair'; e = '#24407A'; hat = 'cap'; robe = $true }
	Mason      = @{ t = 'teal'; p = 'umber'; h = 'brown'; u = 'linen'; b = 'leather'; a = 'linen'; s = 'fair'; e = '#3F2A14'; hat = 'coif' }
	Farmer     = @{ t = 'green'; p = 'denim'; h = 'umber'; u = 'straw'; b = 'leather'; s = 'fair'; e = '#2F5A1C'; hat = 'straw' }
	Woodcutter = @{ t = 'brown'; p = 'umber'; h = 'brown'; u = 'green'; b = 'leather'; c = 'green'; s = 'fair'; e = '#2F5A1C'; hat = 'hood' }
	Quarrier   = @{ t = 'linen'; p = 'denim'; h = 'black'; u = 'red'; b = 'red'; s = 'deep'; e = '#1A3A22'; hat = 'band' }
	Merchant   = @{ t = 'blue'; p = 'linen'; h = 'blond'; u = 'purple'; b = 'gold'; s = 'pale'; e = '#24407A'; hat = 'floppy' }
	Blacksmith = @{ t = 'white'; p = 'umber'; h = 'umber'; u = 'leather'; b = 'leather'; a = 'leather'; s = 'fair'; e = '#24407A'; hat = 'band'; bare = $true }
	Guard      = @{ t = 'steel'; p = 'umber'; h = 'brown'; u = 'steel'; b = 'gold'; c = 'blue'; d = 'blue'; s = 'fair'; e = '#3F2A14'; hat = 'helmet' }
	Adventurer = @{ t = 'leather'; p = 'denim'; h = 'ginger'; u = 'teal'; b = 'gold'; c = 'teal'; s = 'pale'; e = '#2F5A1C'; hat = 'hood' }
	Priest     = @{ t = 'white'; p = 'umber'; h = 'brown'; u = 'linen'; b = 'gold'; s = 'pale'; e = '#3F2A14'; hat = 'tonsure'; robe = $true }
	Scholar    = @{ t = 'black'; p = 'umber'; h = 'grey'; u = 'black'; b = 'red'; s = 'pale'; e = '#24407A'; hat = 'cap'; robe = $true }
}
$letters = @{ t = 'LtT'; p = '.pP'; h = 'lhH'; u = 'vuU'; b = '.bB'; a = '.aA'; c = '.cC'; d = '.dD'; s = 'qsS' }

# Legs, far arm, near arm, body bob, swapped legs. Villager.cs relies on this order, and on where the
# near fist is in the last three: 0 stand, 1 airborne, 2-7 walk, 8 sit, 9-11 swing.
$frames = @(
	@('stand', 'down', 'down', 0, 0), @('wide', 'forward', 'raised', 0, 0),
	@('wide', 'forward', 'back', 0, 0), @('half', 'down', 'down', 0, 0), @('pass', 'down', 'down', 1, 0),
	@('wide', 'down', 'forward', 0, 1), @('half', 'down', 'down', 0, 1), @('pass', 'down', 'down', 1, 1),
	@('sit', 'down', 'down', 0, 0),
	@('stand', 'forward', 'raised', 0, 0), @('stand', 'down', 'extended', 0, 0), @('half', 'down', 'lowered', 0, 0))

function Get-Color($hex) { [Drawing.ColorTranslator]::FromHtml($hex) }

# $edge maps a letter to its outline colour. Without it, outlines are a dark shade of whatever they surround.
function Write-Grid($bmp, $grid, $w, $h, $top, $map, $edge) {
	for ($y = 0; $y -lt $h; $y++) {
		for ($x = 0; $x -lt $w; $x++) {
			$c = $grid[$x, $y]
			if ($c -eq [char]0) { continue }
			if ($c -ceq [char]'o') {
				$n = 0; $rr = 0; $gg = 0; $bb = 0; $votes = @{}
				for ($dy = -1; $dy -le 1; $dy++) {
					for ($dx = -1; $dx -le 1; $dx++) {
						$nx = $x + $dx; $ny = $y + $dy
						if ($nx -lt 0 -or $ny -lt 0 -or $nx -ge $w -or $ny -ge $h) { continue }
						$q = $grid[$nx, $ny]
						if ($q -eq [char]0 -or $q -ceq [char]'o') { continue }
						$t = $map[$q]; $rr += $t.R; $gg += $t.G; $bb += $t.B; $n++
						# Touching sides count for more than corners.
						if ($edge) { $votes[$edge[$q]] += $(if ($dx -and $dy) { 1 } else { 3 }) }
					}
				}
				if ($votes.Count) { $color = Get-Color ($votes.GetEnumerator() | Sort-Object Value, Name -Descending | Select-Object -First 1).Name }
				elseif ($n) { $color = [Drawing.Color]::FromArgb([int]($rr / $n * 0.3), [int]($gg / $n * 0.25), [int]($bb / $n * 0.32)) }
				else { $color = Get-Color '#2A1C24' }
			}
			else { $color = $map[$c] }
			for ($py = 0; $py -lt 2; $py++) { for ($px = 0; $px -lt 2; $px++) { $bmp.SetPixel($x * 2 + $px, ($top + $y) * 2 + $py, $color) } }
		}
	}
}

function New-Map { New-Object 'Collections.Generic.Dictionary[char,Drawing.Color]' }

# What changes about everyone's clothes in each later age. Saved as Name_1 and so on, which Villager.Sleep.cs relies on.
$ageLooks = @{
	1 = @{ b = 'steel'; p = 'denim'; c = 'leather' }
	2 = @{ b = 'gold'; p = 'black'; c = 'blue' }
	3 = @{ b = 'gold'; p = 'white'; c = 'purple' }
}
$looks = [ordered]@{}
foreach ($name in $folk.Keys) {
	$looks[$name] = $folk[$name]
	foreach ($age in 1..3) {
		$look = $folk[$name].Clone()
		foreach ($k in $ageLooks[$age].Keys) { $look[$k] = $ageLooks[$age][$k] }
		$looks["${name}_$age"] = $look
	}
}

foreach ($name in $looks.Keys) {
	$f = $looks[$name]
	$map = New-Map
	$edge = New-Object 'Collections.Generic.Dictionary[char,string]'
	function Add-Ramp([string]$chars, $tones) {
		for ($i = 0; $i -lt 3; $i++) {
			if ($chars[$i] -ne [char]'.') { $map[$chars[$i]] = Get-Color $tones[$i]; $edge[$chars[$i]] = $tones[3] }
		}
	}
	foreach ($k in $letters.Keys) { if ($f[$k]) { Add-Ramp $letters[$k] $ramp[$f[$k]] } }
	Add-Ramp '.kK' $ramp.leather
	Add-Ramp 'mMN' $ramp.steel
	Add-Ramp '.fF' $ramp.gold
	Add-Ramp 'iw.' $ramp.white
	Add-Ramp 'W..' ('#F7F7F7', '', '', $ramp[$f.s][3])
	Add-Ramp 'e..' ($f.e, '', '', $ramp[$f.s][3])

	$bmp = New-Object Drawing.Bitmap ($W * 2), ($H * 2 * $frames.Count)
	for ($i = 0; $i -lt $frames.Count; $i++) {
		$legName, $farName, $nearName, $bob, $swap = $frames[$i]
		$leg = $legs[$legName]; if ($swap) { $leg = Set-Letters $leg $otherLeg }
		$far = $farArms[$farName]; $near = $nearArms[$nearName]
		if ($f.bare) { $far = Set-Letters $far $bareSkin; $near = Set-Letters $near $bareSkin }

		$parts = @()
		if ($f.c) { $parts += , @($cloak, $bob) }
		$parts += , @($leg, 0)
		$parts += , @($far, $bob)
		if ($f.robe -and $legName -ne 'sit') { $parts += , @($robe, 0) }
		$parts += , @($torso, $bob)
		if ($f.a) { $parts += , @($apron, $bob) }
		$parts += , @($head, $bob)
		$parts += , @($hats[$f.hat], $bob)
		if ($f.d) { $parts += , @($shield, $bob) }
		$parts += , @($near, $bob)

		$grid = New-Object 'char[,]' $W, $H
		foreach ($p in $parts) {
			$y = $p[0][0] + $p[1]
			foreach ($row in $p[0][1]) {
				for ($x = 0; $x -lt $W; $x++) { if ($row[$x] -ne [char]'.') { $grid[$x, $y] = $row[$x] } }
				$y++
			}
		}
		Write-Grid $bmp $grid $W $H ($i * $H) $map $edge
	}
	$bmp.Save((Join-Path $content "NPCs\$name.png"), [Drawing.Imaging.ImageFormat]::Png)
	$bmp.Dispose()
}

$items = [ordered]@{
	Denier = @{ colors = @{ a = '#F4F1E4'; b = '#C9CCD2'; c = '#8E95A3' }; art = @(
'..oooo..',
'.oaabbo.',
'oabcbbco',
'oacccbco',
'oabcbbco',
'oabbbcco',
'.obccco.',
'..oooo..') }
	ArmingSword = @{ colors = @{ a = '#F2F6FA'; b = '#B9C4D2'; c = '#7F8CA0'; g = '#F2C94C'; d = '#B9822C'; r = '#8A4A30' }; art = @(
'................ooo.',
'...............oaao.',
'..............oabco.',
'.............oabco..',
'............oabco...',
'...........oabco....',
'..........oabco.....',
'.........oabco......',
'........oabco.......',
'.......oabco........',
'......oabco.........',
'..oo.oabco..........',
'.ogdoabco...........',
'.ogddbco............',
'..ogddo.............',
'..orgddo............',
'.orroogdo...........',
'orro..oo............',
'ogdo................',
'.oo.................') }
	KiteShield = @{ colors = @{ a = '#5B7FCF'; b = '#3F5EAC'; c = '#2C4384'; g = '#F2C94C'; d = '#B9822C' }; art = @(
'....oooooo....',
'..oogggdddoo..',
'.oggaagdbbddo.',
'.ogaaagdbbbdo.',
'ogaaaagdbbbbdo',
'ogggggggdddddo',
'ogggggggdddddo',
'ogaaaagdbbbbdo',
'.ogaaagdbbbdo.',
'.ogaaagdbbbdo.',
'..ogaagdbbdo..',
'..ogaagdbcdo..',
'...ogagdcdo...',
'...oggddddo...',
'....ogddo.....',
'.....ooo......') }
	WarHorn = @{ colors = @{ a = '#F6E7C1'; b = '#D9B878'; c = '#A67C46'; g = '#F2C94C'; d = '#B9822C' }; art = @(
'.............ooo',
'...........oogdo',
'..........oaggdo',
'.........oaabgdo',
'........oaabbcdo',
'.......oaabbcoo.',
'oo...ooaabbco...',
'ogoooaaabbco....',
'ogdaaabbbco.....',
'.odbbbbcco......',
'..occccoo.......',
'...oooo.........') }
	BuildersSeal = @{ colors = @{ a = '#E8695C'; b = '#B8363A'; c = '#7E2030'; g = '#F2C94C'; d = '#B9822C' }; art = @(
'....oooo....',
'..ooaabboo..',
'.oaaggggbbo.',
'.oagbbbbgbo.',
'oaagbggbgbco',
'oabgbggbgbco',
'oabgbbbbgcco',
'.obbggggcco.',
'.obgobbogco.',
'..ogdoogdo..',
'..ogdoogdo..',
'...oo..oo...') }
	FoundersKeystone = @{ colors = @{ a = '#8FA6D8'; b = '#5D74B0'; c = '#3D4E84'; g = '#9CF2E4'; d = '#4CB8B4' }; art = @(
'oooooooooooooo',
'oaaaaabbbbbbco',
'oabbbbbbbbbcco',
'.oabbggggbbco.',
'.oabgddddgbco.',
'.oabgdggdgbco.',
'..oabgddgbco..',
'..oabbggbbco..',
'..oabbbbbbco..',
'...oabbbbco...',
'...obbbccco...',
'...oooooooo...') }
}
foreach ($name in $items.Keys) {
	$art = $items[$name].art; $w = $art[0].Length; $h = $art.Count
	$map = New-Map
	foreach ($k in $items[$name].colors.Keys) { $map[[char]$k] = Get-Color $items[$name].colors[$k] }
	$grid = New-Object 'char[,]' $w, $h
	for ($y = 0; $y -lt $h; $y++) { for ($x = 0; $x -lt $w; $x++) { if ($art[$y][$x] -ne [char]'.') { $grid[$x, $y] = $art[$y][$x] } } }
	$bmp = New-Object Drawing.Bitmap ($w * 2), ($h * 2)
	Write-Grid $bmp $grid $w $h 0 $map
	$bmp.Save((Join-Path $content "Items\$name.png"), [Drawing.Imaging.ImageFormat]::Png)
	$bmp.Dispose()
}

if ($Preview) {
	# Contact sheet: one row per villager with a column per frame, then the items.
	$sheet = New-Object Drawing.Bitmap ($frames.Count * 80), (($folk.Count + 1) * 112)
	$g = [Drawing.Graphics]::FromImage($sheet); $g.Clear((Get-Color '#7FA8D8'))
	$g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
	$row = 0
	foreach ($name in $folk.Keys) {
		$img = [Drawing.Image]::FromFile((Join-Path $content "NPCs\$name.png"))
		for ($i = 0; $i -lt $frames.Count; $i++) {
			$g.DrawImage($img, (New-Object Drawing.Rectangle ($i * 80), ($row * 112), 80, 112), (New-Object Drawing.Rectangle 0, ($i * 56), 40, 56), 'Pixel')
		}
		$img.Dispose(); $row++
	}
	$x = 10
	foreach ($name in $items.Keys) {
		$img = [Drawing.Image]::FromFile((Join-Path $content "Items\$name.png"))
		$g.DrawImage($img, $x, ($row * 112 + 10), $img.Width * 2, $img.Height * 2); $x += $img.Width * 2 + 20; $img.Dispose()
	}
	$g.Dispose(); $sheet.Save($Preview); $sheet.Dispose()
}
