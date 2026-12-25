using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	public enum Outfit
	{
		Pickaxe,
		Guards,
		Adventurers
	}

	/// <summary>
	/// The tools and weapons the village makes for its people, one metal at a time, from ore in the storehouse.
	/// What the quarry does not turn up, the adventurers go looking for.
	/// </summary>
	public static class Outfitting
	{
		/// <summary>A metal and its counterpart, of which a world normally has only one.</summary>
		private record Metal(int Ore, int Pick, int Sword, int Bow, int OtherOre = 0, int OtherPick = 0, int OtherSword = 0, int OtherBow = 0, Func<bool> IsOther = null)
		{
			private bool Other => IsOther?.Invoke() == true;
			public int OreHere => Other ? OtherOre : Ore;
			public int PickHere => Other ? OtherPick : Pick;
			public int SwordHere => Other ? OtherSword : Sword;
			public int BowHere => Other ? OtherBow : Bow;
			public int[] Ores => OtherOre == 0 ? new[] { Ore } : new[] { OreHere, Other ? Ore : OtherOre };
		}

		private static readonly Metal[] Metals = {
			new(ItemID.IronOre, ItemID.IronPickaxe, ItemID.IronBroadsword, ItemID.IronBow),
			new(ItemID.SilverOre, ItemID.SilverPickaxe, ItemID.SilverBroadsword, ItemID.SilverBow,
				ItemID.TungstenOre, ItemID.TungstenPickaxe, ItemID.TungstenBroadsword, ItemID.TungstenBow, () => WorldGen.SavedOreTiers.Silver == TileID.Tungsten),
			new(ItemID.GoldOre, ItemID.GoldPickaxe, ItemID.GoldBroadsword, ItemID.GoldBow,
				ItemID.PlatinumOre, ItemID.PlatinumPickaxe, ItemID.PlatinumBroadsword, ItemID.PlatinumBow, () => WorldGen.SavedOreTiers.Gold == TileID.Platinum),
			new(ItemID.DemoniteOre, ItemID.NightmarePickaxe, ItemID.LightsBane, ItemID.DemonBow,
				ItemID.CrimtaneOre, ItemID.DeathbringerPickaxe, ItemID.BloodButcherer, ItemID.TendonBow, () => WorldGen.crimson),
			new(ItemID.Hellstone, ItemID.MoltenPickaxe, ItemID.FieryGreatsword, ItemID.MoltenFury),
			// Only pickaxes from here on, and only once something calls for one.
			new(ItemID.CobaltOre, ItemID.CobaltPickaxe, 0, 0, ItemID.PalladiumOre, ItemID.PalladiumPickaxe, IsOther: () => WorldGen.SavedOreTiers.Cobalt == TileID.Palladium),
			new(ItemID.MythrilOre, ItemID.MythrilPickaxe, 0, 0, ItemID.OrichalcumOre, ItemID.OrichalcumPickaxe, IsOther: () => WorldGen.SavedOreTiers.Mythril == TileID.Orichalcum),
			new(ItemID.AdamantiteOre, ItemID.AdamantitePickaxe, 0, 0, ItemID.TitaniumOre, ItemID.TitaniumPickaxe, IsOther: () => WorldGen.SavedOreTiers.Adamantite == TileID.Titanium)
		};

		public const int BestGear = 4;

		// Ore needed for each metal in turn.
		private static readonly int[] PickCost = { 0, 20, 25, 25, 35, 35, 35, 35 };
		private static readonly int[] GuardCost = { 0, 20, 25, 25, 35 };
		private static readonly int[] AdventurerCost = { 0, 25, 30, 30, 40 };

		// How much force it takes to break what an iron pickaxe cannot. The same as for the player.
		private static readonly Dictionary<int, int> Hardness = new() {
			[TileID.Meteorite] = 50, [TileID.Demonite] = 55, [TileID.Crimtane] = 55, [TileID.Obsidian] = 55,
			[TileID.Ebonstone] = 65, [TileID.Crimstone] = 65, [TileID.Pearlstone] = 65, [TileID.Hellstone] = 65, [TileID.DesertFossil] = 65,
			[TileID.Cobalt] = 100, [TileID.Palladium] = 100, [TileID.Mythril] = 110, [TileID.Orichalcum] = 110,
			[TileID.Adamantite] = 150, [TileID.Titanium] = 150, [TileID.Chlorophyte] = 200
		};

		private static readonly HashSet<(int, int)> complained = new();

		public static void Reset() => complained.Clear();

		private static int HardnessOf(int tile) => Hardness.TryGetValue(tile, out int power) ? power : TileLoader.GetTile(tile)?.MinPick ?? 0;

		private static int PowerOf(int tier) => ContentSamples.ItemsByType[Metals[tier].PickHere].pick;

		public static int Pickaxe(VillageState village) => Metals[village?.PickTier ?? 0].PickHere;
		public static int Sword(int gear) => Metals[gear].SwordHere;
		public static int Bow(int gear) => Metals[gear].BowHere;

		public static bool CanMine(VillageState village, int tile) => HardnessOf(tile) <= PowerOf(village.PickTier);

		/// <summary>True for what not even the best pickaxe the village can make will break.</summary>
		public static bool IsHopeless(int tile) => HardnessOf(tile) > PowerOf(Metals.Length - 1);

		private static bool IsPickNeeded(VillageState village) => village.Quarries.Any(q => !q.Exhausted && q.HardRock > 0);

		/// <summary>Whether the next block of a quarry is too much for the pickaxe they have. Tells the player the first time.</summary>
		public static bool IsStopped(VillageState village, Quarry quarry, Point block)
		{
			int type = Main.tile[block.X, block.Y].TileType;
			if (CanMine(village, type)) {
				quarry.HardRock = 0;
				return false;
			}
			quarry.HardRock = type;
			if (complained.Add((type, village.PickTier))) {
				int drop = TileLoader.GetItemDropFromTypeAndStyle(type);
				string rock = drop > 0 ? Lang.GetItemNameValue(drop) : VillageSystem.Text("Village.HardRock");
				VillageSystem.Announce("Village.NeedsPickaxe", rock, Lang.GetItemNameValue(Pickaxe(village)), Need(village, Outfit.Pickaxe));
				if (TakesGifts(village, Outfit.Pickaxe))
					VillageSystem.Announce("Village.BringOre");
			}
			return true;
		}

		private static int TierOf(VillageState village, Outfit outfit) => outfit switch {
			Outfit.Pickaxe => village.PickTier,
			Outfit.Guards => village.GuardGear,
			_ => village.Gear
		};

		private static int CostOf(Outfit outfit, int tier) => (outfit switch {
			Outfit.Pickaxe => PickCost,
			Outfit.Guards => GuardCost,
			_ => AdventurerCost
		})[tier];

		/// <summary>What could be made next, most pressing first: a pickaxe if the digging has stopped, then whoever is worst equipped.</summary>
		private static List<Outfit> Next(VillageState village)
		{
			bool isStopped = IsPickNeeded(village);
			var next = new List<Outfit>();
			if (village.PickTier < (isStopped ? Metals.Length - 1 : BestGear))
				next.Add(Outfit.Pickaxe);
			if (village.GuardGear < BestGear)
				next.Add(Outfit.Guards);
			if (village.Gear < BestGear && village.Villagers.Any(v => v.Profession == Profession.Adventurer))
				next.Add(Outfit.Adventurers);
			return next.OrderBy(o => o == Outfit.Pickaxe && isStopped ? -1 : TierOf(village, o)).ToList();
		}

		/// <summary>
		/// Ore the player has stored is theirs, except hellstone that nobody here can get at: when the digging has stopped for want of it,
		/// or when there is nowhere left to dig down to it.
		/// </summary>
		private static bool TakesGifts(VillageState village, Outfit outfit)
		{
			int next = TierOf(village, outfit) + 1;
			if (next >= Metals.Length || Metals[next].Ore != ItemID.Hellstone || village.Quarries.Any(q => q.Arrived))
				return false;
			return outfit == Outfit.Pickaxe && IsPickNeeded(village) || village.Causeway == null && village.Quarries.All(q => q.Exhausted);
		}

		private static int Have(VillageState village, Outfit outfit)
		{
			bool isAny = TakesGifts(village, outfit);
			return Metals[TierOf(village, outfit) + 1].Ores.Sum(o => isAny ? Storehouse.CountAll(village, o) : Storehouse.CountOwn(village, o));
		}

		private static bool CanAfford(VillageState village, Outfit outfit)
		{
			int tier = TierOf(village, outfit) + 1;
			return Have(village, outfit) >= CostOf(outfit, tier);
		}

		/// <summary>Call about once a second. Makes one thing at a time, without using up ore that something more pressing is waiting for.</summary>
		public static void Update(VillageState village)
		{
			if (Storehouse.Find(village) == null || Storehouse.IsInUse(village))
				return;
			// Said once, by an entry that no rock can have.
			if (Next(village).Any(o => TakesGifts(village, o)) && !IsPickNeeded(village) && complained.Add((-1, 0)))
				VillageSystem.Announce("Village.BringOre");
			var reserved = new HashSet<int>();
			foreach (Outfit outfit in Next(village)) {
				int tier = TierOf(village, outfit) + 1;
				if (!reserved.Add(tier))
					continue;
				if (!CanAfford(village, outfit))
					continue;

				int left = CostOf(outfit, tier);
				bool isAny = TakesGifts(village, outfit);
				foreach (int ore in Metals[tier].Ores)
					left -= isAny ? Storehouse.SpendAny(village, ore, left) : Storehouse.Spend(village, ore, left);
				switch (outfit) {
					case Outfit.Pickaxe: village.PickTier = tier; break;
					case Outfit.Guards: village.GuardGear = tier; break;
					default: village.Gear = tier; break;
				}
				VillageSystem.Announce($"Village.Forged{outfit}", Lang.GetItemNameValue(outfit == Outfit.Pickaxe ? Metals[tier].PickHere : Metals[tier].SwordHere));
				return;
			}
		}

		/// <summary>Ores the village is short of and able to mine, most pressing first.</summary>
		public static List<int> Wanted(VillageState village) =>
			Next(village).Where(o => !CanAfford(village, o)).Select(o => Metals[TierOf(village, o) + 1]).Distinct()
				.Where(m => HardnessOf(Ores.TileFor(m.OreHere)) <= PowerOf(village.PickTier))
				.Where(m => m.Ore != ItemID.Hellstone || village.Quarries.Any(q => q.Arrived))
				.Where(m => Array.IndexOf(Metals, m) <= BestGear || Main.hardMode)
				.SelectMany(m => m.Ores.Take(m.IsOther == null ? 1 : 2)).ToList();

		/// <summary>What an outfit's next step will take, such as "Silver Pickaxe (4 of 20 Silver Ore)". Empty if there is none.</summary>
		public static string Need(VillageState village, Outfit outfit)
		{
			int tier = TierOf(village, outfit) + 1;
			if (tier >= (outfit == Outfit.Pickaxe ? Metals.Length : BestGear + 1))
				return "";
			Metal metal = Metals[tier];
			return VillageSystem.Text("Village.Need", Lang.GetItemNameValue(outfit == Outfit.Pickaxe ? metal.PickHere : metal.SwordHere),
				Math.Min(Have(village, outfit), CostOf(outfit, tier)), CostOf(outfit, tier), Lang.GetItemNameValue(metal.OreHere));
		}

		/// <summary>The most pressing need, or an empty string if everyone has the best there is.</summary>
		public static string FirstNeed(VillageState village) => Next(village) is { Count: > 0 } next ? Need(village, next[0]) : "";
	}
}
