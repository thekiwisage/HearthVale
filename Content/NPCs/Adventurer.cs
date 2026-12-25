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
using Terraria.ModLoader;

namespace HearthVale.Content.NPCs
{
	/// <summary>
	/// Leaves the village to explore caves, roping down where it is steep, and brings back ore and whatever else turns up.
	/// The ore pays for better weapons, which allow deeper trips. Will also go with a friend of the village to fight,
	/// and comes running when a boss is near.
	/// </summary>
	public class Adventurer : Villager
	{
		private enum Trip { None, Out, Gathering, Back }

		private const int LastDeparture = 38000;
		private const int RetryDelay = 7200;
		private const int MineTime = 45;
		private const int SearchTime = 900;
		private const int LongestTrip = 60 * 60 * 12;
		private const int TorchSpacing = 14;
		private const int RopeFrom = 4;
		private const int RopeClearance = 4;
		private const int MostRemembered = 12;
		private const int ProspectingDepth = 80;
		private const float RetreatBelow = 0.35f;
		private const int BaseDefense = 28;

		private const float RallyRange = 250 * 16;

		// By how well the village can equip them. See VillageState.Gear.
		private static readonly (int Damage, int Delay)[] Swords = { (22, 32), (28, 30), (34, 28), (42, 26), (55, 26) };
		private static readonly (int Damage, int Delay)[] Bows = { (16, 45), (21, 42), (27, 40), (34, 36), (45, 32) };
		private static readonly int[] DepthLimits = { 70, 120, 190, 280, 400 };

		private Trip trip;
		private List<Point> route;
		private int tripTicks;
		private int searching;
		private int retryDelay;
		private int oreFound;

		// What the village sent them to look for, most pressing first, and whether they have come across any.
		private List<int> wanted = new();
		private bool foundWanted;

		// Set on a trip to a floating island, which takes rope from the storehouse.
		private const int LeastRope = 30;
		private bool isClimbing;
		private int ropeLeft;

		private const int OpenTime = 60;
		private int opening;

		/// <summary>True if this trip, or the last one, turned up a chest.</summary>
		public bool LootedChest { get; private set; }

		private bool isRallied;

		private static int Gear => VillageSystem.Village?.Gear ?? 0;

		protected override Weapon Melee => Improve(new(Outfitting.Sword(Gear), Swords[Gear].Damage, Swords[Gear].Delay), Record?.Blade ?? 0);
		protected override Weapon? Bow => Improve(new(Outfitting.Bow(Gear), Bows[Gear].Damage, Bows[Gear].Delay), Record?.Bow ?? 0);

		private VillagerRecord Record => VillageSystem.Village?.Find(VillagerId);

		private Finds.Perks perks;

		/// <summary>Swaps in a found weapon if it is better, and applies whatever quickens the hand.</summary>
		private Weapon Improve(Weapon made, int found)
		{
			double better = Finds.Improvement(found, made.Item);
			Weapon weapon = better > 1 ? new Weapon(found, (int)(made.Damage * better), made.Delay) : made;
			return weapon with { Delay = (int)(weapon.Delay * (1 - perks.Haste)) };
		}
		protected override int Sight => IsFollowing ? 50 : 28;
		protected override float CourseSpeed => 2.6f * (1 + perks.Speed);
		protected override float WalkSpeed => base.WalkSpeed * (1 + perks.Speed);
		protected override bool IsAway => trip != Trip.None || IsFollowing;
		protected override int RestTime => 1200;

		public override void SetDefaults()
		{
			base.SetDefaults();
			NPC.lifeMax = 600;
			NPC.defense = BaseDefense;
			NPC.knockBackResist = 0.2f;
			NPC.lavaImmune = true;
			NPC.buffImmune[BuffID.OnFire] = true;
			NPC.buffImmune[BuffID.Burning] = true;
		}

		// On a trip, anything not nailed down. In the village, only what adventurers would use.
		protected override bool Collects(Item item) =>
			trip != Trip.None ? !item.IsACoin && !ItemID.Sets.IsAPickup[item.type]
			: Ores.IsOre(item.type) || item.type is ItemID.Rope or ItemID.Torch;

		protected override Job FindJob(VillageState village, VillagerRecord record)
		{
			bool canLeave = Main.time < LastDeparture && retryDelay <= 0 && NPC.life > NPC.lifeMax * 0.8f;
			return new Job {
				Place = Middle(VillageSystem.HomeOf(record).Area),
				Ticks = canLeave ? 600 : 1800,
				Finish = canLeave ? () => SetOut(village) : null
			};
		}

