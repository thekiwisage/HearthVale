using System;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Content.Items;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>What villagers gather, eat and buy from the player.</summary>
	public static class Economy
	{
		private const double WorkdayTicks = Main.dayLength;
		private const int MealsPerDay = 4;
		private const int GoodsPerDenier = 10;
		private const int GoodsPerStanding = 40;

		// Part-units carried between ticks. Losing them on exit costs the village less than one item.
		private static readonly double[] Partial = new double[3];

		public static void Reset() => Array.Clear(Partial);

		/// <summary>Units the village gathers in a full working day.</summary>
		public static double DailyYield(VillageState village, Good good)
		{
			double yield = SharedYield(good) + SpecialistYield(village, good);
			return village[Good.Food] == 0 && good != Good.Food ? yield / 2 : yield;
		}

		/// <summary>What everyone brings in between them on top of their own work.</summary>
		private static double SharedYield(Good good) => good switch {
			Good.Wood => 20,
			Good.Stone => 15,
			_ => 0
		};

		/// <summary>Roughly what the woodcutter, quarrier and farmers manage in a day.</summary>
		private static double SpecialistYield(VillageState village, Good good)
		{
			int Workers(Profession p) => village.Villagers.Count(v => v.Alive && v.Profession == p);

			return good switch {
				Good.Wood => 80 * Workers(Profession.Woodcutter),
				Good.Stone => 60 * Workers(Profession.Quarrier),
				_ => (village.Knows("CropRotation") ? 45 : 30) * Workers(Profession.Farmer)
			};
		}

		/// <summary>
		/// Specialists carry in what they gather themselves (see Villager.Work.cs). They cannot walk any faster while
		/// the player sleeps, so their share of any skipped time is added here.
		/// </summary>
		public static void Work(VillageState village, double ticks)
		{
			double hunger = village[Good.Food] == 0 ? 0.5 : 1;
			foreach (Good good in Enum.GetValues<Good>()) {
				ref double partial = ref Partial[(int)good];
				double yield = SharedYield(good) * ticks + SpecialistYield(village, good) * (ticks - 1);
				partial += yield * (good == Good.Food ? 1 : hunger) / WorkdayTicks;
				int whole = (int)partial;
				partial -= whole;
				village.Gather(good, whole);
			}
		}

		public static void Eat(VillageState village) => village[Good.Food] -= village.Population * MealsPerDay;

		/// <summary>Most of a good the village will buy: enough for its next building, or a modest reserve.</summary>
		public static int Wanted(VillageState village, Good good)
		{
			Blueprint next = village.SavingFor;
			int target = good switch {
				Good.Wood => Math.Max(100, next?.Wood ?? 0),
				Good.Stone => Math.Max(100, next?.Stone ?? 0),
				_ => 60
			};
			return Math.Max(0, target - village[good]);
		}

		/// <summary>A meal feeds the village as well as five units of raw crop.</summary>
		public static int UnitsPerItem(Good good) => good == Good.Food ? 5 : 1;

		public static Good? GoodFor(Item item)
		{
			if (RecipeGroup.recipeGroups[RecipeGroupID.Wood].ContainsItem(item.type))
				return Good.Wood;
			if (item.type == ItemID.StoneBlock)
				return Good.Stone;
			if (item.buffType is BuffID.WellFed or BuffID.WellFed2 or BuffID.WellFed3)
				return Good.Food;
			return null;
		}

		/// <summary>Buys what the village needs from the player's pack. Favourited items are left alone.</summary>
		public static string BuyFrom(Player player, VillageState village)
		{
			int[] bought = new int[3];
			for (int i = 0; i < Main.InventoryItemSlotsCount; i++) {
				Item item = player.inventory[i];
				if (item.IsAir || item.favorited || GoodFor(item) is not Good good)
					continue;

				int unit = UnitsPerItem(good);
				int count = Math.Min(item.stack, (Wanted(village, good) + unit - 1) / unit);
				if (count <= 0)
					continue;

				item.stack -= count;
				if (item.stack <= 0)
					item.TurnToAir();
				village[good] += count * unit;
				bought[(int)good] += count * unit;
			}

			int total = bought.Sum();
			if (total == 0)
				return VillageSystem.Text("Village.NothingToSell", Needs(village));

			village.Unpaid += total;
			int rate = village.Knows("Ledger") ? GoodsPerDenier - 2 : GoodsPerDenier;
			int pay = village.Unpaid / rate;
			village.Unpaid %= rate;
			if (pay > 0)
				player.QuickSpawnItem(player.GetSource_GiftOrReward(), ModContent.ItemType<Denier>(), pay);

			foreach (Good good in Enum.GetValues<Good>())
				Thank(village, good, bought[(int)good]);
			return VillageSystem.Text(pay > 0 ? "Village.Sold" : "Village.SoldLittle", bought[0], bought[1], bought[2], pay);
		}

		/// <summary>Credits the player with goods they have provided.</summary>
		public static void Thank(VillageState village, Good good, int goods)
		{
			if (good != Good.Food)
				village.Contributed += goods;
			village.TowardsStanding += goods;
			Reputation.Change(village, village.TowardsStanding / GoodsPerStanding);
			village.TowardsStanding %= GoodsPerStanding;
		}

		public static string Needs(VillageState village)
		{
			int wood = Wanted(village, Good.Wood), stone = Wanted(village, Good.Stone), food = Wanted(village, Good.Food);
			return wood + stone + food == 0
				? VillageSystem.Text("Village.WellStocked")
				: VillageSystem.Text("Village.Needs", wood, stone, food);
		}
	}
}
