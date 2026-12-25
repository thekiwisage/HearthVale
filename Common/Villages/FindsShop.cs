using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Content.Items;
using HearthVale.Content.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Sells what the adventurers have brought home and nobody is using. The goods are the real ones in the storehouse,
	/// so whatever is bought leaves its shelves.
	/// </summary>
	public static class FindsShop
	{
		public const string Name = "Finds";

		// Anything cheaper is not worth a whole denier.
		private const int LeastValue = 100;
		private const int MostOffers = 38;

		// The shop on screen, and how many of each thing it had when last looked at.
		private static Item[] shelves;
		private static Dictionary<int, int> offered = new();

		/// <summary>Kept back: building materials, ore for the smith, rope for climbing, and money.</summary>
		private static bool IsForSale(Item item) =>
			item.value >= LeastValue && Economy.GoodFor(item) == null && !Ores.IsOre(item.type) && !item.IsACoin && item.type != ItemID.Rope && item.type != ModContent.ItemType<Denier>();

		/// <summary>Price before Standing is taken into account. Rises more slowly for precious things.</summary>
		public static int PriceOf(Item item) =>
			Math.Max(1, (int)Math.Round(item.value <= 1000 ? item.value / 200.0 : 5 * Math.Pow(item.value / 1000.0, 0.6)));

		public static List<Item> Stock(VillageState village) =>
			Storehouse.OwnTypes(village).Select(t => ContentSamples.ItemsByType[t]).Where(IsForSale).OrderByDescending(i => i.value).ThenBy(i => i.type).Take(MostOffers).ToList();

		/// <summary>Fills an empty shop.</summary>
		public static void Fill(VillageState village, Item[] items)
		{
			double multiplier = Reputation.PriceMultiplier(village);
			int slot = 0;
			foreach (Item kind in Stock(village)) {
				if (slot >= items.Length)
					break;
				items[slot++] = new Item(kind.type) {
					stack = Math.Min(Storehouse.CountOwn(village, kind.type), kind.maxStack),
					buyOnce = true,
					shopCustomPrice = Math.Max(1, (int)Math.Round(PriceOf(kind) * multiplier)),
					shopSpecialCurrency = Denier.CurrencyId
				};
			}
			shelves = items;
			offered = Count();
		}

		private static Dictionary<int, int> Count() =>
			shelves.Where(i => i != null && !i.IsAir && i.shopSpecialCurrency == Denier.CurrencyId).GroupBy(i => i.type).ToDictionary(g => g.Key, g => g.Sum(i => i.stack));

		/// <summary>Takes whatever has been bought since last time out of the storehouse.</summary>
		public static void Settle(VillageState village, bool isOpen)
		{
			if (shelves == null)
				return;
			Dictionary<int, int> now = Count();
			foreach ((int type, int before) in offered) {
				int bought = before - now.GetValueOrDefault(type);
				if (bought > 0)
					Storehouse.Spend(village, type, bought);
			}
			offered = now;
			if (!isOpen)
				shelves = null;
		}

		public static void Reset() => shelves = null;
	}

	public class FindsCustomer : ModPlayer
	{
		private static bool IsAdventurer(NPC npc) => npc?.ModNPC is Adventurer;

		// They have no use for more, and it would get mixed up with what is theirs.
		public override bool CanSellItem(NPC vendor, Item[] shopInventory, Item item) => !IsAdventurer(vendor);

		public override void OnEnterWorld() => FindsShop.Reset();

		// At once, because nothing else runs while the game is paused.
		public override void PostBuyItem(NPC vendor, Item[] shopInventory, Item item)
		{
			if (IsAdventurer(vendor) && VillageSystem.Village is VillageState village)
				FindsShop.Settle(village, isOpen: true);
		}

		public override void PostUpdate()
		{
			if (Player.whoAmI == Main.myPlayer && VillageSystem.Village is VillageState village)
				FindsShop.Settle(village, Main.npcShop > 0 && Player.talkNPC >= 0 && IsAdventurer(Main.npc[Player.talkNPC]));
		}
	}
}
