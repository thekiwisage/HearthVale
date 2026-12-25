using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using HearthVale.Content.Items;
using Microsoft.Xna.Framework;
using Terraria;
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
		private const float RetreatBelow = 0.35f;

		private const float RallyRange = 250 * 16;

		// By how well the village can equip them. See VillageState.Gear.
		private static readonly Weapon[] Swords = {
			new(ItemID.IronBroadsword, 22, 32), new(ItemID.SilverBroadsword, 28, 30), new(ItemID.GoldBroadsword, 34, 28),
			new(ItemID.PlatinumBroadsword, 42, 26), new(ItemID.NightsEdge, 55, 26)
		};
		private static readonly Weapon[] Bows = {
			new(ItemID.IronBow, 16, 45), new(ItemID.SilverBow, 21, 42), new(ItemID.GoldBow, 27, 40),
			new(ItemID.PlatinumBow, 34, 36), new(ItemID.MoltenFury, 45, 32)
		};
		private static readonly int[] DepthLimits = { 70, 120, 190, 280, 400 };

		private Trip trip;
		private List<Point> route;
		private int tripTicks;
		private int searching;
		private int retryDelay;
		private int oreFound;

		private bool isRallied;

		private static int Gear => VillageSystem.Village?.Gear ?? 0;

		protected override Weapon Melee => Swords[Gear];
		protected override Weapon? Bow => Bows[Gear];
		protected override int Sight => IsFollowing ? 50 : 28;
		protected override float CourseSpeed => 2.6f;
		protected override bool IsAway => trip != Trip.None || IsFollowing;
		protected override int RestTime => 1200;

		public override void SetDefaults()
		{
			base.SetDefaults();
			NPC.lifeMax = 600;
			NPC.defense = 28;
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
			int depth = DepthLimits[village.Gear];
			route = CavePaths.Find(village, feet, depth, mayDig: false);
			if (route == null && village.Explored.Count > 0) {
				// Everything within reach has been seen, so go back to the oldest places.
				village.Explored.RemoveRange(0, (village.Explored.Count + 1) / 2);
				route = CavePaths.Find(village, feet, depth, mayDig: false);
			}
			// Sink a well only when there is no other way down.
			if (route == null && village.Explored.Count == 0)
				route = CavePaths.Find(village, feet, depth, mayDig: true);
			if (route == null)
				return;
			trip = Trip.Out;
			tripTicks = oreFound = 0;
			// Mark it at once, so that nobody else heads for the same place.
			village.Explored.Add(route[^1]);
			if (village.Explored.Count > MostRemembered)
				village.Explored.RemoveAt(0);
			Follow(route.Select(Feet).ToList());
		}

		private static Vector2 Feet(Point p) => new(p.X * 16 + 8, (p.Y + 1) * 16);

		protected override void DoJob(VillageState village) => retryDelay--;

		protected override bool HasPlans(VillageState village)
		{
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
			if (CavePaths.OresNear(village, here).OrderBy(o => Math.Abs(o.X - here.X) + Math.Abs(o.Y - here.Y)).Cast<Point?>().FirstOrDefault() is Point ore) {
				ShowWork();
				if (tripTicks % MineTime == 0) {
					int item = Ores.ItemFor(Main.tile[ore.X, ore.Y].TileType);
					Construction.Dig(village, ore.X, ore.Y);
					// A block that will not come loose is not worth the wait.
					if (Main.tile[ore.X, ore.Y].HasTile)
						return false;
					Carry(item, 1);
					oreFound++;
				}
				return true;
			}

			if (oreFound > 0 || --searching <= 0) {
				// Even a poor cave has something in it.
				if (oreFound == 0) {
					Carry(Good.Stone, 15);
					Carry(ItemID.Cobweb, Main.rand.Next(5, 16));
				}
				return false;
			}
			if (searching % 40 == 0)
				ShowWork();
			return true;
		}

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

			int before = village.Gear;
			village.Ore += oreFound;
			if (CarriedList is { Length: > 0 } finds)
				VillageSystem.Announce("Village.Returned", NPC.GivenName, finds);
			if (village.Gear > before)
				VillageSystem.Announce("Village.BetterGear");
			DropEverythingOff();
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
			if (i > 0 && i < route.Count - 1 && route[i - 1].Y == here.Y && route[i + 1].Y == here.Y && !CavePaths.HasFloor(here.X, here.Y))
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
				Construction.PlaceFitting(here.X, here.Y, TileID.Rope);
			else if (i % TorchSpacing == 0 && CavePaths.IsUnderground(here) && !Main.tile[here.X, here.Y].HasTile)
				Construction.PlaceFitting(here.X, here.Y, TileID.Torches);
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
			if (BossHunt.Ready(village).Count == 0 || player.HasItem(ModContent.ItemType<WarHorn>()))
				return answer;
			player.QuickSpawnItem(player.GetSource_GiftOrReward(), ModContent.ItemType<WarHorn>());
			return answer + "\n\n" + VillageSystem.Text("Village.HornGiven");
		}
	}
}
