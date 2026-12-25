using System;
using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using HearthVale.Content.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace HearthVale.Content.NPCs
{
	/// <summary>Leads the village: gives quests, buys materials and reports on progress.</summary>
	public class Reeve : Villager
	{
		// The quest currently on screen awaiting an answer. Only the local player's chat window uses it.
		private static Quest offered;

		protected override Weapon Melee => new(ItemID.GoldBroadsword, 14, 45);

		public override string GetChat()
		{
			offered = null;
			VillageState village = VillageSystem.Village;
			if (village == null)
				return base.GetChat();

			string work = village.Site is Building site ? VillageSystem.Text("Village.Building", VillageSystem.BuildingName(site.Plan))
				: village.NextPlan is not Blueprint next ? VillageSystem.Text("Village.AllBuilt")
				: village.NoRoom ? VillageSystem.Text("Village.NoRoom", VillageSystem.BuildingName(next.Key))
				: VillageSystem.Text("Village.Saving", VillageSystem.BuildingName(next.Key), Math.Min(village[Good.Wood], next.Wood), next.Wood, Math.Min(village[Good.Stone], next.Stone), next.Stone);
			string rank = Reputation.RankName(Reputation.RankOf(village));
			return $"{base.GetChat()}\n\n{work}\n{VillageSystem.Text("Village.Standing", rank, village.Standing)}";
		}

		public override void SetChatButtons(ref string button, ref string button2)
		{
			if (VillageSystem.Village is not VillageState village)
				return;
			button = village.Quests.ButtonText(village, Main.LocalPlayer, offered);
			button2 = VillageSystem.Text("Buttons.Sell");
		}

		public override void OnChatButtonClicked(bool firstButton, ref string shopName)
		{
			if (VillageSystem.Village is not VillageState village)
				return;
			if (firstButton) {
				Main.npcChatText = village.Quests.Talk(village, Main.LocalPlayer, ref offered);
			}
			else {
				offered = null;
				Main.npcChatText = Economy.BuyFrom(Main.LocalPlayer, village);
			}
		}
	}

	public class Mason : Villager
	{
		protected override Weapon Melee => new(ItemID.IronHammer, 14, 50);

		protected override Rectangle? Workplace(VillageState village)
		{
			if (village.Site is not Building site)
				return null;
			Rectangle area = site.Area;
			area.Inflate(3, 20);
			return area;
		}

		protected override void DoJob(VillageState village)
		{
			if (Main.dayTime && village.Site != null && Workplace(village) is Rectangle place && place.Contains(NPC.Center.ToTileCoordinates()) && NPC.velocity.Y == 0)
				StandStill();
		}
	}

	public class Farmer : Villager
	{
		protected override Weapon Melee => new(ItemID.Sickle, 12, 40);
	}

	public class Woodcutter : Villager
	{
		protected override Weapon Melee => new(ItemID.IronAxe, 16, 50);
	}

	public class Quarrier : Villager
	{
		protected override Weapon Melee => new(ItemID.IronPickaxe, 14, 40);
	}

	public class Priest : Villager
	{
		private const int BlessingRange = 60;

		protected override Weapon Melee => new(ItemID.SilverHammer, 12, 50);

		// Tends the wounded: nearby players and villagers recover faster.
		protected override void DoJob(VillageState village)
		{
			if (Main.GameUpdateCount % 60 != 0)
				return;
			foreach (Player player in Main.ActivePlayers) {
				if (Reputation.RankOf(village) >= Rank.Friend && player.Distance(NPC.Center) < BlessingRange * 16)
					player.AddBuff(BuffID.Regeneration, 300);
			}
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.ModNPC is Villager)
					npc.life = Math.Min(npc.life + 2, npc.lifeMax);
			}
		}
	}

	/// <summary>Watches over the village with a bow for distant monsters and a sword for near ones, and stands guard outside at night.</summary>
	public class Guard : Villager
	{
		protected override Weapon Melee => new(ModContent.ItemType<ArmingSword>(), 26, 35);
		protected override Weapon? Bow => new(ItemID.IronBow, 16, 50);
		protected override int Sight => 35;

		public override void SetDefaults()
		{
			base.SetDefaults();
			NPC.lifeMax = 500;
			NPC.defense = 25;
			NPC.knockBackResist = 0.2f;
		}

		// Just outside the door. Guards take opposite sides when there is more than one.
		protected override Rectangle NightPost(VillagerRecord record)
		{
			Rectangle home = VillageSystem.HomeOf(record).Area;
			return new Rectangle(record.Home == 0 ? home.Right : home.Left - 3, home.Y, 3, home.Height);
		}
	}

	/// <summary>Sells goods for deniers. Prices follow the player's Standing, and outlaws are turned away.</summary>
	public abstract class Trader : Villager
	{
		protected static readonly Condition Friend = StandingCondition(Rank.Friend, Reputation.FriendAt);
		protected static readonly Condition Trusted = StandingCondition(Rank.Trusted, Reputation.TrustedAt);
		protected static readonly Condition Kin = StandingCondition(Rank.Kin, Reputation.KinAt);

		private static Condition StandingCondition(Rank rank, int standing) =>
			new($"Mods.HearthVale.Conditions.{rank}", () => VillageSystem.Village?.Standing >= standing);

		protected static Item Priced(int type, int deniers) =>
			new(type) { shopCustomPrice = deniers, shopSpecialCurrency = Denier.CurrencyId };

		public override void SetChatButtons(ref string button, ref string button2) =>
			button = Language.GetTextValue("LegacyInterface.28");

		public override void OnChatButtonClicked(bool firstButton, ref string shopName)
		{
			if (!firstButton)
				return;
			if (VillageSystem.Village is VillageState village && Reputation.RankOf(village) == Rank.Outlaw)
				Main.npcChatText = VillageSystem.Text("Village.OutlawTrade");
			else
				shopName = "Shop";
		}

		public override void ModifyActiveShop(string shopName, Item[] items)
		{
			if (VillageSystem.Village is not VillageState village)
				return;
			double multiplier = Reputation.PriceMultiplier(village);
			foreach (Item item in items) {
				if (item?.shopCustomPrice is int price && item.shopSpecialCurrency == Denier.CurrencyId)
					item.shopCustomPrice = Math.Max(1, (int)Math.Round(price * multiplier));
			}
		}
	}

	public class Merchant : Trader
	{
		protected override Weapon Melee => new(ItemID.SilverBroadsword, 12, 40);

		public override void AddShops() => new NPCShop(Type, "Shop")
			.Add(Priced(ItemID.LesserHealingPotion, 2))
			.Add(Priced(ItemID.RecallPotion, 3))
			.Add(Priced(ItemID.RopeCoil, 1))
			.Add(Priced(ItemID.CookedFish, 3))
			.Add(Priced(ItemID.IronskinPotion, 5), Friend)
			.Add(Priced(ItemID.SwiftnessPotion, 5), Friend)
			.Add(Priced(ItemID.HealingPotion, 6), Trusted)
			.Add(Priced(ItemID.LifeCrystal, 60), Kin)
			.Register();
	}

	public class Blacksmith : Trader
	{
		protected override Weapon Melee => new(ItemID.LeadHammer, 20, 50);

		public override void AddShops() => new NPCShop(Type, "Shop")
			.Add(Priced(ItemID.IronBar, 3))
			.Add(Priced(ItemID.WoodenArrow, 1))
			.Add(Priced(ItemID.IronHammer, 10))
			.Add(Priced(ModContent.ItemType<ArmingSword>(), 30), Friend)
			.Add(Priced(ModContent.ItemType<KiteShield>(), 50), Trusted)
			.Register();
	}
}
