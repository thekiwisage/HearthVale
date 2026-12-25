using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Common.Talk;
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
		private const int LongDrop = 12;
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
		// How much of the rope the player had stored, and where on the way the climb begins.
		private int ropeGiven;
		private int climbFrom;

		// The last search for an island that found none: how much rope there was, and on which day.
		private (int Rope, int Day)? noIsland;
		// The last day there was no way down to the underworld.
		private int noUnderworld = -1;

		private const int OpenTime = 60;
		private int opening;
		private const int LookInterval = 4;
		// Leaves room for whatever they set out to get.
		private const int PotsUntil = 50;

		/// <summary>True if this trip, or the last one, turned up a chest.</summary>
		public bool LootedChest { get; private set; }

		private bool isRallied;
		// Told to go home during a fight, so they stay out of the rest of it.
		private bool isSentHome;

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
		protected override float CourseSpeed => (IsFollowing ? 5.5f : 2.6f) * (1 + perks.Speed);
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
			opening = ropeLeft = ropeGiven = 0;
			// A floating island comes before anything else, once there is rope enough to reach it.
			// Rope the player has stored is taken as meant for this.
			Storehouse.Update(village);
			int rope = Storehouse.CountAll(village, ItemID.Rope);
			bool mayClimb = rope >= LeastRope && !Storehouse.IsInUse(village) && !(noIsland is var (least, day) && rope <= least && village.Day == day);
			isClimbing = mayClimb && CavePaths.FindIsland(village, feet, rope, out ropeLeft, out climbFrom) is List<Point> climb && (route = climb) != null;
			if (mayClimb && !isClimbing) {
				noIsland = (rope, village.Day);
				// One long search is enough for now. The next place to look comes up shortly.
				retryDelay = 0;
				return;
			}
			if (isClimbing) {
				ropeLeft = Storehouse.SpendAny(village, ItemID.Rope, ropeLeft, out ropeGiven);
				VillageSystem.Announce("Village.IslandTrip", NPC.GivenName);
				Depart(village);
				return;
			}
			int depth = DepthLimits[village.Gear] + (wanted.Count > 0 ? ProspectingDepth : 0);
			if (wanted.FirstOrDefault() == ItemID.Hellstone && noUnderworld != village.Day) {
				route = CavePaths.Find(village, feet, Main.maxTilesY, mayDig: false, wanted, toUnderworld: true);
				if (route == null) {
					noUnderworld = village.Day;
					retryDelay = 0;
					return;
				}
			}
			else {
				route = CavePaths.Find(village, feet, depth, mayDig: false, wanted);
			}
			if (route == null && village.Explored.Count > 0) {
				// Everything within reach has been seen, so go back to the oldest places next time.
				village.Explored.RemoveRange(0, (village.Explored.Count + 1) / 2);
				retryDelay = 0;
				return;
			}
			// Sink a well only when there is no other way down.
			route ??= CavePaths.Find(village, feet, depth, mayDig: true);
			if (route != null)
				Depart(village);
			else
				retryDelay = RetryDelay * 3;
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
		public void SetOutForTest(VillageState village, List<Point> way = null)
		{
			LeaveCourse();
			StopWork();
			if (way == null) {
				SetOut(village);
				return;
			}
			LootedChest = isClimbing = false;
			opening = ropeLeft = ropeGiven = 0;
			route = way;
			Depart(village);
		}
