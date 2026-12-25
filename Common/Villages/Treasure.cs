using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Chests that adventurers may help themselves to. Anything the player has placed or so much as looked into is
	/// taken to be theirs, and so is a chest with a name.
	/// </summary>
	public static class Treasure
	{
		private const int SkywareStyle = 13;
		private const int LowestIsland = 40;
		private const int MostDistant = 900;
		private const int PotReach = 3;
		private const int TrapReach = 5;

		// Boulders are left where they are, since breaking one sets it rolling. Without its plate it does no harm.
		private static bool IsTrap(int type) => type is TileID.Traps or TileID.PressurePlates or TileID.LandMine or TileID.Explosives or TileID.GeyserTrap;

		/// <summary>Call every tick. Remembers which chests the player uses.</summary>
		public static void NoteOpenChests(VillageState village)
		{
			foreach (Player player in Main.ActivePlayers) {
				if (player.chest >= 0 && Main.chest[player.chest] is Chest chest && village.BuildingAt(chest.x, chest.y) == null)
					village.PlayerPlaced.Add(VillageState.Pack(chest.x, chest.y));
			}
		}

		/// <summary>For a save from before chests were watched: whatever the player has seen may be in use.</summary>
		public static void NoteKnownChests(VillageState village)
		{
			foreach (Chest chest in Main.chest) {
				if (chest != null && WorldGen.InWorld(chest.x, chest.y, 20) && (Main.dedServ || Main.Map.IsRevealed(chest.x, chest.y)))
					village.PlayerPlaced.Add(VillageState.Pack(chest.x, chest.y));
			}
		}

#if DEBUG
		public static string Explain(VillageState village, Chest c)
		{
			Tile t = Main.tile[c.x, c.y];
			bool marked = Enumerable.Range(0, 4).Any(i => village.IsPlayerPlaced(c.x + i % 2, c.y + i / 2));
			return $"{c.x},{c.y} type {t.TileType}/{t.TileFrameX / 36} name '{c.name}' locked {Chest.IsLocked(c.x, c.y)} marked {marked} underground {CavePaths.IsUnderground(new Point(c.x, c.y + 1))} surface {Terrain.FindSurface(c.x, c.y - 79)} free {IsFree(village, c)} items {c.item.Count(i => i != null && !i.IsAir)}";
		}
#endif

		private static bool IsFree(VillageState village, Chest chest)
		{
			// The village does not see what the player builds further away than this.
			if (chest == null || Math.Abs(chest.x - village.Hall.Area.Center.X) >= MostDistant || chest.bankChest || !string.IsNullOrEmpty(chest.name) || !WorldGen.InWorld(chest.x, chest.y, 20))
				return false;
			Tile tile = Main.tile[chest.x, chest.y];
			if (!tile.HasTile || !TileID.Sets.BasicChest[tile.TileType] || Chest.IsLocked(chest.x, chest.y) || Main.wallDungeon[tile.WallType])
				return false;
			for (int x = chest.x; x <= chest.x + 1; x++) {
				for (int y = chest.y; y <= chest.y + 1; y++) {
					if (village.IsPlayerPlaced(x, y))
						return false;
				}
			}
			return village.BuildingAt(chest.x, chest.y) == null && (IsInSky(village, chest) || CavePaths.IsUnderground(new Point(chest.x, chest.y + 1)));
		}

		/// <summary>True for the chests of the floating islands.</summary>
		private static bool IsInSky(VillageState village, Chest chest)
		{
			Tile tile = Main.tile[chest.x, chest.y];
			return tile.TileType == TileID.Containers && tile.TileFrameX / 36 == SkywareStyle && chest.y < village.Hall.GroundY - LowestIsland;
		}

		public static List<Chest> InSky(VillageState village) => All(village).Where(c => IsInSky(village, c)).ToList();

		public static List<Chest> All(VillageState village) => Main.chest.Where(c => IsFree(village, c)).ToList();

		/// <summary>Empties a chest and breaks it up. Returns everything it held, and the chest itself. An empty list means it would not budge.</summary>
		public static List<(int Type, int Stack)> Take(VillageState village, Chest chest)
		{
			var loot = new List<(int, int)>();
			if (!IsFree(village, chest))
				return loot;
			foreach (Item item in chest.item) {
				if (item == null || item.IsAir)
					continue;
				loot.Add((item.type, item.stack));
				item.TurnToAir();
			}

			loot.AddRange(Break(village, chest.x, chest.y));
			return loot;
		}

		/// <summary>Breaks something, given its top left corner, and gathers up what falls out.</summary>
		private static List<(int Type, int Stack)> Break(VillageState village, int x, int y)
		{
			var loot = new List<(int, int)>();
			// By object, because a new item does not know its own index until it is first updated.
			var before = new HashSet<Item>(ReferenceEqualityComparer.Instance);
			foreach (Item item in Main.ActiveItems)
				before.Add(item);
			WorldGen.KillTile(x, y);
			if (Main.netMode == NetmodeID.Server)
				NetMessage.SendTileSquare(-1, x, y, 2, 2);
			foreach (Item item in Main.ActiveItems) {
				if (before.Contains(item) || Math.Abs(item.Center.X / 16 - x) > 4 || Math.Abs(item.Center.Y / 16 - y) > 4)
					continue;
				// Hearts and stars are of no use in a pack.
				if (ItemID.Sets.IsAPickup[item.type])
					continue;
				loot.Add((item.type, item.stack));
				item.TurnToAir();
			}
			// Do not keep coming back for one that will not break.
			if (Main.tile[x, y].HasTile)
				village.PlayerPlaced.Add(VillageState.Pack(x, y));
			return loot;
		}

		/// <summary>Whether someone standing here could get at a chest, with no wall between.</summary>
		public static bool CanOpen(Point feet, Chest chest) => CavePaths.IsBeside(feet, chest) && CanTouch(feet, chest.x, chest.y);

		/// <summary>The game's line of sight can fail for something right at their feet, so that is looked at first.</summary>
		private static bool CanTouch(Point feet, int x, int y, int size = 2) =>
			Enumerable.Range(0, size * size).Any(i => IsAtHand(feet, x + i % size, y + i / size)) || Collision.CanHitLine(new Vector2(feet.X * 16 + 4, feet.Y * 16 - 16), 8, 8, new Vector2(x * 16 + size * 8 - 4, y * 16 + size * 8 - 4), 8, 8);

		/// <summary>Any free chest close to a place, even with something in between.</summary>
		public static Chest Near(VillageState village, Point feet) =>
			Main.chest.FirstOrDefault(c => c != null && CavePaths.IsBeside(feet, c) && IsFree(village, c));

		/// <summary>A chest within reach that is free for the taking, or null.</summary>
		public static Chest Beside(VillageState village, Point feet) =>
			Main.chest.FirstOrDefault(c => c != null && CavePaths.IsBeside(feet, c) && IsFree(village, c) && CanOpen(feet, c));

		/// <summary>Right beside or beneath someone. The game's line of sight fails in passages one tile wide.</summary>
		private static bool IsAtHand(Point feet, int x, int y) => Math.Abs(x - feet.X) <= 1 && y >= feet.Y - 2 && y <= feet.Y;

		/// <summary>Breaks a trap, or whatever sets one off, within reach. Returns what is left of it, or null if there was none.</summary>
		public static List<(int Type, int Stack)> BreakTrap(VillageState village, Point feet)
		{
			for (int x = feet.X - TrapReach; x <= feet.X + TrapReach; x++) {
				for (int y = feet.Y - TrapReach; y <= feet.Y + 1; y++) {
					Tile tile = Main.tile[x, y];
					if (!tile.HasTile || !IsTrap(tile.TileType) || village.IsPlayerPlaced(x, y) || village.BuildingAt(x, y) != null || Main.wallDungeon[tile.WallType])
						continue;
					// Many are set into the wall, and can only be got at from the open side.
					bool inReach = new[] { (0, 0), (-1, 0), (1, 0), (0, -1), (0, 1) }.Any(d => !Terrain.IsGround(Main.tile[x + d.Item1, y + d.Item2]) && (IsAtHand(feet, x + d.Item1, y + d.Item2) || CanTouch(feet, x + d.Item1, y + d.Item2, 1)));
					if (inReach)
						return Break(village, x, y);
				}
			}
			return null;
		}

		/// <summary>Smashes a pot within reach, if there is one. Returns what was in it, or null if there was none.</summary>
		public static List<(int Type, int Stack)> SmashPot(VillageState village, Point feet)
		{
			for (int x = feet.X - PotReach; x <= feet.X + PotReach; x++) {
				for (int y = feet.Y - PotReach; y <= feet.Y + 1; y++) {
					Tile tile = Main.tile[x, y];
					if (!tile.HasTile || tile.TileType != TileID.Pots)
						continue;
					int left = x - tile.TileFrameX / 18 % 2, top = y - tile.TileFrameY / 18 % 2;
					bool isPlayers = Enumerable.Range(0, 4).Any(i => village.IsPlayerPlaced(left + i % 2, top + i / 2));
					if (!isPlayers && village.BuildingAt(left, top) == null && CanTouch(feet, left, top))
						return Break(village, left, top);
				}
			}
			return null;
		}
	}

	/// <summary>Works out what finds are worth to an adventurer: weapons against what the village makes, and accessories by what they do for someone who is not a player.</summary>
	public static class Finds
	{
		public const int MostWorn = 3;
		private const double MostImprovement = 2;

		/// <summary>What wearing something does.</summary>
		public readonly record struct Perks(int Defense = 0, int Healing = 0, float Speed = 0, float Haste = 0, bool Sturdy = false)
		{
			public double Worth => Defense + Healing * 4 + Speed * 15 + Haste * 35 + (Sturdy ? 3 : 0);
		}

		private static readonly Dictionary<int, Perks> Special = new() {
			[ItemID.BandofRegeneration] = new(Healing: 1), [ItemID.CharmofMyths] = new(Healing: 2),
			[ItemID.Aglet] = new(Speed: 0.05f), [ItemID.AnkletoftheWind] = new(Speed: 0.1f),
			[ItemID.HermesBoots] = new(Speed: 0.25f), [ItemID.FlurryBoots] = new(Speed: 0.25f), [ItemID.SailfishBoots] = new(Speed: 0.25f), [ItemID.SandBoots] = new(Speed: 0.25f),
			[ItemID.RocketBoots] = new(Speed: 0.1f), [ItemID.SpectreBoots] = new(Speed: 0.3f), [ItemID.LightningBoots] = new(Speed: 0.35f), [ItemID.FrostsparkBoots] = new(Speed: 0.35f),
			[ItemID.FeralClaws] = new(Haste: 0.12f), [ItemID.PowerGlove] = new(Haste: 0.12f),
			[ItemID.CobaltShield] = new(Sturdy: true), [ItemID.ObsidianShield] = new(Sturdy: true)
		};

		private static Item Sample(int type) => ContentSamples.ItemsByType[type];

		public static Perks PerksOf(int type) => Special.GetValueOrDefault(type) with { Defense = Sample(type).defense };

		private static bool IsWearable(int type) => Sample(type).accessory && !Sample(type).vanity && PerksOf(type).Worth > 0;

		/// <summary>Everything worn, taken together. Only the quickest boots count.</summary>
		public static Perks Total(IEnumerable<int> worn)
		{
			List<Perks> all = worn.Select(PerksOf).ToList();
			return all.Count == 0 ? default : new Perks(all.Sum(p => p.Defense), all.Sum(p => p.Healing), all.Max(p => p.Speed), all.Max(p => p.Haste), all.Any(p => p.Sturdy));
		}

		// Things that are thrust, thrown or cast do not suit the way villagers fight.
		private static bool IsBlade(Item item) => item.damage > 0 && item.CountsAsClass(Terraria.ModLoader.DamageClass.Melee) && item.useStyle == ItemUseStyleID.Swing
			&& !item.noMelee && !item.noUseGraphic && !item.consumable && item.pick + item.axe + item.hammer == 0;

		private static bool IsBow(Item item) => item.damage > 0 && !item.consumable && !item.noUseGraphic && item.useAmmo != 0 && (item.useAmmo == AmmoID.Arrow || item.useAmmo == AmmoID.Bullet);

		private static double Strength(Item item) => item.damage / (double)Math.Max(10, item.useAnimation);

		/// <summary>How much stronger a found weapon is than one the village made. 1 or less is not worth having.</summary>
		public static double Improvement(int found, int made) => found == 0 ? 0 : Math.Min(MostImprovement, Strength(Sample(found)) / Strength(Sample(made)));

		/// <summary>Keeps whatever of these finds improves on what someone has. Hands back the rest, along with anything outgrown.</summary>
		public static List<int> Outfit(VillagerRecord record, int gear, IEnumerable<int> finds)
		{
			var spare = new List<int>();
			var worn = new List<int>(record.Worn);
			var blades = new List<int> { record.Blade };
			var bows = new List<int> { record.Bow };
			foreach (int type in finds) {
				if (IsBlade(Sample(type)))
					blades.Add(type);
				else if (IsBow(Sample(type)))
					bows.Add(type);
				else if (IsWearable(type))
					worn.Add(type);
				else
					spare.Add(type);
			}

			record.Blade = Best(blades, Outfitting.Sword(gear), spare);
			record.Bow = Best(bows, Outfitting.Bow(gear), spare);
			record.Worn.Clear();
			foreach (int type in worn.OrderByDescending(t => PerksOf(t).Worth)) {
				// A second pair of boots adds nothing.
				bool adds = !record.Worn.Contains(type) && Total(record.Worn.Append(type)).Worth > Total(record.Worn).Worth;
				if (record.Worn.Count < MostWorn && adds)
					record.Worn.Add(type);
				else
					spare.Add(type);
			}
			return spare;
		}

		private static int Best(List<int> options, int made, List<int> spare)
		{
			List<int> found = options.Where(t => t != 0).OrderByDescending(t => Strength(Sample(t))).ToList();
			int best = found.Count > 0 && Improvement(found[0], made) > 1 ? found[0] : 0;
			spare.AddRange(best == 0 ? found : found.Skip(1));
			return best;
		}
	}
}