		private void SetOut(VillageState village)
		{
			retryDelay = RetryDelay;
			var feet = new Point((int)(NPC.Center.X / 16), (int)((NPC.Bottom.Y - 1) / 16));
			wanted = Outfitting.Wanted(village);
			foundWanted = LootedChest = false;
			opening = ropeLeft = 0;
			// A floating island comes before anything else, once there is rope enough to reach it.
			// Rope the player has stored is taken as meant for this.
			int rope = Storehouse.CountAll(village, ItemID.Rope);
			isClimbing = rope >= LeastRope && CavePaths.FindIsland(village, feet, rope, out ropeLeft) is List<Point> climb && (route = climb) != null;
			if (isClimbing) {
				Storehouse.SpendAny(village, ItemID.Rope, ropeLeft);
				VillageSystem.Announce("Village.IslandTrip", NPC.GivenName);
				Depart(village);
				return;
			}
			int depth = DepthLimits[village.Gear] + (wanted.Count > 0 ? ProspectingDepth : 0);
			route = wanted.FirstOrDefault() == ItemID.Hellstone ? CavePaths.Find(village, feet, Main.maxTilesY, mayDig: false, wanted, toUnderworld: true) : null;
			route ??= CavePaths.Find(village, feet, depth, mayDig: false, wanted);
			if (route == null && village.Explored.Count > 0) {
				// Everything within reach has been seen, so go back to the oldest places.
				village.Explored.RemoveRange(0, (village.Explored.Count + 1) / 2);
				route = CavePaths.Find(village, feet, depth, mayDig: false, wanted);
			}
			// Sink a well only when there is no other way down.
			if (route == null && village.Explored.Count == 0)
				route = CavePaths.Find(village, feet, depth, mayDig: true);
			if (route != null)
				Depart(village);
		}

		private void Depart(VillageState village)
		{
			trip = Trip.Out;
			tripTicks = oreFound = 0;
			// Mark it at once, so that nobody else heads for the same place.
			village.Explored.Add(route[^1]);
			if (village.Explored.Count > MostRemembered)
				village.Explored.RemoveAt(0);
			Follow(route.Select(Feet).ToList());
		}

#if DEBUG
		public void SetOutForTest(VillageState village)
		{
			LeaveCourse();
			StopWork();
			SetOut(village);
		}
#endif

		private static Vector2 Feet(Point p) => new(p.X * 16 + 8, (p.Y + 1) * 16);

		protected override void DoJob(VillageState village) => retryDelay--;

		protected override bool HasPlans(VillageState village)
		{
			perks = Finds.Total(Record?.Worn ?? new());
			NPC.defense = BaseDefense + village.Gear * 4 + perks.Defense;
			NPC.knockBackResist = perks.Sturdy ? 0 : 0.2f;
			if (perks.Healing > 0 && Main.GameUpdateCount % 60 == 0)
				NPC.life = Math.Min(NPC.life + perks.Healing * 2, NPC.lifeMax);
			Rally(village);
			if (IsFollowing)
				return GoWithLeader(village);
			if (trip == Trip.None)
				return false;

			bool hurt = NPC.life < NPC.lifeMax * RetreatBelow;
			tripTicks++;
			switch (trip) {
				case Trip.Out:
					Activity = Activity.Exploring;
					MarkTheWay(village);
					if (hurt || IsFull) {
						TurnBack(CourseStep);
					}
					else if (!IsOnCourse) {
						trip = Trip.Gathering;
						searching = SearchTime;
						// Hold on here, or the vanilla AI would wander off.
						Follow(new List<Vector2> { NPC.Bottom });
					}
					break;

				case Trip.Gathering:
					Activity = Activity.Exploring;
					Follow(new List<Vector2> { Feet(route[^1]) });
					if (hurt || IsFull || !Mine(village))
						TurnBack(route.Count - 1);
					break;

				case Trip.Back:
					Activity = Activity.Returning;
					if (!IsOnCourse || tripTicks > LongestTrip)
						ComeHome(village);
					break;
			}
			return true;
		}

