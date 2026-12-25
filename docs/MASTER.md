# Hearthvale: master document

Written 25 December 2026, from the code as it stands on the branch `feature/village-foundation`. It is meant to be enough to
carry on in a fresh session, or to rebuild from scratch, without the conversation that led here.

Contents: 1 State · 2 Vision · 3 The owner's decisions · 4 What the mod does · 5 How the code is organised ·
6 Lessons already paid for · 7 Testing · 8 Known problems · 9 What comes next · 10 If it is rebuilt from scratch

## 1. State

- **Works and has been played by the owner**: the village, professions, economy, quests, reputation, quarry, adventurers,
  bosses, roads. The chat adventurer has been tried too, before its replies were reworked.
- **Works in automated tests, never seen in the running game**: short chat replies, following on foot, magic mirrors, raids,
  repairs, skills and mood, the university, ages and their outfits.
- **Not started**: see section 9.
- **Never tested**: multiplayer, and how the newest art and animations look and feel in play.
- **Git**: everything described here is committed on `feature/village-foundation`. The branch has no upstream; the owner pushes
  with GitHub Desktop. Ask before committing.
- **Installed copy**: the one in the owner's game is from before this document. They update it with Build + Reload.

## 2. Vision

A Terraria take on the Minecraft mod Millénaire, with ideas from MineColonies. One smart civilisation, the Normans, lives near
spawn. It gathers, builds, trades, defends itself, explores and grows whether or not the player helps, and helping is
worthwhile. It should feel like living people in Terraria's own style, and like a town advancing through the ages in an RTS.

- PC, stable tModLoader (built against 2026.10.3.1, Terraria 1.4.4.9). Singleplayer first. Showing it to friends in
  multiplayer would be nice one day, so the code avoids making that impossible, but it is untested.
- One civilisation. No player-founded villages and no wars between civilisations.
- Art and design are left to Claude, matching vanilla Terraria.

## 3. The owner's decisions

These came from the owner while playing. They override general design sense.

**Villagers**
- They look like Terraria characters: vanilla palette, proportions and outlines.
- They pick up everything they harvest at once by walking over it, and carry at least 100 items.
- They only pick up what suits their job, and work at it actively through the day.
- Spoken to, they say what they are doing: sleeping, taking a break, working.
- They sleep lying in their beds, and can reach their rooms.
- Nobody ever teleports. Nothing in Terraria does, except by magic mirror. So they walk, or use a mirror if that is quicker.
- Someone stuck turns round and jumps out. The mirror is the last resort.
- They fight back, and guards have weapons.

**Building**
- Half the original speed (now 24 ticks a block).
- Dense and tall, not spread out: second floors and basements. Houses are upgraded as the village needs more room.
- Houses have chairs, although vanilla housing rules must not count them.
- The mason has to be there. Nothing appears by itself while the player is watching.
- Decoration between buildings: roads, fences, lamp posts. Bridges have hammered platform stairs, and posts that reach both
  the deck and the ground. Nothing ugly over lakes or around big trees.
- One thing is finished before the next is started.
- When a block of the player's is in the way of building or travel, the main chat says so and where.

**Quarry**
- A vertical shaft 8 wide near the quarrier's lodge, with platform stairs to climb out. It goes to the underworld.
- Quarriers of one lodge share a quarry. They cope with lava.
- At the bottom they build a floor that meets the doors of the obsidian houses, to fight the Wall of Flesh on.
- Quarriers start with an iron pickaxe. Better ones are made from ore the village really has. The same goes for weapons.

**Adventurers**
- They leave town, explore caves with ropes and platforms, and enter caves the quarry breaks into.
- They loot chests (and bring the chest itself home), smash pots and break traps, wear and wield better things they find,
  and put the rest in the storehouse. Chests the player has opened are the player's.
- They look for ore the village needs. A floating island comes first once they have enough rope.
- They show on the map by their head. The player can buy their finds for deniers.
- They talk in the normal chat from anywhere, like another player. Replies are short, useful and not cringeworthy, and they
  do what is asked. A mention of a boss is not a request to fight it.