#endif

		private static Vector2 Feet(Point p) => new(p.X * 16 + 8, (p.Y + 1) * 16);

		protected override void DoJob(VillageState village)
		{
			retryDelay--;
			perks = Finds.Total(Record?.Worn ?? new());
			SetDefense(BaseDefense + village.Gear * 4 + perks.Defense);
			NPC.knockBackResist = perks.Sturdy ? 0 : 0.2f;
			if (perks.Healing > 0 && Main.GameUpdateCount % 60 == 0)
				NPC.life = Math.Min(NPC.life + perks.Healing * 2, NPC.lifeMax);
		}

		protected override bool Defends => true;

		protected override bool HasPlans(VillageState village)
		{
			Rally(village);
			if (IsFollowing) {
				bool isWith = GoWithLeader(village);
				if (IsFollowing && IsOnCourse && route != null && !IsUsingMirror)
					MarkTheWay(village);
				return isWith;
			}
			if (trip == Trip.None)
				return false;

			IsHalted = false;
			bool hurt = NPC.life < NPC.lifeMax * RetreatBelow;
			tripTicks++;
			switch (trip) {
				case Trip.Out:
					Activity = Activity.Exploring;
					if (!hurt && LootOnTheWay(village, PotsUntil))
						break;
					MarkTheWay(village);
					if (hurt || IsFull) {
						ForgetIsland(village);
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
					if (IsOnCourse && !hurt && tripTicks <= LongestTrip && LootOnTheWay(village, int.MaxValue))
						break;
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
			if (Treasure.Near(village, here) is Chest chest)
				return Open(village, chest);
			if (CavePaths.OresNear(village, here).OrderBy(o => wanted.Contains(Ores.ItemFor(Main.tile[o.X, o.Y].TileType)) ? 0 : 1).ThenBy(o => Math.Abs(o.X - here.X) + Math.Abs(o.Y - here.Y)).Cast<Point?>().FirstOrDefault() is Point ore) {
				ShowWork();
				if (tripTicks % MineTime == 0) {
					int item = Ores.ItemFor(Main.tile[ore.X, ore.Y].TileType);
					Construction.Dig(village, ore.X, ore.Y, salvage: false);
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

		/// <summary>Works at a chest until it is empty and broken. Returns false if it would not budge.</summary>
		private bool Open(VillageState village, Chest chest)
		{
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

		/// <summary>Stops for any chest they pass, and breaks pots and traps without breaking stride. Returns true while busy with a chest.</summary>
		private bool LootOnTheWay(VillageState village, int potsUntil)
		{
			if (IsFull || opening == 0 && tripTicks % LookInterval != 0)
				return false;
			var feet = new Point((int)(NPC.Center.X / 16), (int)((NPC.Bottom.Y - 1) / 16));
			if (Treasure.Beside(village, feet) is Chest chest) {
				IsHalted = true;
				Open(village, chest);
				return true;
			}
			opening = 0;
			if ((Treasure.BreakTrap(village, feet) ?? (Burden < potsUntil ? Treasure.SmashPot(village, feet) : null)) is List<(int Type, int Stack)> loot) {
				ShowWork();
				foreach ((int type, int stack) in loot)
					Take(type, stack);
			}
			return false;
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

		/// <summary>An island they never got to is still worth a visit.</summary>
		private void ForgetIsland(VillageState village)
		{
			if (trip == Trip.Out && isClimbing && !LootedChest)
				village.Explored.Remove(route[^1]);
		}

		private void TurnBack(int from)
		{
			trip = Trip.Back;
			opening = 0;
			Follow(CavePaths.Straighten(route.Take(Math.Clamp(from, 1, route.Count)).ToList()).AsEnumerable().Reverse().Select(Feet).ToList());
		}

		private void ComeHome(VillageState village)
		{
			if (IsOnCourse)
				UseMirror(Middle(village.Hall.Area));
			LeaveCourse();
			trip = Trip.None;

			if (CarriedList is { Length: > 0 } finds)
				VillageSystem.Announce("Village.Returned", NPC.GivenName, finds);
			FinishTrip(village);
			DropEverythingOff();
		}

		/// <summary>Settles what a trip brought in, however it ended.</summary>
		private void FinishTrip(VillageState village)
		{
			village.Ore += oreFound;
			ChooseKit(village);
			// Rope that was not needed after all goes back to whoever it came from.
			if (Storehouse.Return(village, ItemID.Rope, ropeLeft, ropeGiven) is int left and > 0)
				Carry(ItemID.Rope, left);
			oreFound = ropeLeft = ropeGiven = opening = 0;
			isClimbing = false;
		}

		public override Cargo Stow()
		{
			Cargo cargo = base.Stow();
			if (trip != Trip.None) {
				(cargo.Rope, cargo.PlayersRope, cargo.Ore) = (ropeLeft, ropeGiven, oreFound);
				cargo.Island = isClimbing && !LootedChest ? route[^1] : null;
			}
			return cargo;
		}

		public override void Resume(VillageState village, Cargo cargo)
		{
			village.Ore += cargo.Ore;
			if (Storehouse.Return(village, ItemID.Rope, cargo.Rope, cargo.PlayersRope) is int left and > 0)
				Carry(ItemID.Rope, left);
			// They never got there, so it is still worth a visit.
			if (cargo.Island is Point island)
				village.Explored.Remove(island);
			base.Resume(village, cargo);
		}

		protected override void DropLoad()
		{
			base.DropLoad();
			if (VillageSystem.Village is VillageState village)
				ForgetIsland(village);
			if (trip != Trip.None)
				PutDown(ItemID.Rope, ropeLeft, NPC.Hitbox);
			ropeLeft = 0;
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
			isPlanning = false;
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
			Tile inTheWay = Main.tile[here.X, here.Y];
			if (Terrain.IsGround(inTheWay) && (Terrain.IsNatural(inTheWay) || Ores.ItemFor(inTheWay.TileType) != 0 && Outfitting.CanMine(village, inTheWay.TileType)) && !village.IsPlayerPlaced(here.X, here.Y) && !village.IsSupport(here.X, here.Y))
				Construction.Dig(village, here.X, here.Y);
			// Leave the streets alone. A torch beside a door would keep it from opening.
			if (village.Buildings.Any(b => here.X >= b.Area.Left - RopeClearance && here.X < b.Area.Right + RopeClearance && here.Y < b.Whole.Bottom))
				return;

			// Lay a platform wherever the way goes straight over a drop.
			if (i > 0 && i < route.Count - 1 && route[i - 1].Y == here.Y && (route[i + 1].Y == here.Y || isClimbing) && !CavePaths.HasFloor(here.X, here.Y) && !CavePaths.IsWell(here.X, here.Y))
				Construction.PlaceFitting(here.X, here.Y + 1, TileID.Platforms);
			// A quarry has stairs and torches of its own.
			if (CavePaths.IsInShaft(village, here))
				return;

			int first = i, last = i;
			while (first > 0 && route[first - 1].X == here.X)
				first--;
			while (last < route.Count - 1 && route[last + 1].X == here.X)
				last++;
			// Going about with a player, leave a rope only where nobody could do without.
			if (Math.Abs(route[last].Y - route[first].Y) >= (IsFollowing ? LongDrop : RopeFrom))
				HangRope(here, isClimbing && i >= climbFrom);
			else if (!IsFollowing && i % TorchSpacing == 0 && CavePaths.IsUnderground(here) && !Main.tile[here.X, here.Y].HasTile)
				Construction.PlaceFitting(here.X, here.Y, TileID.Torches);
		}

		/// <param name="isCounted">True for the rope brought along to reach an island.</param>
		private void HangRope(Point here, bool isCounted)
		{
			if (isCounted && ropeLeft <= 0 || Main.tile[here.X, here.Y].HasTile && Main.tile[here.X, here.Y].TileType == TileID.Rope)
				return;
			Construction.PlaceFitting(here.X, here.Y, TileID.Rope);
			if (isCounted && Main.tile[here.X, here.Y].HasTile && Main.tile[here.X, here.Y].TileType == TileID.Rope)
				ropeLeft--;
		}

		/// <summary>Joins any player fighting a boss near the village, or anywhere at all if it is one the village set out to challenge.</summary>
		private void Rally(VillageState village)
		{
			bool isChallenge = BossHunt.Current != null;
			if (!isChallenge && !IsBossAbout()) {
				isSentHome = false;
				if (isRallied)
					Dismiss(village);
				return;
			}
			if (IsFollowing || isSentHome || trip != Trip.None && !isChallenge || village.Standing < 0)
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
			if (trip != Trip.None && VillageSystem.Village is VillageState village) {
				if (isClimbing && !LootedChest)
					village.Explored.Remove(route[^1]);
				FinishTrip(village);
			}
			trip = Trip.None;
			base.Join(player);
		}

		protected override void Dismiss(VillageState village)
		{
			isRallied = false;
			base.Dismiss(village);
		}

		protected override void SetCourse(List<Point> way) => route = way;

		protected override void SayLost() => Conversation.SayTo(VillagerId, VillageSystem.Text("Talk.NoWay"));

		/// <summary>What they carry and what they fight with, for conversation.</summary>
		public string Haul => CarriedList ?? "";
		public string Arms => string.Join(" ", new[] { Melee.Item, Bow.Value.Item }.Concat(Record?.Worn ?? new()).Select(t => $"[i:{t}]"));

		public bool WillGoWith(VillageState village) => Reputation.RankOf(village) >= Rank.Friend || BossHunt.Ready(village).Count > 0;

		/// <summary>Sets off with a player, from wherever they are. Returns why not, or null.</summary>
		public string GoWith(VillageState village, int player)
		{
			if (!WillGoWith(village))
				return VillageSystem.Text("Village.WillNotJoin");
			if (!IsFollowing)
				Join(player);
			isRallied = isSentHome = false;
			return null;
		}

		public void HeadHome(VillageState village)
		{
			if (!IsFollowing)
				return;
			isSentHome = true;
			Dismiss(village);
		}

		// Whether the chat window shows the choices for going somewhere together. Only the local player's uses it.
		private static bool isPlanning;

		public override void AddShops() => new NPCShop(Type, FindsShop.Name).Register();

		public override void ModifyActiveShop(string shopName, Item[] items)
		{
			if (VillageSystem.Village is VillageState village)
				FindsShop.Fill(village, items);
		}

		public override void SetChatButtons(ref string button, ref string button2)
		{
			if (!isPlanning && !IsFollowing) {
				button = VillageSystem.Text("Buttons.Finds");
				button2 = VillageSystem.Text("Buttons.Plan");
				return;
			}
			button = VillageSystem.Text(IsFollowing ? "Buttons.Dismiss" : "Buttons.Join");
			button2 = VillageSystem.Text("Buttons.Challenge");
		}

		public override void OnChatButtonClicked(bool firstButton, ref string shopName)
		{
			if (VillageSystem.Village is not VillageState village)
				return;
			if (!isPlanning && !IsFollowing) {
				if (!firstButton) {
					isPlanning = true;
					Main.npcChatText = VillageSystem.Text("Village.Planning");
				}
				else if (Reputation.RankOf(village) == Rank.Outlaw)
					Main.npcChatText = VillageSystem.Text("Village.OutlawTrade");
				else if (FindsShop.Stock(village).Count == 0)
					Main.npcChatText = VillageSystem.Text("Village.NoFinds");
				else
					shopName = FindsShop.Name;
				return;
			}
			if (!firstButton) {
				Main.npcChatText = Challenge(village);
			}
			else if (IsFollowing) {
				HeadHome(village);
				Main.npcChatText = VillageSystem.Text("Village.Dismissed");
			}
			else {
				Main.npcChatText = GoWith(village, Main.myPlayer) ?? VillageSystem.Text("Village.Joined");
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
