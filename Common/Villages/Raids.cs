using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Content.Items;
using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Every few nights a band of goblins or bandits marches on the village. The fighters go out to meet them. If they get
	/// through, they tear at the buildings and carry goods off, and there is mending to do in the morning.
	/// </summary>
	public static class Raids
	{
		private const int LeastBuildings = 5;
		private const int LeastGap = 4;
		private const int MostGap = 7;
		private const int MostRaiders = 14;
		private const int LateWarning = 40000;
		private const int StartsAt = 5400;
		// Any later and it would be dawn before they had done much.
		private const int LatestStart = 27000;
		// They gather for a moment first, so that the fighters can set out to meet them.
		private const int MusterTime = 480;
		private const int SpawnInterval = 20;
		private const int LeaveWithin = 1800;
		private const int TheftSize = 6;
		private const int WreckReach = 6;
		private const int LessonOfWar = 6000;
		// This many tiles below the road, a raider is not on it.
		private const int OutOfReach = 3;

		private static readonly Func<int>[] Goblins = {
			ModContent.NPCType<GoblinRaider>, ModContent.NPCType<GoblinBowman>, ModContent.NPCType<GoblinRaider>, ModContent.NPCType<GoblinLooter>, ModContent.NPCType<GoblinBruiser>
		};
		private static readonly Func<int>[] Bandits = {
			ModContent.NPCType<Bandit>, ModContent.NPCType<BanditCrossbowman>, ModContent.NPCType<Bandit>, ModContent.NPCType<BanditSwordsman>
		};

		private static int toCome, size, clock, leaving, wrecked, stolen, playerKills;
		private static bool isLost;

		/// <summary>True from the call to arms, shortly before the first of them arrives, until the last is gone.</summary>
		public static bool IsOn { get; private set; }

		/// <summary>True once they have had enough and are making off.</summary>
		public static bool IsLeaving => leaving > 0;

		/// <summary>Which way they come from, and so go back to: -1 for the left.</summary>
		public static int Side => VillageSystem.Village?.RaidSide ?? 1;

		public static void Reset()
		{
			IsOn = isLost = false;
			toCome = size = clock = leaving = wrecked = stolen = playerKills = 0;
		}

		private static bool HasLookout(VillageState village) => village.Buildings.Any(b => b.Plan == "Watchtower" && b.Complete);

		private static int SizeFor(VillageState village) => Math.Min(MostRaiders, 3 + village.Buildings.Count(b => b.Complete) / 2 + village.RaidsFought / 2);

		private static string BandName(VillageState village) => VillageSystem.Text(village.IsBanditRaid ? "Raids.Bandits" : "Raids.Goblins");

		private static string SideName(VillageState village) => VillageSystem.Text(village.RaidSide < 0 ? "Raids.Left" : "Raids.Right");

		/// <summary>Decides at dawn whether anyone is coming tonight. A lookout sees them in time to say so at once.</summary>
		public static void NewDay(VillageState village)
		{
			village.IsRaidTonight = false;
			if (village.NextRaid == 0)
				village.NextRaid = village.Day + LeastGap;
			// The next one is only settled once this one is over.
			if (IsOn || village.Day < village.NextRaid || village.Buildings.Count(b => b.Complete) < LeastBuildings || village.NeedsRepair)
				return;
			village.IsRaidTonight = true;
			village.RaidSide = Main.rand.NextBool() ? -1 : 1;
			village.IsBanditRaid = Main.rand.NextBool(3);
			village.HasWarned = false;
			if (HasLookout(village))
				Warn(village);
		}

		private static void Warn(VillageState village)
		{
			village.HasWarned = true;
			VillageSystem.Announce(HasLookout(village) ? "Raids.Warning" : "Raids.LateWarning", SizeFor(village), BandName(village), SideName(village));
		}

		/// <summary>Call every tick.</summary>
		public static void Update(VillageState village)
		{
			if (!IsOn) {
				if (!village.IsRaidTonight)
					return;
				if (Main.dayTime) {
					if (!village.HasWarned && Main.time > LateWarning)
						Warn(village);
					return;
				}
				// One disaster a night is enough.
				if (Main.bloodMoon || Main.invasionType != 0 || Main.pumpkinMoon || Main.snowMoon) {
					village.IsRaidTonight = false;
					village.NextRaid = village.Day + 2;
					return;
				}
				if (Main.time >= StartsAt && Main.time < LatestStart && BossHunt.Current == null)
					Begin(village);
				return;
			}

			// A sundial can bring the morning before the first of them has come, and then nobody has won or lost anything.
			if (Main.dayTime && toCome == size) {
				Reset();
				village.NextRaid = village.Day + 2;
				VillageSystem.Announce("Raids.CalledOff", BandName(village));
				return;
			}

			if (toCome > 0 && !IsLeaving && clock-- <= 0) {
				clock = SpawnInterval;
				Spawn(village);
			}
			var raiders = Main.npc.Where(n => n.active && n.ModNPC is Raider).ToList();
			if (toCome <= 0 && raiders.Count == 0) {
				End(village);
				return;
			}
			if (IsLeaving) {
				if (leaving > 1) {
					leaving--;
					return;
				}
				// Whoever has not got away by now slips off into the dark, but never while someone is looking.
				bool isAnyoneLeft = false;
				foreach (NPC npc in raiders) {
					if (((Raider)npc.ModNPC).IsSeen())
						isAnyoneLeft = true;
					else
						npc.active = false;
				}
				if (!isAnyoneLeft)
					End(village);
				return;
			}
			bool hadTheirFill = wrecked >= 12 + size * 5;
			if (Main.dayTime || hadTheirFill) {
				// A straggler or two chased off at dawn is no defeat.
				isLost = hadTheirFill || (raiders.Count + toCome) * 2 >= size;
				leaving = LeaveWithin;
				toCome = 0;
			}
		}

		private static void Begin(VillageState village)
		{
			Reset();
			IsOn = true;
			village.IsRaidTonight = false;
			toCome = size = SizeFor(village);
			clock = MusterTime;
			VillageSystem.Announce("Raids.Begin", BandName(village), SideName(village));
		}

		private static void Spawn(VillageState village)
		{
			var walk = new Roads.Walk(village);
			int x = village.RaidSide < 0 ? walk.Left + 2 : walk.Right - 2;
			if (walk.RowAt(x) is not int row)
				(x, row) = (village.Hall.Area.Center.X, village.Hall.GroundY);
			Func<int>[] band = village.IsBanditRaid ? Bandits : Goblins;
			int index = NPC.NewNPC(new EntitySource_WorldEvent(), x * 16 + 8, row * 16, band[toCome % band.Length]());
			toCome--;
			if (index >= Main.maxNPCs)
				return;
			NPC npc = Main.npc[index];
			// They grow bolder and better armed each time.
			float strength = (1 + 0.12f * Math.Min(village.RaidsFought, 12)) * (Main.hardMode ? 2.2f : NPC.downedBoss3 ? 1.4f : 1);
			npc.lifeMax = npc.life = (int)(npc.lifeMax * strength);
			npc.damage = npc.defDamage = (int)(npc.damage * Math.Sqrt(strength));
			npc.netUpdate = true;
		}

		private static void End(VillageState village)
		{
			bool isWon = !isLost || wrecked == 0 && stolen == 0;
			(int kills, int damage, int taken) = (playerKills, wrecked, stolen);
			Reset();
			village.RaidsFought++;
			village.NextRaid = village.Day + Main.rand.Next(LeastGap, MostGap + 1);
			village.NeedsRepair |= damage > 0;
			if (!isWon) {
				village.LastDefeat = village.Day;
				VillageSystem.Announce("Raids.Lost", damage, taken);
				return;
			}
			village.LastVictory = village.Day;
			foreach (VillagerRecord record in village.Villagers) {
				if (record.Alive && record.Profession is Profession.Guard or Profession.Adventurer)
					Wellbeing.Practise(record, LessonOfWar);
			}
			VillageSystem.Announce(damage > 0 ? "Raids.WonWithDamage" : "Raids.Won", damage);
			if (kills == 0)
				return;
			Reputation.Change(village, Math.Min(5, 1 + kills / 2));
			foreach (Player player in Main.ActivePlayers) {
				if (!player.dead && village.IsOnLand(player)) {
					player.QuickSpawnItem(player.GetSource_GiftOrReward(), ModContent.ItemType<Denier>(), kills * 2);
					VillageSystem.Announce("Raids.Thanks", kills * 2);
				}
			}
		}

		public static void NoteKill(bool byPlayer) => playerKills += byPlayer ? 1 : 0;

		/// <summary>Where the fighters should go to meet them.</summary>
		public static Rectangle Front(VillageState village)
		{
			int hall = village.Hall.Area.Center.X;
			var walk = new Roads.Walk(village);
			// Nobody can get at one down a hole or under a bridge, so it can wait. One who jumps is still on the road.
			bool IsBelow(NPC npc) => walk.RowAt((int)(npc.Center.X / 16)) is not int row || npc.Bottom.Y / 16 > row + OutOfReach;
			// Of the rest, the one that has got furthest in is the most urgent.
			NPC first = Main.npc.Where(n => n.active && n.ModNPC is Raider).OrderBy(IsBelow).ThenBy(n => Math.Abs(n.Center.X / 16 - hall)).FirstOrDefault();
			int outermost = village.RaidSide < 0 ? village.Buildings.Min(b => b.Area.Left) - 6 : village.Buildings.Max(b => b.Area.Right) + 6;
			int x = Math.Clamp(first != null && !IsLeaving ? (int)(first.Center.X / 16) : outermost, walk.Left + 3, walk.Right - 3);
			int top = village.Buildings.Min(b => b.Area.Top) - 60, bottom = village.Buildings.Max(b => b.GroundY) + 60;
			return new Rectangle(x - 4, top, 9, bottom - top);
		}

		/// <summary>The building nearest to a raider that still has something worth breaking.</summary>
		public static Building Target(VillageState village, NPC npc, Building not = null) =>
			village.Buildings.Where(b => b.IsUsable && b != not).OrderBy(b => Math.Abs(b.Area.Center.X - npc.Center.X / 16)).FirstOrDefault();

		/// <summary>Breaks something within reach, and helps itself to whatever is stored there.</summary>
		public static void Pillage(VillageState village, NPC npc, Building building, bool isLooter)
		{
			if (building.Plan is Storehouse.Plan or "Hall" && Main.rand.NextBool(isLooter ? 1 : 3)) {
				var good = (Good)Main.rand.Next(3);
				int taken = Math.Min(TheftSize, village[good]);
				village[good] -= taken;
				stolen += taken;
			}
			// Stout doors and shutters turn half their blows aside.
			if (village.Knows("Fortification") && Main.rand.NextBool())
				return;
			var middle = new Point((int)(npc.Center.X / 16), (int)(npc.Center.Y / 16));
			var pieces = new List<Point>();
			Blueprint plan = building.Blueprint;
			for (int x = middle.X - WreckReach; x <= middle.X + WreckReach; x++) {
				for (int y = middle.Y - WreckReach; y <= middle.Y + 1; y++) {
					if (building.Area.Contains(x, y) && y < building.GroundY && CanWreck(village, building, plan, x, y))
						pieces.Add(new Point(x, y));
				}
			}
			if (pieces.Count == 0)
				return;
			Point piece = Main.rand.Next(pieces);
			if (Construction.Wreck(piece.X, piece.Y))
				wrecked++;
		}

		private static bool CanWreck(VillageState village, Building building, Blueprint plan, int x, int y)
		{
			Tile tile = Main.tile[x, y];
			if (!tile.HasTile || Main.tileContainer[tile.TileType] || village.IsSupport(x, y))
				return false;
			foreach ((int dx, int dy) in new[] { (0, 0), (-1, 0), (1, 0), (0, -1), (0, 1) }) {
				if (village.IsPlayerPlaced(x + dx, y + dy))
					return false;
			}
			int column = x - building.Position.X, row = y - building.Position.Y;
			return plan.TileAt(column, row) == tile.TileType || plan.Furnishings.Any(f => Blueprint.Covers(f, column, row) && Blueprint.IsFurnished(building, f));
		}

		/// <summary>Breaks down a door in someone's way.</summary>
		public static void BreakDoor(VillageState village, int x, int y)
		{
			if (!village.IsPlayerPlaced(x, y) && Construction.Wreck(x, y))
				wrecked++;
		}

		/// <summary>How many pieces of a building are missing.</summary>
		public static int DamageTo(Building building)
		{
			if (!building.Complete)
				return 0;
			Blueprint plan = building.Blueprint;
			int missing = plan.Furnishings.Count(f => !Blueprint.IsFurnished(building, f));
			for (int row = 0; row < plan.Height; row++) {
				for (int column = 0; column < plan.Width; column++) {
					if (plan.TileAt(column, row) >= 0 && !Main.tile[building.Position.X + column, building.Position.Y + row].HasTile)
						missing++;
				}
			}
			return missing;
		}

#if DEBUG
		public static (int Wrecked, int Stolen, int Size) ForTest => (wrecked, stolen, size);
#endif
	}
}