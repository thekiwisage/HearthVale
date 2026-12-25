using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Keeps the storehouse's chests and the village's stock in agreement. The chests hold real items. The player can
	/// store things here and take the same amount back freely; taking more than they put in is theft.
	/// </summary>
	public static class Storehouse
	{
		public const string Plan = "Storehouse";

		private const int TheftPerStanding = 10;
		private const int MaxTheftPenalty = 10;
		private const long CopperPerSilver = 100;

		private static readonly int[] Coins = { ItemID.PlatinumCoin, ItemID.GoldCoin, ItemID.SilverCoin, ItemID.CopperCoin };
		private static readonly long[] CoinValues = { 1000000, 10000, 100, 1 };

		// Set once the player has been told that the storehouse is full, until something fits again.
		private static bool saidFull;

		public static void Reset() => saidFull = false;

		private static readonly int[] ItemOf = { ItemID.Wood, ItemID.StoneBlock, ItemID.Apple };

		public static Building Find(VillageState village) => village.Buildings.FirstOrDefault(b => b.Plan == Plan && b.IsUsable);

		// Tallies are kept per item type, except that every kind of wood, stone or food counts as that good, in units.
		private static int KeyOf(Item item) => Economy.GoodFor(item) is Good good ? KeyOf(good) : item.type;

		private static int KeyOf(Good good) => -1 - (int)good;

		private static Good? GoodOf(int key) => key < 0 ? (Good)(-1 - key) : null;

		private static List<Chest> ChestsIn(Building building)
		{
			var chests = new List<Chest>();
			foreach (Furnishing f in building.Blueprint.Furnishings.Where(f => f.Tile == TileID.Containers)) {
				int index = Chest.FindChest(building.Position.X + f.X, building.Position.Y + f.Y - 1);
				if (index >= 0)
					chests.Add(Main.chest[index]);
			}
			return chests;
		}

		private static IEnumerable<Item> ItemsIn(IEnumerable<Chest> chests) => chests.SelectMany(c => c.item).Where(i => i != null && !i.IsAir);

		private static bool IsOpen(Chest chest)
		{
			foreach (Player player in Main.ActivePlayers) {
				if (player.chest >= 0 && Main.chest[player.chest] == chest)
					return true;
			}
			return false;
		}

		/// <param name="leaving">True when the world is about to close, whatever is open.</param>
		public static void Update(VillageState village, bool leaving = false)
		{
			if (Find(village) is not Building building)
				return;
			List<Chest> chests = ChestsIn(building);
			if (chests.Count == 0 || !leaving && chests.Any(IsOpen))
				return;
			// The chests and the tallies are not always saved at the same moment, so anything missing now is nobody's fault.
			bool forgive = village.IsJustLoaded;
			village.IsJustLoaded = false;

			Dictionary<int, int> found = Count(chests);
			if (village.Shelved == null) {
				// This save is from before owners were tracked, so give the player the benefit of the doubt.
				village.Shelved = found;
				foreach ((int key, int count) in found.Where(p => p.Key > 0))
					village.Credit[key] = count;
			}

			int stolen = 0;
			foreach (int key in found.Keys.Union(village.Shelved.Keys).ToList()) {
				int change = found.GetValueOrDefault(key) - village.Shelved.GetValueOrDefault(key);
				if (change == 0 || Array.IndexOf(Coins, key) >= 0)
					continue;
				if (forgive && change < 0) {
					if (key > 0)
						village.Credit[key] = Math.Min(village.Credit.GetValueOrDefault(key), found.GetValueOrDefault(key));
					continue;
				}
				if (GoodOf(key) is Good good)
					village[good] += change;

				// What was stolen has to come back before anything counts as a gift.
				if (change > 0 && village.Owed.GetValueOrDefault(key) is int owed and > 0) {
					int returned = Math.Min(owed, change);
					village.Owed[key] = owed - returned;
					change -= returned;
				}
				int credit = village.Credit.GetValueOrDefault(key) + change;
				if (credit < 0) {
					stolen -= credit;
					village.Owed[key] = village.Owed.GetValueOrDefault(key) - credit;
				}
				village.Credit[key] = Math.Max(0, credit);
				if (change > 0)
					Credit(village, key);
			}
			stolen += SettleCoins(village, found, forgive);

			if (stolen > 0) {
				Reputation.Change(village, -Math.Clamp(stolen / TheftPerStanding, 1, MaxTheftPenalty));
				VillageSystem.Announce("Village.Theft");
			}

			Restock(village, chests);
			village.Shelved = Count(chests);
		}

		/// <summary>
		/// Coins are compared by what they are worth, because the game changes a hundred of one kind into one of the next.
		/// Returns how much was stolen, in silver.
		/// </summary>
		private static int SettleCoins(VillageState village, Dictionary<int, int> found, bool forgive)
		{
			long Worth(Dictionary<int, int> tally) => Coins.Select((c, i) => tally.GetValueOrDefault(c) * CoinValues[i]).Sum();
			long now = Worth(found), change = now - Worth(village.Shelved);
			if (change == 0)
				return 0;
			long credit = Worth(village.Credit) + change, stolen = forgive ? 0 : Math.Max(0, -credit);
			credit = Math.Clamp(credit, 0, now);
			for (int i = 0; i < Coins.Length; i++) {
				long count = Math.Min(found.GetValueOrDefault(Coins[i]), credit / CoinValues[i]);
				village.Credit[Coins[i]] = (int)count;
				credit -= count * CoinValues[i];
			}
			return stolen == 0 ? 0 : (int)Math.Clamp(stolen / CopperPerSilver, 1, TheftPerStanding * MaxTheftPenalty);
		}

		/// <summary>Thanks the player for goods stored, but only once: putting the same wood in and out again earns nothing more.</summary>
		private static void Credit(VillageState village, int key)
		{
			int thanked = village.Thanked.GetValueOrDefault(key), extra = village.Credit[key] - thanked;
			if (GoodOf(key) is not Good good || extra <= 0)
				return;
			village.Thanked[key] = thanked + extra;
			Economy.Thank(village, good, extra);
		}

		private static Dictionary<int, int> Count(List<Chest> chests)
		{
			var counts = new Dictionary<int, int>();
			foreach (Item item in ItemsIn(chests)) {
				int units = Economy.GoodFor(item) is Good good ? item.stack * Economy.UnitsPerItem(good) : item.stack;
				counts[KeyOf(item)] = counts.GetValueOrDefault(KeyOf(item)) + units;
			}
			return counts;
		}

		/// <summary>Makes the shelves show the stock. The player's own kinds of wood and food are used up last.</summary>
		private static void Restock(VillageState village, List<Chest> chests)
		{
			foreach (Good good in Enum.GetValues<Good>()) {
				int wanted = village[good] / Economy.UnitsPerItem(good), usual = ItemOf[(int)good];
				foreach (Item item in ItemsIn(chests).Where(i => Economy.GoodFor(i) == good).OrderBy(i => i.type == usual).ToList()) {
					item.stack = Math.Min(item.stack, wanted);
					wanted -= item.stack;
					if (item.stack <= 0)
						item.TurnToAir();
				}
				foreach (Item item in ItemsIn(chests).Where(i => i.type == usual).ToList()) {
					int added = Math.Clamp(item.maxStack - item.stack, 0, wanted);
					item.stack += added;
					wanted -= added;
				}
				foreach (Item item in chests.SelectMany(c => c.item).Where(i => i != null && i.IsAir)) {
					if (wanted <= 0)
						break;
					item.SetDefaults(usual);
					item.stack = Math.Min(wanted, item.maxStack);
					wanted -= item.stack;
				}
			}
		}

		/// <summary>Puts away something that is not one of the village's goods, such as ore. Returns how many there was no room for.</summary>
		public static int Add(VillageState village, int type, int stack)
		{
			if (Find(village) is not Building building || village.Shelved == null || stack <= 0)
				return Math.Max(0, stack);
			List<Item> slots = ChestsIn(building).SelectMany(c => c.item).Where(i => i != null).ToList();
			int left = stack;
			foreach (Item slot in slots.Where(i => !i.IsAir && i.type == type && i.prefix == 0 && i.stack < i.maxStack).Concat(slots.Where(i => i.IsAir)).ToList()) {
				if (left <= 0)
					break;
				if (slot.IsAir) {
					slot.SetDefaults(type);
					slot.stack = 0;
				}
				int added = Math.Min(left, slot.maxStack - slot.stack);
				slot.stack += added;
				left -= added;
			}
			village.Shelved[type] = village.Shelved.GetValueOrDefault(type) + stack - left;
			// Something can still fit onto what is there while there is no room for anything new.
			if (slots.Any(i => i.IsAir))
				saidFull = false;
			if (left > 0 && !saidFull) {
				saidFull = true;
				VillageSystem.Announce("Village.StorehouseFull");
			}
			return left;
		}

		/// <summary>Puts back something of which part is the player's own.</summary>
		public static int Return(VillageState village, int type, int stack, int playersShare)
		{
			int left = Add(village, type, stack);
			village.Credit[type] = village.Credit.GetValueOrDefault(type) + Math.Min(stack - left, playersShare);
			return left;
		}

		/// <summary>True while a player has one of the chests open.</summary>
		public static bool IsInUse(VillageState village) => Find(village) is Building building && ChestsIn(building).Any(IsOpen);

		/// <summary>How many of an item belong to the village, leaving out what the player has stored.</summary>
		public static int CountOwn(VillageState village, int type) => Find(village) is not Building building ? 0
			: Math.Max(0, ItemsIn(ChestsIn(building)).Where(i => i.type == type).Sum(i => i.stack) - village.Credit.GetValueOrDefault(type));

		/// <summary>Every kind of item here of which some belong to the village.</summary>
		public static List<int> OwnTypes(VillageState village) => Find(village) is not Building building ? new()
			: ItemsIn(ChestsIn(building)).Select(i => i.type).Distinct().Where(t => CountOwn(village, t) > 0).ToList();

		/// <summary>Uses up some of the village's own items. Returns how many were taken.</summary>
		public static int Spend(VillageState village, int type, int count)
		{
			int total = Math.Min(count, CountOwn(village, type)), left = total;
			if (total <= 0 || village.Shelved == null)
				return 0;
			// Anything reforged is the player's doing, so it goes last.
			foreach (Item item in ItemsIn(ChestsIn(Find(village))).Where(i => i.type == type).OrderBy(i => i.prefix != 0).ToList()) {
				int taken = Math.Min(left, item.stack);
				left -= taken;
				item.stack -= taken;
				if (item.stack <= 0)
					item.TurnToAir();
			}
			village.Shelved[type] = Math.Max(0, village.Shelved.GetValueOrDefault(type) - total);
			return total;
		}

		/// <summary>Uses up items whoever stored them: the village's own first, then what the player left for it. Returns how many were taken.</summary>
		public static int SpendAny(VillageState village, int type, int count) => SpendAny(village, type, count, out _);

		/// <param name="given">How many of them were the player's.</param>
		public static int SpendAny(VillageState village, int type, int count, out int given)
		{
			int own = Spend(village, type, count);
			given = Math.Min(count - own, village.Credit.GetValueOrDefault(type));
			if (given <= 0 || Find(village) is not Building building) {
				given = 0;
				return own;
			}
			int left = given;
			foreach (Item item in ItemsIn(ChestsIn(building)).Where(i => i.type == type).ToList()) {
				int taken = Math.Min(left, item.stack);
				left -= taken;
				item.stack -= taken;
				if (item.stack <= 0)
					item.TurnToAir();
			}
			given -= left;
			village.Credit[type] -= given;
			village.Shelved[type] = Math.Max(0, village.Shelved.GetValueOrDefault(type) - given);
			return own + given;
		}

		/// <summary>Every one of an item in the storehouse, whoever stored it.</summary>
		public static int CountAll(VillageState village, int type) => Find(village) is not Building building ? 0
			: ItemsIn(ChestsIn(building)).Where(i => i.type == type).Sum(i => i.stack);

		/// <summary>How many matching items the player has stored here.</summary>
		public static int CountStored(VillageState village, Func<Item, bool> wants) => Stored(village, wants).Sum(s => s.Count);

		/// <summary>Uses up matching items the player has stored here. Returns how many were taken.</summary>
		public static int TakeStored(VillageState village, Func<Item, bool> wants, int count)
		{
			int left = count;
			foreach ((Item item, int available) in Stored(village, wants).ToList()) {
				int type = item.type, taken = Math.Min(left, available);
				if (taken <= 0)
					break;
				left -= taken;
				item.stack -= taken;
				if (item.stack <= 0)
					item.TurnToAir();
				village.Shelved[type] = Math.Max(0, village.Shelved.GetValueOrDefault(type) - taken);
				village.Credit[type] -= taken;
			}
			return count - left;
		}

		private static IEnumerable<(Item Item, int Count)> Stored(VillageState village, Func<Item, bool> wants)
		{
			if (Find(village) is not Building building)
				yield break;
			var spent = new Dictionary<int, int>();
			foreach (Item item in ItemsIn(ChestsIn(building)).Where(i => Economy.GoodFor(i) == null && wants(i)).ToList()) {
				int type = item.type;
				int count = Math.Min(item.stack, village.Credit.GetValueOrDefault(type) - spent.GetValueOrDefault(type));
				if (count <= 0)
					continue;
				spent[type] = spent.GetValueOrDefault(type) + count;
				yield return (item, count);
			}
		}
	}
}
