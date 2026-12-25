# Hearthvale

A tModLoader mod: a Norman village near spawn that builds, works, fights and grows by itself.

**Read [docs/MASTER.md](docs/MASTER.md) before changing anything.** It holds the design, the owner's decisions, how each
system works, known problems and what comes next. Keep it true: when a change makes a line in it wrong, fix the line in the
same change, and delete what no longer applies instead of adding a note about it.

## Rules

- Nothing the player placed is ever broken, moved or built over. Check `VillageState.IsPlayerPlaced` / `IsSupport` first.
- Nobody teleports. Villagers walk, climb or jump, or visibly use a magic mirror (`Villager.UseMirror`).
- Old saves must keep loading. New saved fields need a default for when they are missing.
- All text the player sees goes in `Localization/en-US_Mods.HearthVale.hjson`, in plain English.
- A clean build proves little: a mistake in a static table only shows when the mod loads. Run `Tools/Testing/Test-Mod.ps1`.
- Never open, change or test on the owner's real worlds. Test copies.
- Ask before committing, pushing or downloading anything.
- Sprites are drawn by `Tools/Make-Sprites.ps1`. Change the script and not the PNGs.

## Commands (Windows PowerShell 5.1)

```powershell
.\Tools\Testing\Test-Mod.ps1                # build, then five standard worlds side by side
.\Tools\Testing\Test-Mod.ps1 -Mode Reload   # save, restart and compare
.\Tools\Make-Sprites.ps1                    # redraw all art
```

The owner installs with **Workshop → Develop Mods → Build + Reload** in the game.
