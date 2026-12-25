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

		public static void Update(VillageState village)
		{
			if (Find(village) is not Building building)
				return;
			List<Chest> chests = ChestsIn(building);
			if (chests.Count == 0 || chests.Any(IsOpen))
				return;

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
				if (change == 0)
					continue;
				if (GoodOf(key) is Good good)
					village[good] += change;

				int credit = village.Credit.GetValueOrDefault(key) + change;
				stolen += Math.Max(0, -credit);
				village.Credit[key] = Math.Max(0, credit);
				if (change > 0)
					Credit(village, key);
			}

			if (stolen > 0) {
				Reputation.Change(village, -Math.Clamp(stolen / TheftPerStanding, 1, MaxTheftPenalty));
				VillageSystem.Announce("Village.Theft");
			}

			Restock(village, chests);
			village.Shelved = Count(chests);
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
				int wanted = village[good] / Economy.UnitsPerItem(good);
				Item shelf = null;
				foreach (Item item in ItemsIn(chests).Where(i => Economy.GoodFor(i) == good).ToList()) {
					if (shelf == null && item.type == ItemOf[(int)good]) {
						shelf = item;
						continue;
					}
					if (item.type != ItemOf[(int)good] && wanted > 0) {
						item.stack = Math.Min(item.stack, wanted);
						wanted -= item.stack;
						continue;
					}
					item.TurnToAir();
				}
				if (wanted == 0) {
					shelf?.TurnToAir();
					continue;
				}
				if (shelf == null) {
					shelf = chests.SelectMany(c => c.item).FirstOrDefault(i => i != null && i.IsAir);
					if (shelf == null)
						continue;
					shelf.SetDefaults(ItemOf[(int)good]);
				}
				shelf.stack = Math.Min(wanted, shelf.maxStack);
			}
		}

		/// <summary>Puts away something that is not one of the village's goods, such as ore. It is lost if there is no room.</summary>
		public static void Add(VillageState village, int type, int stack)
		{
			if (Find(village) is not Building building || village.Shelved == null || stack <= 0)
				return;
			int most = ContentSamples.ItemsByType[type].maxStack;
			if (stack > most) {
				Add(village, type, stack - most);
				stack = most;
			}
			List<Item> slots = ChestsIn(building).SelectMany(c => c.item).Where(i => i != null).ToList();
			Item slot = slots.FirstOrDefault(i => i.type == type && i.stack + stack <= i.maxStack && !i.IsAir) ?? slots.FirstOrDefault(i => i.IsAir);
			if (slot == null)
				return;
			if (slot.IsAir) {
				slot.SetDefaults(type);
				slot.stack = 0;
			}
			slot.stack += stack;
			village.Shelved[type] = village.Shelved.GetValueOrDefault(type) + stack;
		}

		/// <summary>True while a player has one of the chests open.</summary>
		public static bool IsInUse(VillageState village) => Find(village) is Building building && ChestsIn(building).Any(IsOpen);

		/// <summary>How many of an item belong to the village, leaving out what the player has stored.</summary>
		public static int CountOwn(VillageState village, int type) => Find(village) is not Building building ? 0
			: Math.Max(0, ItemsIn(ChestsIn(building)).Where(i => i.type == type).Sum(i => i.stack) - village.Credit.GetValueOrDefault(type));

		/// <summary>Uses up some of the village's own items. Returns how many were taken.</summary>
		public static int Spend(VillageState village, int type, int count)
		{
			int total = Math.Min(count, CountOwn(village, type)), left = total;
			if (total <= 0 || village.Shelved == null)
				return 0;
			foreach (Item item in ItemsIn(ChestsIn(Find(village))).Where(i => i.type == type).ToList()) {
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
		public static int SpendAny(VillageState village, int type, int count)
		{
			int own = Spend(village, type, count), given = Math.Min(count - own, village.Credit.GetValueOrDefault(type));
			if (given <= 0 || Find(village) is not Building building)
				return own;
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
		public static int CountAll(VillageState village, int type) => CountOwn(village, type) + village.Credit.GetValueOrDefault(type);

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
