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

		/// <summary>Call every tick. Remembers which chests the player uses.</summary>
		public static void NoteOpenChests(VillageState village)
		{
			foreach (Player player in Main.ActivePlayers) {
				if (player.chest >= 0 && Main.chest[player.chest] is Chest chest && village.BuildingAt(chest.x, chest.y) == null)
					village.PlayerPlaced.Add(VillageState.Pack(chest.x, chest.y));
			}
		}

		private static bool IsFree(VillageState village, Chest chest)
		{
			if (chest == null || chest.bankChest || !string.IsNullOrEmpty(chest.name) || !WorldGen.InWorld(chest.x, chest.y, 20))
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

			(int x, int y) = (chest.x, chest.y);
			var before = new HashSet<int>();
			foreach (Item item in Main.ActiveItems)
				before.Add(item.whoAmI);
			WorldGen.KillTile(x, y);
			if (Main.netMode == NetmodeID.Server)
				NetMessage.SendTileSquare(-1, x, y, 2, 2);
			foreach (Item item in Main.ActiveItems) {
				if (before.Contains(item.whoAmI) || Math.Abs(item.Center.X / 16 - x) > 4 || Math.Abs(item.Center.Y / 16 - y) > 4)
					continue;
				loot.Add((item.type, item.stack));
				item.TurnToAir();
			}
			// Do not keep coming back for one that will not break.
			if (Main.tile[x, y].HasTile)
				village.PlayerPlaced.Add(VillageState.Pack(x, y));
			return loot;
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