		/// <summary>Strikes at the nearest ore. Returns false when there is nothing left to do here.</summary>
		private bool Mine(VillageState village)
		{
			Point here = route[^1];
			if (IsFull)
				return false;
			if (Treasure.All(village).Find(c => CavePaths.IsBeside(here, c)) is Chest chest) {
				NPC.direction = chest.x * 16 + 16 > NPC.Center.X ? 1 : -1;
				if (++opening == 1)
					SoundEngine.PlaySound(SoundID.MenuOpen, NPC.Center);
				if (opening < OpenTime)
					return true;
				opening = 0;
				List<(int Type, int Stack)> loot = Treasure.Take(village, chest);
				foreach ((int type, int stack) in loot)
					Take(type, stack);
				LootedChest |= loot.Count > 0;
				return loot.Count > 0;
			}
			if (CavePaths.OresNear(village, here).OrderBy(o => wanted.Contains(Ores.ItemFor(Main.tile[o.X, o.Y].TileType)) ? 0 : 1).ThenBy(o => Math.Abs(o.X - here.X) + Math.Abs(o.Y - here.Y)).Cast<Point?>().FirstOrDefault() is Point ore) {
				ShowWork();
				if (tripTicks % MineTime == 0) {
					int item = Ores.ItemFor(Main.tile[ore.X, ore.Y].TileType);
					Construction.Dig(village, ore.X, ore.Y);
					// A block that will not come loose is not worth the wait.
					if (Main.tile[ore.X, ore.Y].HasTile)
						return false;
					Carry(item, 1);
					oreFound++;
					foundWanted |= wanted.Contains(item);
				}
				return true;
			}

			if (oreFound > 0 || LootedChest || --searching <= 0) {
				// Even a poor cave has something in it.
				if (oreFound == 0 && !LootedChest) {
					Carry(Good.Stone, 15);
					Carry(ItemID.Cobweb, Main.rand.Next(5, 16));
				}
				Prospect(here);
				return false;
			}
			if (searching % 40 == 0)
				ShowWork();
			return true;
		}

		/// <summary>Someone who knows what to look for finds a little of it in most places, even where none shows.</summary>
		private void Prospect(Point here)
		{
			if (isClimbing || foundWanted || wanted.Count == 0 || wanted[0] == ItemID.Hellstone && here.Y < Main.UnderworldLayer)
				return;
			foundWanted = true;
			int count = Main.rand.Next(6, 13);
			Carry(wanted[0], count);
			oreFound += count;
		}

		public override string DescribeActivity() => Activity == Activity.Exploring && isClimbing ? VillageSystem.Text("Activities.Climbing")
			: Activity == Activity.Exploring && wanted.Count > 0
			? VillageSystem.Text("Activities.Seeking", Lang.GetItemNameValue(wanted[0])) : base.DescribeActivity();

		private void TurnBack(int from)
		{
			trip = Trip.Back;
			Follow(route.Take(Math.Clamp(from, 1, route.Count)).Reverse().Select(Feet).ToList());
		}

		private void ComeHome(VillageState village)
		{
			if (IsOnCourse)
				MoveTo(Middle(village.Hall.Area));
			LeaveCourse();
			trip = Trip.None;

			village.Ore += oreFound;
			if (CarriedList is { Length: > 0 } finds)
				VillageSystem.Announce("Village.Returned", NPC.GivenName, finds);
			ChooseKit(village);
			// Rope that was not needed after all.
			if (ropeLeft > 0)
				Carry(ItemID.Rope, ropeLeft);
			ropeLeft = 0;
			isClimbing = false;
			DropEverythingOff();
		}

		/// <summary>Keeps whatever is better than what they had. The rest goes to the storehouse with everything else.</summary>
		private void ChooseKit(VillageState village)
		{
			if (Record is not VillagerRecord record)
				return;
			var before = new[] { record.Blade, record.Bow }.Concat(record.Worn).ToList();
			List<int> spare = Finds.Outfit(record, village.Gear, TakeSingles());
			foreach (int type in spare)
				Take(type, 1);
			var added = new[] { record.Blade, record.Bow }.Concat(record.Worn).Where(t => t != 0 && !before.Contains(t)).ToList();
			if (added.Count > 0)
				VillageSystem.Announce("Village.Equipped", NPC.GivenName, string.Join(" ", added.Select(t => $"[i:{t}]")));
		}

		public override string GetChat()
		{
			if (Record is not VillagerRecord record)
				return base.GetChat();
			var kit = new[] { Melee.Item, Bow.Value.Item }.Concat(record.Worn);
			return $"{base.GetChat()}\n\n{VillageSystem.Text("Village.Kit", string.Join(" ", kit.Select(t => $"[i:{t}]")))}";
		}