**Bosses**
- When the village is ready for the next boss it says so in chat: "The Normans are prepared to challenge X". The player can
  then call for the fight when the boss's natural conditions are met. Near the village, guards help; elsewhere, only
  adventurers come.
- Repeatable every few days. After a loss they are weary and need longer.

**Player**
- Reputation is a kind of karma. Storing things and taking them back out must not lower it. Quests count what is in the
  storehouse. Early quests must be possible early.

**Vanilla townsfolk**
- The village builds houses for them now and then, never next to someone they dislike, and near someone they like if
  possible. They remark on the Normans' hospitality.

**Newest requests**
- Skills and happiness: people get better at their jobs, and care about food, homes and safety. Losing someone experienced
  should hurt.
- A university that unlocks upgrades.
- Fairly regular raids by goblins or bandits at night, with a warning first. Guards and the watchtower matter. Losing means
  repairs.
- Ages, held back by bosses (King Slime and the Eye first). Each new age reworks the style of all buildings and outfits.

**Working together**
- The owner tests in the game and sends screenshots. They like to be able to play between rounds of work.
- They asked for clear documentation and a fresh start for the session, with as much testing as needed.

## 4. What the mod does

Numbers here are from the code. The file named is where to change them.

### Founding (`VillageFounder`)
The last step of world generation finds land 80 to 450 tiles from spawn, levels a plot and raises the hall. Worlds made without
the mod have no village. If there is no fair land the player is told so. The village owns 60 tiles to each side of the hall and
claims 15 more whenever it runs out of room, up to 500.

### People (`VillageState`, `Professions`, `VillagerNames`)
Reeve (quests, buys goods), Mason, Farmer, Woodcutter, Quarrier, Merchant, Blacksmith, Guard, Priest (heals), Adventurer,
Scholar. NPCs are not saved: they are recreated from `VillagerRecord`s. The dead are replaced by a newcomer at dawn, who starts
with no skill.

### Goods (`Economy`, `Storehouse`)
Wood, stone and food. A new village has 40/30/20. Everyone together brings in 20 wood and 15 stone a day. Specialists carry home
roughly 80 wood, 60 stone or 30 food each. Everyone eats 4 food a day; with none left, other work halves. The storehouse holds
600, then 1500 and 4000 as it grows (250 without one). Its chests are real. The village tracks what the player put in, so
taking it back is free and taking more is theft.

The reeve pays 1 denier for 10 goods. 40 goods given are worth 1 Standing.

### Growth (`Blueprint`, `Construction`, `PlotFinder`, `Roads`, `Decor`)
`Blueprint.GrowthOrder`: Cottage, Storehouse, Lodge, Farmstead, Market, Smithy, Watchtower, Chapel, Guildhall, University.
Enlargements (upper floors and cellars) come in between, from the fourth building on, for the cottage, storehouse (twice),
lodge, smithy, farmstead, guildhall, hall and chapel. Blueprints are drawn as rows of letters:

| Letter | Meaning | Letter | Meaning |
|---|---|---|---|
| B, R, W, F | brick, roof, timber, floor (depends on the age) | D | doorway |
| P | platform | I | timber beam |
| w, s | wood or stone wall (depends on the age) | g | glass wall |

Order of the mason's work: raid repairs or reworking for a new age, then roads, then the building in hand, then decoration and
repairs. The village plans one building at a time and saves up for it.

### Quarry and underworld (`Quarry`, `Causeway`, `Ores`)
The shaft is dug one row at a time with a step on each. Water and lava are drained and bricked off; dry caves stay open. It
stops for anything of the player's, the Dungeon, or a block too hard for the pickaxe. In the underworld the quarriers lay a floor
up to 300 tiles to each side.

### Gear (`Outfitting`, `Treasure`)
Iron, silver/tungsten, gold/platinum, demonite/crimtane, hellstone; then cobalt, mythril and adamantite for pickaxes only. Each
step costs 20 to 40 ore. Adventurers wear up to 3 accessories they find.

