using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using Terraria;
using Terraria.GameContent.UI;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Content.Items
{
	/// <summary>The village's silver penny, and the only money its traders take.</summary>
	public class Denier : ModItem
	{
		private class DenierCurrency : CustomCurrencySingleCoin
		{
			public DenierCurrency(int item) : base(item, 9999L)
			{
				CurrencyTextKey = "Mods.HearthVale.Items.Denier.Currency";
				CurrencyTextColor = new Microsoft.Xna.Framework.Color(201, 204, 210);
			}
		}

		public static int CurrencyId { get; private set; }

		public override void SetStaticDefaults()
		{
			Item.ResearchUnlockCount = 100;
			CurrencyId = CustomCurrencyManager.RegisterCurrency(new DenierCurrency(Type));
		}

		public override void SetDefaults()
		{
			Item.width = Item.height = 16;
			Item.maxStack = Item.CommonMaxStack;
			Item.rare = ItemRarityID.White;
		}
	}

	public class ArmingSword : ModItem
	{
		public override void SetDefaults()
		{
			Item.width = Item.height = 40;
			Item.damage = 21;
			Item.DamageType = DamageClass.Melee;
			Item.knockBack = 5.5f;
			Item.useStyle = ItemUseStyleID.Swing;
			Item.useTime = Item.useAnimation = 21;
			Item.autoReuse = true;
			Item.UseSound = SoundID.Item1;
			Item.rare = ItemRarityID.Blue;
			Item.value = Item.sellPrice(silver: 40);
		}
	}

	public class KiteShield : ModItem
	{
		public override void SetDefaults()
		{
			Item.width = 28;
			Item.height = 32;
			Item.accessory = true;
			Item.defense = 3;
			Item.rare = ItemRarityID.Green;
			Item.value = Item.sellPrice(gold: 1);
		}

		public override void UpdateAccessory(Player player, bool hideVisual) => player.noKnockback = true;
	}

	/// <summary>Calls the village to fight the boss it has prepared for, wherever the player is.</summary>
	public class WarHorn : ModItem
	{
		public override void SetDefaults()
		{
			Item.width = 32;
			Item.height = 24;
			Item.useStyle = ItemUseStyleID.HoldUp;
			Item.useTime = Item.useAnimation = 45;
			Item.UseSound = SoundID.Roar with { Volume = 0.5f, Pitch = 0.6f };
			Item.rare = ItemRarityID.Orange;
		}

		public override bool? UseItem(Player player)
		{
			if (player.whoAmI == Main.myPlayer && player.ItemAnimationJustStarted)
				Main.NewText(VillageSystem.Village is VillageState village ? BossHunt.Challenge(village, player) : VillageSystem.Text("Village.HornUnheard"));
			return true;
		}
	}

	/// <summary>Story relics. They only drop while the reeve is looking for them.</summary>
	public abstract class Relic : ModItem
	{
		public override void SetDefaults()
		{
			Item.width = Item.height = 24;
			Item.questItem = true;
			Item.rare = ItemRarityID.Quest;
		}
	}

	public class BuildersSeal : Relic { }

	public class FoundersKeystone : Relic { }
}
