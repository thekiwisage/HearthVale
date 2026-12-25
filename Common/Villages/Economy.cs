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
		private static int soldTowardsStanding;

		public static void Reset()
		{
			Array.Clear(Partial);
			soldTowardsStanding = 0;
		}

		/// <summary>Units the village gathers in a full working day.</summary>
		public static double DailyYield(VillageState village, Good good)
		{
			int Workers(Profession p) => village.Villagers.Count(v => v.Alive && v.Profession == p);

			// Everyone pitches in a little; specialists do most of the work.
			double yield = good switch {
				Good.Wood => 20 + 60 * Workers(Profession.Woodcutter),
				Good.Stone => 15 + 55 * Workers(Profession.Quarrier),
				_ => 24 * Workers(Profession.Farmer)
			};
			return village[Good.Food] == 0 && good != Good.Food ? yield / 2 : yield;
		}

		public static void Work(VillageState village, double ticks)
		{
			foreach (Good good in Enum.GetValues<Good>()) {
				ref double partial = ref Partial[(int)good];
				partial += DailyYield(village, good) * ticks / WorkdayTicks;
				int whole = (int)partial;
				partial -= whole;
				village[good] += whole;
			}
		}

		public static void Eat(VillageState village) => village[Good.Food] -= village.Population * MealsPerDay;

		/// <summary>Most of a good the village will buy: enough for its next building, or a modest reserve.</summary>
		public static int Wanted(VillageState village, Good good)
		{
			Blueprint next = village.NextPlan;
			int target = good switch {
				Good.Wood => Math.Max(100, next?.Wood ?? 0),
				Good.Stone => Math.Max(100, next?.Stone ?? 0),
				_ => 60
			};
			return Math.Max(0, target - village[good]);
		}

		private static Good? GoodFor(Item item)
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

				// A meal feeds the village as well as five units of raw crop.
				int unit = good == Good.Food ? 5 : 1;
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

			int pay = Math.Max(1, total / GoodsPerDenier);
			player.QuickSpawnItem(player.GetSource_GiftOrReward(), ModContent.ItemType<Denier>(), pay);

			soldTowardsStanding += total;
			Reputation.Change(village, soldTowardsStanding / GoodsPerStanding);
			soldTowardsStanding %= GoodsPerStanding;

			return VillageSystem.Text("Village.Sold", bought[0], bought[1], bought[2], pay);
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