### Adventurers (`Adventurer`, `CavePaths`, `FindsShop`)
They set out by day, though not late in the afternoon, follow a planned route and come back when hurt (below 35% health) or full. `CavePaths`
finds routes on foot with ropes and platforms.

### Following (`Villager.Following`, `Villager.Mirror`)
In sight and on the level they just walk. Otherwise `CavePaths.Search` looks for a way, 800 nodes a tick so the game never
stalls. It compares walking with "mirror home, then walk". A mirror counts as 40 tiles of walking and can be used again after 30
seconds. With no way at all they say so and wait.

### Quests and Standing (`Quest`, `QuestLog`, `Reputation`)
Eight story quests in order (FirstRoof, Stores, Forge, Eye, Seal, OldKeeper, Keystone, DeepFire) and nine kinds of errand.
Standing runs from -100 to 100:

| Rank | From | Prices |
|---|---|---|
| Outlaw | -100 | turned away |
| Distrusted | -39 | 1.5× |
| Stranger | 0 | 1× |
| Friend | 20 | 0.9× |
| Trusted | 50 | 0.8× |
| Kin | 80 | 0.7× |

### Bosses (`BossHunt`)
King Slime, Eye, Eater/Brain, Queen Bee, Skeletron, Deerclops, Wall of Flesh, the three mechanical bosses, Plantera, Golem.
Each needs a gear level and a number of adventurers. Rest: 2 days after a win, 3 after a loss.

### Guests (`Guests`)
Guest houses with two rooms, at most 8, at least 3 days apart, from the fourth building on.

### Chat (`Common/Talk`)
`Conversation` catches chat aimed at an adventurer and works in two steps. **Sort**: the model answers with one word out of a
fixed list (come, go home, challenge, nothing). The mod carries that out. **Speak**: the model writes one short line, given only
the facts that the question touches on. Without the model, stock answers cover the common questions. Nods and thanks never reach
the model.