		/// <summary>Hangs ropes down the drops, lays platforms over the gaps and leaves torches along the way, which the player is welcome to use.</summary>
		private void MarkTheWay(VillageState village)
		{
			int i = Math.Min(CourseStep, route.Count - 1);
			Point here = route[i];
			if (Terrain.IsGround(Main.tile[here.X, here.Y]) && Terrain.IsNatural(Main.tile[here.X, here.Y]) && !village.IsPlayerPlaced(here.X, here.Y))
				Construction.Dig(village, here.X, here.Y);
			// Leave the streets alone. A torch beside a door would keep it from opening.
			if (village.Buildings.Any(b => here.X >= b.Area.Left - RopeClearance && here.X < b.Area.Right + RopeClearance && here.Y < b.Whole.Bottom))
				return;

			// Lay a platform wherever the way goes straight over a drop.
			if (i > 0 && i < route.Count - 1 && route[i - 1].Y == here.Y && (route[i + 1].Y == here.Y || isClimbing) && !CavePaths.HasFloor(here.X, here.Y))
				Construction.PlaceFitting(here.X, here.Y + 1, TileID.Platforms);
			// A quarry has stairs and torches of its own.
			if (CavePaths.IsInShaft(village, here))
				return;

			int first = i, last = i;
			while (first > 0 && route[first - 1].X == here.X)
				first--;
			while (last < route.Count - 1 && route[last + 1].X == here.X)
				last++;
			if (Math.Abs(route[last].Y - route[first].Y) >= RopeFrom)
				HangRope(here);
			else if (i % TorchSpacing == 0 && CavePaths.IsUnderground(here) && !Main.tile[here.X, here.Y].HasTile)
				Construction.PlaceFitting(here.X, here.Y, TileID.Torches);
		}

		private void HangRope(Point here)
		{
			if (isClimbing && ropeLeft <= 0 || Main.tile[here.X, here.Y].HasTile && Main.tile[here.X, here.Y].TileType == TileID.Rope)
				return;
			Construction.PlaceFitting(here.X, here.Y, TileID.Rope);
			if (isClimbing && Main.tile[here.X, here.Y].HasTile && Main.tile[here.X, here.Y].TileType == TileID.Rope)
				ropeLeft--;
		}

		/// <summary>Joins any player fighting a boss near the village, or anywhere at all if it is one the village set out to challenge.</summary>
		private void Rally(VillageState village)
		{
			bool isChallenge = BossHunt.Current != null;
			if (!isChallenge && !IsBossAbout()) {
				if (isRallied)
					Dismiss(village);
				return;
			}
			if (IsFollowing || trip != Trip.None && !isChallenge || village.Standing < 0)
				return;

			var hall = new Vector2(village.Hall.Area.Center.X * 16, village.Hall.GroundY * 16);
			foreach (Player player in Main.ActivePlayers) {
				if (!player.dead && (isChallenge || player.Distance(hall) < RallyRange)) {
					Join(player.whoAmI);
					isRallied = true;
					VillageSystem.Announce("Village.Rally", NPC.GivenName);
					return;
				}
			}
		}

		protected override void Join(int player)
		{
			trip = Trip.None;
			base.Join(player);
		}

		protected override void Dismiss(VillageState village)
		{
			isRallied = false;
			base.Dismiss(village);
		}

		public override void SetChatButtons(ref string button, ref string button2)
		{
			button = VillageSystem.Text(IsFollowing ? "Buttons.Dismiss" : "Buttons.Join");
			button2 = VillageSystem.Text("Buttons.Challenge");
		}

		public override void OnChatButtonClicked(bool firstButton, ref string shopName)
		{
			if (VillageSystem.Village is not VillageState village)
				return;
			if (!firstButton) {
				Main.npcChatText = Challenge(village);
			}
			else if (IsFollowing) {
				Dismiss(village);
				Main.npcChatText = VillageSystem.Text("Village.Dismissed");
			}
			else if (Reputation.RankOf(village) < Rank.Friend && BossHunt.Ready(village).Count == 0) {
				Main.npcChatText = VillageSystem.Text("Village.WillNotJoin");
			}
			else {
				Join(Main.myPlayer);
				isRallied = false;
				Main.npcChatText = VillageSystem.Text("Village.Joined");
			}
		}

		/// <summary>Talks over the next boss, and hands out a horn to call the village with from anywhere.</summary>
		private static string Challenge(VillageState village)
		{
			Player player = Main.LocalPlayer;
			string answer = BossHunt.Challenge(village, player);
			if (BossHunt.Willing(village).Count == 0 || player.HasItem(ModContent.ItemType<WarHorn>()))
				return answer;
			player.QuickSpawnItem(player.GetSource_GiftOrReward(), ModContent.ItemType<WarHorn>());
			return answer + "\n\n" + VillageSystem.Text("Village.HornGiven");
		}
	}
}
