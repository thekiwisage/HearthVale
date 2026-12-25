using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using HearthVale.Content.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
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

		protected override bool Collects(Item item) => item.type == ItemID.Cobweb;

		// Looks in on each building in turn.
		protected override Job FindJob(VillageState village, VillagerRecord record) =>
			new() { Place = Middle(Main.rand.Next(village.Buildings.Where(b => b.Complete).ToList()).Area), Ticks = 900 };

		public override string GetChat()
		{
			offered = null;
			VillageState village = VillageSystem.Village;
			if (village == null)
				return base.GetChat();

			string work = village.Site is Building site ? VillageSystem.Text("Village.Building", VillageSystem.BuildingName(site.Blueprint.Key))
				: village.NextPlan is not Blueprint next ? VillageSystem.Text("Village.AllBuilt")
				: village.IsShortOfRoom ? VillageSystem.Text("Village.NoRoom", VillageSystem.BuildingName(next.Key))
				: VillageSystem.Text("Village.Saving", VillageSystem.BuildingName(next.Key), Math.Min(village[Good.Wood], next.Wood), next.Wood, Math.Min(village[Good.Stone], next.Stone), next.Stone);
			string rank = Reputation.RankName(Reputation.RankOf(village));
			return $"{base.GetChat()}\n\n{work}\n{Ages.Describe(village)}\n{VillageSystem.Text("Village.Standing", rank, village.Standing)}";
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

		// No breaks while there is something to build.
		protected override int RestTime => VillageSystem.Village?.Site != null || Construction.WorkSpot != null ? 0 : 600;

		protected override bool Collects(Item item) => VillageSystem.Village?.Site == null && item.type is ItemID.StoneBlock or ItemID.ClayBlock;

		protected override Job FindJob(VillageState village, VillagerRecord record)
		{
			// Roads come first, since the way to a new site may not be safe without one.
			if (Construction.WorkSpot is Point spot)
				return new Job { Place = new Rectangle(spot.X - 3, spot.Y - 25, 7, 50), Ticks = 60 };
			// Construction swings the hammer as each piece goes up.
			if (village.Site is Building site) {
				Rectangle area = site.Area;
				area.Inflate(3, 20);
				return new Job { Place = area, Ticks = 60, IsMoot = () => Construction.WorkSpot != null };
			}
			// Otherwise, check the older buildings over.
			Building building = Main.rand.Next(village.Buildings);
			return new Job { Place = Middle(building.Area), Ticks = 1200, Strike = () => { }, IsMoot = () => Construction.WorkSpot != null || VillageSystem.Village?.Site != null };
		}
	}

	public class Farmer : Villager
	{
		private const int Tries = 30;

		protected override Weapon Melee => new(ItemID.Sickle, 12, 40);

		protected override bool IsGatherer => true;
		protected override int ReturnsWith => 2;

		protected override bool Collects(Item item) => Economy.GoodFor(item) == Good.Food || item.type is ItemID.Mushroom or ItemID.GrassSeeds or ItemID.Hay;

		/// <summary>Cuts wild plants on village land, or works the soil if none are found. They grow back by themselves.</summary>
		protected override Job FindJob(VillageState village, VillagerRecord record)
		{
			Point? fallback = null;
			var walk = new Roads.Walk(village);
			(int left, int right) = (walk.Left, walk.Right);
			for (int i = 0; i < Tries; i++) {
				int x = Math.Clamp((int)(NPC.Center.X / 16) + Main.rand.Next(-50, 51), left, right);
				int y = Terrain.FindSurface(x, village.Hall.GroundY - 60);
				if (!walk.IsBeside(x, y) || village.IsPlayerPlaced(x, y - 1))
					continue;
				Tile plant = Main.tile[x, y - 1];
				if (plant.HasTile && Main.tileCut[plant.TileType])
					return Harvest(village, x, y - 1);
				if (!plant.HasTile)
					fallback ??= new Point(x, y - 1);
			}
			return fallback is Point spot ? Harvest(village, spot.X, spot.Y) : null;
		}

		private Job Harvest(VillageState village, int x, int y) => new() {
			Place = Around(x, y),
			Target = new Point(x, y),
			Ticks = 500,
			Strike = () => { },
			Finish = () => {
				if (Main.tile[x, y].HasTile && Main.tileCut[Main.tile[x, y].TileType] && !village.IsPlayerPlaced(x, y))
					Construction.Dig(village, x, y);
				Carry(Good.Food, village.Knows("CropRotation") && Main.rand.NextBool() ? 2 : 1);
			}
		};
	}

	public class Woodcutter : Villager
	{
		private const int MinHeight = 5;

		protected override Weapon Melee => new(ItemID.IronAxe, 16, 50);

		protected override bool IsGatherer => true;

		protected override bool Collects(Item item) => Economy.GoodFor(item) == Good.Wood || item.type == ItemID.Acorn;

		/// <summary>Fells the nearest tree the player did not plant. The timber falls to the ground, to be carried in afterwards.</summary>
		protected override Job FindJob(VillageState village, VillagerRecord record)
		{
			var walk = new Roads.Walk(village);
			Point? nearest = null;
			int here = (int)(NPC.Center.X / 16);
			for (int x = walk.Left; x <= walk.Right; x++) {
				if (nearest is Point best && Math.Abs(x - here) >= Math.Abs(best.X - here))
					continue;
				int y = Terrain.FindSurface(x, village.Hall.GroundY - 60) - 1;
				if (walk.IsBeside(x, y + 1) && IsTree(village, x, y))
					nearest = new Point(x, y);
			}
			if (nearest is not Point tree)
				return Plant(village, walk);

			return new Job {
				Place = Around(tree.X, tree.Y),
				Target = tree,
				Ticks = 1800,
				Strike = () => WorldGen.KillTile(tree.X, tree.Y, fail: true),
				Finish = () => {
					if (IsTree(village, tree.X, tree.Y))
						ClaimDrops(() => Fell(village, tree));
				}
			};
		}

		/// <summary>With no trees standing, gathers sticks and plants a new one.</summary>
		private Job Plant(VillageState village, Roads.Walk walk)
		{
			int x = Main.rand.Next(walk.Left, walk.Right + 1), y = Terrain.FindSurface(x, village.Hall.GroundY - 60) - 1;
			if (!walk.IsBeside(x, y + 1) || village.BuildingAt(x, y) != null || village.IsPlayerPlaced(x, y) || Roads.IsUnderBridge(x, y))
				return null;
			return new Job {
				Place = Around(x, y),
				Target = new Point(x, y),
				Ticks = 500,
				Says = "Planting",
				Strike = () => { },
				Finish = () => {
					if (!Main.tile[x, y].HasTile)
						WorldGen.PlaceObject(x, y, TileID.Saplings, mute: true);
					Carry(Good.Wood, 4);
				}
			};
		}

		private static bool IsTree(VillageState village, int x, int y)
		{
			// Roots spread to the sides, but only the trunk goes up.
			for (int i = 0; i < MinHeight; i++) {
				if (!Main.tile[x, y - i].HasTile || !TileID.Sets.IsATreeTrunk[Main.tile[x, y - i].TileType])
					return false;
			}
			return !village.IsPlayerPlaced(x, y);
		}

		private static void Fell(VillageState village, Point tree)
		{
			WorldGen.KillTile(tree.X, tree.Y);
			// Replant, so the village never runs out.
			for (int x = tree.X - 1; x <= tree.X + 1; x++) {
				if (Main.tile[x, tree.Y].HasTile && TileID.Sets.IsATreeTrunk[Main.tile[x, tree.Y].TileType])
					WorldGen.KillTile(x, tree.Y);
			}
			if (!Roads.IsUnderBridge(tree.X, tree.Y))
				WorldGen.PlaceObject(tree.X, tree.Y, TileID.Saplings, mute: true);
		}
	}

	public class Quarrier : Villager
	{
		private const int StoneTicks = 360;
		private const int SoilTicks = 90;
		private const int DeepTicks = 80;
		private const int FloorTicks = 50;
		private const int SoilPerStone = 8;

		private int soil;

		protected override Weapon Melee => new(Outfitting.Pickaxe(VillageSystem.Village), 22, 35);

		private Quarry OwnQuarry => VillageSystem.Village is VillageState village && village.Find(VillagerId) is VillagerRecord record ? village.QuarriesOf(record).FirstOrDefault() : null;

		/// <summary>Their place among the quarriers of the same lodge, counting from 0.</summary>
		private int Place => VillageSystem.Village is VillageState village && village.Find(VillagerId) is VillagerRecord record
			? village.Villagers.Count(v => v.Profession == Profession.Quarrier && v.Alive && v.Home == record.Home && v.Id < record.Id) : 0;

		protected override int StepsAbove => Place;

		public override string DescribeActivity() => Activity == Activity.Working && !IsDigging && OwnQuarry is { HardRock: > 0 }
			? VillageSystem.Text("Activities.NeedsPickaxe", Outfitting.Need(VillageSystem.Village, Outfit.Pickaxe)) : base.DescribeActivity();

		protected override bool IsGatherer => true;

		// It is a long way down a deep shaft, so they do not dawdle.
		protected override float CourseSpeed => OwnQuarry is { Depth: > Quarry.DeepFrom } ? 4.5f : base.CourseSpeed;

		// Dressed for lava, and for what lives in it.
		public override void SetDefaults()
		{
			base.SetDefaults();
			NPC.lifeMax = 400;
			NPC.defense = 25;
			NPC.lavaImmune = true;
			NPC.buffImmune[BuffID.OnFire] = true;
			NPC.buffImmune[BuffID.Burning] = true;
		}

		protected override bool Collects(Item item) => item.type == ItemID.StoneBlock || Ores.IsOre(item.type);

		protected override Job FindJob(VillageState village, VillagerRecord record)
		{
			// Everyone from the lodge works on the same one. Any others wait until that is finished.
			foreach (Quarry open in village.QuarriesOf(record)) {
				if (FindJobIn(village, open) is Job job)
					return job;
			}
			if (village.QuarriesOf(record).Count == 0 && Quarry.TryFind(village, VillageSystem.HomeOf(record).Area.Center.X, record.Id) is Quarry quarry) {
				village.Quarries.Add(quarry);
				if (FindJobIn(village, quarry) is Job job)
					return job;
			}

			// Nowhere to dig, or nothing to dig it with: dress loose stone at the lodge instead.
			return new Job { Place = Middle(VillageSystem.HomeOf(record).Area), Ticks = StoneTicks * 2, Says = "Dressing", Strike = () => { }, Finish = () => Carry(Good.Stone, 1) };
		}

		private Job FindJobIn(VillageState village, Quarry quarry)
		{
			quarry.Claims.Remove(VillagerId);
			Point? next = quarry.NextBlock(village, VillagerId);
			if (next is Point block && !Outfitting.IsStopped(village, quarry, block)) {
				quarry.Claims[VillagerId] = block;
				return Dig(village, quarry, block);
			}
			if (next == null && quarry.Arrived && village.Causeway is Causeway causeway && causeway.Covers(quarry.FootColumn)) {
				if (!village.CausewayOpened && causeway.IsWalkable(village)) {
					village.CausewayOpened = true;
					VillageSystem.Announce("Village.CausewayDone");
				}
				if (causeway.NextColumn(village, leftFirst: Place % 2 == 1) is int column)
					return LayFloor(village, quarry, causeway, column);
			}
			return null;
		}

		/// <summary>Carries the causeway one column further, standing on the part already laid.</summary>
		private Job LayFloor(VillageState village, Quarry quarry, Causeway causeway, int column) => new() {
			Quarry = quarry,
			Column = column == causeway.Start ? column : column - Math.Sign(column - causeway.Start),
			Target = new Point(column, causeway.RowAt(column)),
			Ticks = FloorTicks,
			IsMoot = () => !causeway.Work(village, column, apply: false),
			Strike = () => { },
			Finish = () => {
				causeway.Work(village, column, apply: true);
				Obstructions.Report(village, "Causeway", VillageSystem.Text("Village.TheCauseway"), new Rectangle(column, causeway.RowAt(column) - 3, 1, 3), solidOnly: true);
			}
		};

		private Job Dig(VillageState village, Quarry quarry, Point block)
		{
			int type = Main.tile[block.X, block.Y].TileType;
			bool isSoft = Ores.ItemFor(type) == 0 && !IsStone(type);
			return new Job {
				Quarry = quarry,
				Target = block,
				IsMoot = () => !Main.tile[block.X, block.Y].HasTile,
				Ticks = quarry.Depth > Quarry.DeepFrom ? DeepTicks : isSoft ? SoilTicks : StoneTicks,
				Strike = () => WorldGen.KillTile(block.X, block.Y, fail: true),
				Finish = () => {
					Tile tile = Main.tile[block.X, block.Y];
					// Working at it may have knocked off the grass, or something may have fallen into its place.
					if (!tile.HasTile || village.IsPlayerPlaced(block.X, block.Y) || village.IsSupport(block.X, block.Y) || Terrain.HoldsFitting(village, block.X, block.Y) || !Outfitting.CanMine(village, tile.TileType))
						return;
					int ore = Ores.ItemFor(tile.TileType);
					bool isSoil = ore == 0 && !IsStone(tile.TileType);
					Construction.Dig(village, block.X, block.Y, salvage: false);
					quarry.Cover(block);
					if (ore != 0 && Storehouse.Find(village) != null) {
						Carry(ore, 1);
						village.Ore++;
					}
					// There is always some stone among the soil.
					else if (!isSoil || ++soil % SoilPerStone == 0)
						Carry(Good.Stone, 1);
				}
			};
		}

		private static bool IsStone(int type) =>
			TileID.Sets.Stone[type] || TileID.Sets.Conversion.Stone[type] || TileID.Sets.Conversion.Sandstone[type] || TileID.Sets.Conversion.Ice[type];
	}

	public class Priest : Villager
	{
		private const int BlessingRange = 60;

		protected override Weapon Melee => new(ItemID.SilverHammer, 12, 50);

		protected override bool Collects(Item item) => item.type is ItemID.Daybloom or ItemID.Blinkroot or ItemID.Moonglow or ItemID.Waterleaf or ItemID.Shiverthorn;

		protected override Job FindJob(VillageState village, VillagerRecord record) =>
			new() { Place = Middle(VillageSystem.HomeOf(record).Area), Ticks = 1500 };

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
				if (npc.ModNPC is Villager && npc.Distance(NPC.Center) < BlessingRange * 16)
					npc.life = Math.Min(npc.life + 2, npc.lifeMax);
			}
		}
	}

	/// <summary>Watches over the village with a bow for distant monsters and a sword for near ones, and stands guard outside at night.</summary>
	public class Guard : Villager
	{
		private static int Gear => VillageSystem.Village?.GuardGear ?? 0;

		protected override Weapon Melee => Gear == 0 ? new(ModContent.ItemType<ArmingSword>(), 26, 35) : new(Outfitting.Sword(Gear), new[] { 26, 30, 36, 44, 56 }[Gear], 32);
		protected override Weapon? Bow => new(Outfitting.Bow(Gear), new[] { 16, 21, 27, 34, 45 }[Gear], 50 - Gear * 3);
		protected override int Sight => VillageSystem.Village?.Knows("Beacons") == true ? 50 : 35;
		protected override bool KeepsWatch => true;
		protected override bool Defends => true;
		protected override bool MansTower => true;
		protected override int RestTime => 120;

		public override string DescribeActivity() =>
			IsOnTower && Activity == Activity.OnWatch ? VillageSystem.Text("Activities.OnTower") : base.DescribeActivity();

		protected override bool Collects(Item item) => item.type is ItemID.WoodenArrow or ItemID.Lens;

		protected override void DoJob(VillageState village) => SetDefense(25 + Gear * 4);

		// Leaves their post for a boss on village land, but goes no further than that.
		protected override bool HasPlans(VillageState village)
		{
			bool isNeeded = village.Standing >= 0 && IsBossAbout();
			if (IsFollowing && !(isNeeded && village.IsOnLand(Main.player[Leader]))) {
				Dismiss(village);
				return false;
			}
			if (!IsFollowing && isNeeded) {
				foreach (Player player in Main.ActivePlayers) {
					if (!player.dead && village.IsOnLand(player)) {
						Join(player.whoAmI);
						break;
					}
				}
			}
			return IsFollowing && GoWithLeader(village);
		}

		// Walks from one part of the village to another, pausing to look around.
		protected override Job FindJob(VillageState village, VillagerRecord record)
		{
			int x = Main.rand.Next(village.Buildings.Where(b => b.Complete).ToList()).Area.Center.X + Main.rand.Next(-20, 21);
			(int left, int right) = Roads.Reach(village);
			x = Math.Clamp(x, left, right);
			int top = village.Buildings.Min(b => b.Area.Top) - 60, bottom = village.Buildings.Max(b => b.GroundY) + 60;
			return new Job { Place = new Rectangle(x - 1, top, 3, bottom - top), Ticks = 700 };
		}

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

		protected override bool Collects(Item item) => item.type is ItemID.Gel or ItemID.Lens;

		protected override Job FindJob(VillageState village, VillagerRecord record) =>
			new() { Place = Middle(VillageSystem.HomeOf(record).Area), Ticks = 2400 };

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

		protected override bool Collects(Item item) => item.createTile == TileID.MetalBars;

		public override string GetChat() => VillageSystem.Village is VillageState village && Outfitting.FirstNeed(village) is { Length: > 0 } need
			? $"{base.GetChat()}\n\n{VillageSystem.Text("Village.SmithNeeds", need)}" : base.GetChat();

		protected override Job FindJob(VillageState village, VillagerRecord record) =>
			new() { Place = Middle(VillageSystem.HomeOf(record).Area), Ticks = 1800, Strike = () => SoundEngine.PlaySound(SoundID.Item37 with { Volume = 0.4f }, NPC.Center) };

		public override void AddShops() => new NPCShop(Type, "Shop")
			.Add(Priced(ItemID.IronBar, 3))
			.Add(Priced(ItemID.WoodenArrow, 1))
			.Add(Priced(ItemID.IronHammer, 10))
			.Add(Priced(ModContent.ItemType<ArmingSword>(), 30), Friend)
			.Add(Priced(ModContent.ItemType<KiteShield>(), 50), Trusted)
			.Register();
	}
}