`LocalModel` runs llama.cpp's server on the loopback address. It expects `C:\Users\<user>\Hearthvale\llama` and `\model`
(settable in the mod's config). The owner has Qwen3.5 4B Q4_K_M there, on a card with room for it beside the game. Measured: 0.3
to 0.6 s a reply, about 3 GB of video memory and 3.5 GB of RAM. It never refused talk of killing, so an uncensored model is not
needed. If the owner finds it flat, the first to try is Gemma 4 E4B (4.64 GB). **Ask before downloading.**

### Raids (`Raids`, `Raiders`)
From the fifth building on, every 4 to 7 days, one night. With a watchtower the warning comes at dawn; without, late in the
afternoon. 3 raiders plus one for every two buildings and every two past raids, up to 14, from the left or right end of the road.
A third of raids are bandits. They get tougher with each raid, after Skeletron and in hardmode. They go for people, then break
pieces off buildings and steal goods. Guards and adventurers go out to meet them and everyone else stays in. A raid ends when
all are dead, at dawn, or when they have broken enough. Player-placed blocks and chests are never touched. After damage, repairs
come before any new building. Helping earns Standing and deniers. A blood moon or an invasion postpones it.

### Skills and mood (`Wellbeing`)
Five levels from novice to master, by ticks of work done. Each adds 10% speed and 10% damage. Mood runs from 0 to 100 and moves
at most 12 a day towards a target set by food, a bed, recent raids and deaths, damage, guards and the chapel. It changes speed by
up to 15% either way. Villagers tell the player their level, mood and chief complaint.

### University (`Research`, `Scholar`)
The player picks a topic by talking to the scholar; otherwise the scholar picks one when goods are spare.

| Topic | Effect | From age |
|---|---|---|
| Masonry | mason 25% faster | Timber |
| Crop Rotation | farmers bring in half as much again | Timber |
| Better Tools | gatherers 20% faster | Timber |
| Beacons | guards see 50 tiles, not 35 | Timber |
| Medicine | healing 4× | Timber |
| Bookkeeping | prices 10% lower, 1 denier for 8 goods | Timber |
| Fortification | raiders do half the damage to buildings | Stone |
| Drill | 20% more damage | Stone |
| Steelwork | another 20% damage | Castle |
| Great Works | mason 50% faster | Imperial |

### Ages (`Ages`)

| Age | Needs | Cost | Buildings |
|---|---|---|---|
| Timber | the start | | grey brick, boreal and plain wood |
| Stone | King Slime and the Eye | 120 wood, 200 stone | stone slab, red brick roofs |
| Castle | Skeletron | 200 wood, 350 stone | iron brick, blue dynasty roofs |
| Imperial | hardmode | 300 wood, 500 stone | marble, red dynasty roofs, gold floors |

The village stops new building to save up, then the mason swaps every block and wall where it stands. Furniture stays as it
is. Each age has its own outfits (`Name_1.png` to `Name_3.png`) and 5% more damage.

## 5. How the code is organised

- **`VillageState`** is everything that is remembered: plain data, no NPCs or tiles. `VillageSystem.Village` is the only one.
- **The world is compared with a plan, and progress is not stored.** Construction, roads, decoration, quarry and causeway look
  for the next difference and fix it. That is why a reload, an explosion or a raid needs no special case. Keep to this.
- **`VillageSystem.PostUpdateWorld`** runs the village. By day, every tick: `Economy.Work`, `Construction.Update`. Always:
  `Raids.Update`. Once a second: spawning, storehouse, gear, quests, bosses, guests, ages, quarries. `StartDay` runs at dawn.
- **`Villager`** is one class in several files: `.cs` (day, travel, getting unstuck), `.Work`, `.Combat`, `.Climbing` (courses:
  moving along points without collision), `.Following`, `.Mirror`, `.Sleep`, `.Cargo`. Professions override `FindJob`,
  `Collects`, `HasPlans`, `NightPost` and so on.
- **`VillageProtection`** records every block and wall the player places near the village. `Construction.Working` is true while
  the village itself changes tiles, so that its work is not taken for vandalism.
- **`Construction.IsHeld`** makes roadside work wait for the mason when a player is watching.
- **`Obstructions.Report`** is how anything that is blocked tells the player.
- **Saves**: `SaveVersion` is 6. New fields since have been added without a new version, by giving a default when missing.
  Snapshots are made between ticks because the game saves on another thread.
- **Art**: `Tools/Make-Sprites.ps1` draws villagers, outfits per age and items as letter grids. Frames are 40×56, 12 per sheet, in
  an order that `Villager.cs` relies on. The map icon is not made by the script.
- **`/village`** in chat shows the village's state, stock, plans and people.

## 6. Lessons already paid for

- **OneDrive breaks Build + Reload.** The project is in a OneDrive folder, which marks tModLoader's `compile_temp` read-only.
  "Access denied" on it is not a mod error. Pause OneDrive before building, or delete the empty folder.
- **A clean build does not mean the mod loads.** Static fields start in the order they are written. `Blueprint.Styles` has to
  come before the blueprints, or loading crashes.
- **Kept `.partial` reports mislead.** If a server never starts its test, an old partial file looks like progress.
- **Placing furniture can fail silently.** A torch in a bookcase's space stopped it from ever being placed. Two pieces of
  furniture must not overlap. The test "X complete after a day" catches this.
- **Something that cannot be mended must not hold up the rest.** Pass over it and come back.
- **Searches must be spread over ticks.** One route search in a single tick froze the game for half a second.
- **Start a route from firm ground**, not from a slope or in mid-air (`CavePaths.Foothold`).
- **Pooled HTTP connections to the model go stale** and give a red error in chat. Each request closes its own.
- **A small model repeats whatever it is told.** Give it only the facts the question needs, and strip anything in brackets.
  Let code decide actions and boss conditions.
- **Vanilla furniture and NPC rules**: beds need clear space, doors cannot close on someone, and `Chest` contents have to be
  emptied before breaking.
- **On the test server** `Main.myPlayer` is 255 and the stand-in player is number 0. Nothing that draws can be tested there.

## 7. Testing

`Tools/Testing/Test-Mod.ps1` builds a debug version and runs it on hidden servers with their own save folders. The checks are in
`CoreSmokeTestSystem.cs` and only exist in debug builds. Each world grows a whole village at high speed, plays a normal day and
night, then tries every feature: about 300 checks in one to two minutes.

- `ok` / `FAIL` lines are checks. `INFO` and other lines are for finding out why.
- `-Worlds` takes copies of real worlds. Those have found bugs that fresh ones did not.
- `-Mode Reload` checks that everything survives saving. `-Mode Model` talks to the real model; close the game first.
- Seeds used so far: 1103, 1105, 1201, 1202, 2101, 3001 to 3008, 5005, 607, 7101 to 7108, 7203 to 7205, 7301 to 7304, 7401 to
  7405, 7501 to 7506, 7601 to 7605, 7701 to 7704.
- Five servers at once is comfortable on the owner's computer.

**Results on 25 December 2026**
- Before raids, skills, university and ages: 54 worlds, 15,111 checks passed, 20 failed. Four saved villages came back the same.
- With them: 7 worlds, 2,165 passed, 9 failed. The full set has **not** been run with them yet.
- Save and reload with them: 3 worlds (1105, 3001, 3003) came back the same. 3001 also has the underworld problem.
- Every failure is explained in section 8.

Copies of three of the owner's worlds, taken for tests, are in the old session's temporary folder and may be gone. Make new
copies from `Documents\My Games\Terraria\tModLoader\Worlds`.

## 8. Known problems

1. **The party cannot always walk to the underworld** (8 of 54 worlds; seed 2101 shows it). The route search stops partway,
   so adventurers never reach the Wall of Flesh fight. In 2101 it had seen
   10,799 places when it ran out of ways on, well below its limit of 25,000, and got to about row 490 of 1,060. So something cuts
   the way down, perhaps in the quarry. Start with the `PARTY` and
   `CELL` lines in the report.
2. **No room for the university in some villages**, including a copy of the owner's own world. It needs 17 flat columns. The
   village then has no scholar, and keeps planning for it, which also makes it buy more than it should. A narrower or
   two-storey design, or an upper floor on an existing building, would solve it.
3. **Seed 3003**: an adventurer called from one cave to the far side sometimes moves more than two tiles in a tick without a
   mirror. It passed in the latest run, so it depends on chance.
4. **Raiders and guards can end up facing each other** out of reach until dawn (seen in seed 2101). It ends by itself.
5. **The larger cottage in one of the owner's worlds** stays blocked by a block of theirs. That is correct behaviour, and
   accounts for the four failures in `test4`.
6. **Some villages end up one bed short.**
7. **The model gets Terraria facts wrong** now and then. Don't trust its boss advice.

## 9. What comes next

In the order I would do it:

1. Fix problems 1 and 2 above.
2. Run the full set of worlds with raids, skills, university and ages in.
3. Have the owner play it. Things only they can judge: raid difficulty and frequency, how the mirror, sleeping villagers, new
   outfits and each age's buildings look, and whether the adventurer's replies are good.
4. Balance raids. In tests villages won 6 of 7 without the player, losing 0 or 1 people and 1 to 32 pieces of buildings; the
   lost one cost 64.
5. Round off ages: furniture, roads, fences and lamps still look the same in every age. Hats and tunics could change more too.
   Later ages could bring new buildings, not only new materials.
6. More for the watchtower to do in a raid, such as archers on top. At present it gives the earlier warning.
7. Ideas nobody has asked for yet: walls and gates as a university upgrade, festivals, a graveyard for villagers who died.
8. Multiplayer, if the owner wants to show friends.

## 10. If it is rebuilt from scratch

The recommendation is not to. The code passes nearly all its checks, and most of its value is in bugs that were found by playing
and are now covered by tests. Changing one system at a time, with this document and the tests, is safer and cheaper.

If it is rebuilt anyway, build in this order, testing each step in several worlds before the next: founding and saving; the
blueprint format and construction by comparison; player protection; roads; people and work; storehouse; quarry; combat; quests and
Standing; adventurers and route finding; bosses; guests; chat; raids; skills; university; ages. Keep `Make-Sprites.ps1`, the
blueprints, the localization file and the tests: they carry over as they are. Everything in sections 3 and 6 still holds.
