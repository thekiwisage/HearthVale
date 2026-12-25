#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HearthVale.Common.Villages;
using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale
{
	/// <summary>Checks how raids begin and end, and what raiders do about people and places they cannot get at.</summary>
	internal static class RaidTests
	{
		// Half the width of the stage in the sky, and how much air it needs.
		private const int Wing = 34;
		private const int Headroom = 14;
		private const int CellHeight = 9;
		private const int FarEnough = 3 * 16;

		public static void Run(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			if (FindStage(village) is not Point stage) {
				check("there is room in the sky to try raiders out", false);
				return;
			}
			Player player = Main.player[0];
			var before = (village.NextRaid, village.RaidsFought, village.RaidSide, village.IsBanditRaid, village.IsRaidTonight, village.HasWarned, village.LastVictory, village.LastDefeat, village.NeedsRepair);
			var clock = (Main.dayTime, Main.time);
			var stand = (player.active, player.dead, player.position);
			Dictionary<int, int> skills = village.Villagers.ToDictionary(v => v.Id, v => v.Practice);
			Clear();
			player.active = false;
			try {
				CheckCourse(village, stage, -1, leavesOne: true, check);
				CheckCourse(village, stage, 1, leavesOne: false, check);
				CheckHaste(village, check);
				CheckLookout(report, village, check);
				CheckLedge(report, village, stage, check);
				CheckSlope(village, stage, check);
				CheckHover(report, village, stage, player, check);
				CheckHole(report, village, stage, player, check);
				CheckFront(report, village, check);
			}
			finally {
				Clear();
				Strike(stage);
				(village.NextRaid, village.RaidsFought, village.RaidSide, village.IsBanditRaid, village.IsRaidTonight, village.HasWarned, village.LastVictory, village.LastDefeat, village.NeedsRepair) = before;
				(Main.dayTime, Main.time) = clock;
				(player.active, player.dead, player.position) = stand;
				foreach (VillagerRecord record in village.Villagers)
					record.Practice = skills[record.Id];
			}
		}

		/// <summary>From the call to arms to the morning, with nobody moving a step.</summary>
		private static void CheckCourse(VillageState village, Point stage, int side, bool leavesOne, Action<string, bool> check)
		{
			int hall = village.Hall.Area.Center.X, wait = 0;
			bool isOn = Begin(village, side), isMet = true;
			for (; wait < 2000 && !Raiders().Any(); wait++) {
				isMet &= Math.Sign(Raids.Front(village).Center.X - hall) == side;
				Raids.Update(village);
			}
			check($"the fighters get a moment's notice ({wait} ticks)", isOn && isMet && wait is > 400 and < 520);

			for (int i = 0; i < 2000; i++)
				Raids.Update(village);
			Lay(stage.X, stage.Y);
			Raids.BreakDoor(village, stage.X, stage.Y);
			int came = Raiders().Count, broken = Raids.ForTest.Wrecked;
			if (leavesOne) {
				foreach (NPC npc in Raiders().Skip(1))
					npc.active = false;
			}
			(village.LastVictory, village.LastDefeat) = (-1, -1);
			Main.dayTime = true;
			Raids.Update(village);
			foreach (NPC npc in Raiders())
				npc.active = false;
			Raids.Update(village);
			bool isOver = !Raids.IsOn && came >= 3 && broken == 1;
			if (leavesOne)
				check($"a straggler at dawn is no defeat ({came} came, {broken} broken)", isOver && village.LastVictory == village.Day && village.LastDefeat == -1);
			else
				check($"a whole band still there at dawn is one ({came} came, {broken} broken)", isOver && village.LastDefeat == village.Day && village.LastVictory == -1);
			Clear();
		}

		/// <summary>Morning before anyone has come, morning in the middle of a raid, and a night that is nearly over.</summary>
		private static void CheckHaste(VillageState village, Action<string, bool> check)
		{
			bool isOn = Begin(village, 1);
			for (int i = 0; i < 100; i++)
				Raids.Update(village);
			int fought = village.RaidsFought;
			(village.LastVictory, village.LastDefeat) = (-1, -1);
			Main.dayTime = true;
			Raids.Update(village);
			check("a raid that dawn cuts short is neither won nor lost", isOn && !Raids.IsOn && village.RaidsFought == fought && village.LastVictory == -1 && village.LastDefeat == -1 && village.NextRaid > village.Day);

			isOn = Begin(village, 1);
			village.NextRaid = village.Day;
			village.NeedsRepair = false;
			Raids.NewDay(village);
			check("no other raid is planned while one is on", isOn && !village.IsRaidTonight);

			Raids.Reset();
			village.IsRaidTonight = true;
			(Main.dayTime, Main.time) = (false, 31000);
			Raids.Update(village);
			check("no raid begins just before dawn", !Raids.IsOn);
			Clear();
		}

		/// <summary>Someone in the watchtower when the call to arms comes is on top long before the raiders are, and has to wait for them.</summary>
		private static void CheckLookout(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			VillageSystem.SpawnMissingVillagers();
			List<NPC> guards = Main.npc.Where(n => n.active && n.ModNPC is Guard { VillagerId: >= 0 }).ToList();
			if (village.Buildings.Find(b => b.Plan == "Watchtower" && b.Complete) is not Building tower || Raids.DamageTo(tower) > 0 || guards.Count < 2) {
				report.AppendLine("INFO no sound watchtower to wait on, or nobody to spare for it");
				return;
			}
			List<(Vector2 Bottom, int Life)> places = guards.Select(g => (g.Bottom, g.life)).ToList();
			void Rest()
			{
				foreach (NPC guard in guards) {
					((Villager)guard.ModNPC).LeaveCourseForTest();
					((Villager)guard.ModNPC).ForgetPlansForTest();
					guard.velocity = Vector2.Zero;
				}
			}
			void Step()
			{
				foreach (NPC guard in guards)
					guard.UpdateNPC(guard.whoAmI);
			}
			// Once with no raid on, so that whoever has had a turn may go again.
			Main.dayTime = false;
			Rest();
			Step();
			Rest();
			for (int i = 0; i < guards.Count; i++)
				guards[i].Bottom = new Vector2((i == 0 ? tower.Area.Center.X : tower.Area.Right + i) * 16 + 8, tower.GroundY * 16);

			bool isOn = Begin(village, 1);
			int wait = 0, up = -1;
			for (; wait < 1000 && !Raiders().Any(); wait++) {
				Raids.Update(village);
				Step();
				if (up < 0 && guards.Any(g => ((Villager)g.ModNPC).IsOnTower))
					up = wait;
			}
			// Time to notice them.
			for (int i = 0; i < 10; i++)
				Step();
			check($"the lookout is still up when the raiders come (up after {up} ticks, they came after {wait})", isOn && up >= 0 && guards.Any(g => ((Villager)g.ModNPC).IsOnTower));

			Rest();
			for (int i = 0; i < guards.Count; i++)
				(guards[i].Bottom, guards[i].life) = places[i];
			Clear();
		}

		/// <summary>An archer below a step, and someone in plain sight whom it cannot hit: the arrows strike the edge of the step.</summary>
		private static void CheckLedge(StringBuilder report, VillageState village, Point stage, Action<string, bool> check)
		{
			VillageSystem.SpawnMissingVillagers();
			NPC guard = village.Villagers.Where(v => v.Profession == Profession.Guard).Select(v => VillageSystem.FindNpc(v.Id)).FirstOrDefault(n => n != null);
			if (guard == null || !Begin(village, 1)) {
				check("a guard and a raid to try a ledge with", false);
				return;
			}
			(Vector2 position, int life) = (guard.position, guard.life);
			for (int i = -Wing; i <= Wing; i++)
				Lay(stage.X + i, i < 0 ? stage.Y : stage.Y + 1);
			((Villager)guard.ModNPC).LeaveCourseForTest();
			guard.velocity = Vector2.Zero;
			guard.Bottom = new Vector2((stage.X - 20) * 16 + 8, stage.Y * 16);
			NPC archer = Place<GoblinBowman>(stage.X * 16 + 9, stage.Y + 1);
			Vector2 start = archer.Center;

			int ticks = 0;
			for (; ticks < 1500 && archer.active && archer.Distance(start) <= FarEnough; ticks++) {
				// The guard only stands there. One who shot back or walked off would end it without the archer having to.
				guard.life = guard.lifeMax;
				archer.UpdateNPC(archer.whoAmI);
				foreach (Projectile p in Main.ActiveProjectiles)
					p.Update(p.whoAmI);
			}
			report.AppendLine($"INFO ledge: {ticks} ticks, archer {archer.life}/{archer.lifeMax} at {archer.Center / 16}, guard at {guard.Center / 16}");
			// At once would mean that it never saw the guard.
			check($"an archer below a ledge does not stand there all night ({ticks} ticks)", archer.active && archer.life == archer.lifeMax && ticks is > 300 and < 900);

			guard.velocity = Vector2.Zero;
			(guard.position, guard.life) = (position, life);
			Clear();
			Strike(stage);
		}

		/// <summary>A sloped block beside the head of someone whose course ends there. The game takes it for the ground, and would lift them onto it.</summary>
		private static void CheckSlope(VillageState village, Point stage, Action<string, bool> check)
		{
			NPC guard = village.Villagers.Where(v => v.Profession == Profession.Guard).Select(v => VillageSystem.FindNpc(v.Id)).FirstOrDefault(n => n != null);
			if (guard == null) {
				check("a guard to try a slope with", false);
				return;
			}
			Vector2 position = guard.position;
			float most = 0;
			foreach (int side in new[] { -1, 1 }) {
				foreach (SlopeType slope in new[] { SlopeType.SlopeDownLeft, SlopeType.SlopeDownRight }) {
					for (int i = -Wing; i <= Wing; i++)
						Lay(stage.X + i, stage.Y);
					Lay(stage.X + side, stage.Y - 3);
					Tile ledge = Main.tile[stage.X + side, stage.Y - 3];
					ledge.Slope = slope;
					((Villager)guard.ModNPC).LeaveCourseForTest();
					(guard.velocity, guard.noTileCollide) = (Vector2.Zero, true);
					guard.Bottom = new Vector2(stage.X * 16 + 8, stage.Y * 16);
					guard.UpdateNPC(guard.whoAmI);
					most = Math.Max(most, Math.Abs(guard.Bottom.Y - stage.Y * 16));
					Strike(stage);
				}
			}
			check($"a sloped ledge beside the head lifts nobody ({most:0} pixels)", most < 8);
			(guard.position, guard.velocity) = (position, Vector2.Zero);
		}

		private static void CheckHover(StringBuilder report, VillageState village, Point stage, Player player, Action<string, bool> check)
		{
			bool isOn = Begin(village, 1);
			for (int i = -Wing; i <= Wing; i++)
				Lay(stage.X + i, stage.Y);
			(player.active, player.dead) = (true, false);
			player.velocity = Vector2.Zero;
			player.Bottom = new Vector2(stage.X * 16 + 8, (stage.Y - 4) * 16);
			NPC raider = Place<GoblinRaider>(stage.X * 16 + 12, stage.Y);
			Vector2 start = raider.Center;

			int ticks = 0;
			for (; ticks < 900 && raider.active && raider.Distance(start) <= FarEnough; ticks++)
				raider.UpdateNPC(raider.whoAmI);
			report.AppendLine($"INFO hover: {ticks} ticks, raider at {raider.Center / 16}, player at {player.Center / 16}");
			// At once would mean that it never went for them.
			check($"a raider leaves someone it cannot reach ({ticks} ticks)", isOn && raider.active && ticks is > 300 and < 900);

			player.active = false;
			Clear();
			Strike(stage);
		}

		private static void CheckHole(StringBuilder report, VillageState village, Point stage, Player player, Action<string, bool> check)
		{
			bool isOn = Begin(village, 1);
			// With a lid, since things fall more slowly this high up.
			for (int i = -3; i <= 3; i++) {
				Lay(stage.X + i, stage.Y);
				Lay(stage.X + i, stage.Y - CellHeight - 1);
			}
			for (int y = stage.Y - CellHeight; y < stage.Y; y++) {
				Lay(stage.X - 3, y);
				Lay(stage.X + 3, y);
			}
			// The dead can watch, but nobody fights them.
			(player.active, player.dead) = (true, true);
			player.Bottom = new Vector2((stage.X + 10) * 16, stage.Y * 16);
			NPC raider = Place<GoblinRaider>(stage.X * 16 + 8, stage.Y);
			for (int i = 0; i < 5500; i++) {
				if (raider.active)
					raider.UpdateNPC(raider.whoAmI);
			}
			bool stayed = raider.active;
			report.AppendLine($"INFO hole: raider {(stayed ? "there" : "gone")} at {raider.Center / 16}");
			check("a raider down a hole does not vanish in plain sight", isOn && stayed);
			player.active = false;
			for (int i = 0; i < 5 && raider.active; i++)
				raider.UpdateNPC(raider.whoAmI);
			check("a raider down a hole gives up once nobody is looking", isOn && stayed && !raider.active);
			Clear();
			Strike(stage);
		}

		private static void CheckFront(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			bool isOn = Begin(village, 1);
			var walk = new Roads.Walk(village);
			int hall = village.Hall.Area.Center.X, x = walk.Right - 5;
			Place<GoblinRaider>(hall * 16 + 8, village.Hall.GroundY + 25);
			int alone = Raids.Front(village).Center.X;
			Place<GoblinRaider>(x * 16 + 8, walk.RowAt(x) ?? village.Hall.GroundY);
			int front = Raids.Front(village).Center.X;
			report.AppendLine($"INFO front: hall {hall}, road to {walk.Right}, front {alone} and then {front}");
			check("the fighters still go for a lone raider down a hole", isOn && Math.Abs(alone - hall) <= 4);
			check("the fighters go for raiders on the road first", isOn && Math.Abs(front - x) <= 4);
			Clear();
		}

		/// <summary>Has a raid called without waiting for a night of its own. Returns false if something stands in the way.</summary>
		private static bool Begin(VillageState village, int side)
		{
			Raids.Reset();
			(village.IsRaidTonight, village.RaidSide) = (true, side);
			Main.dayTime = false;
			Main.time = 6000;
			Raids.Update(village);
			return Raids.IsOn;
		}

		private static List<NPC> Raiders() => Main.npc.Where(n => n.active && n.ModNPC is Raider).ToList();

		private static NPC Place<T>(int x, int floor) where T : Raider
		{
			NPC npc = NPC.NewNPCDirect(new EntitySource_WorldEvent(), new Vector2(x, floor * 16), ModContent.NPCType<T>());
			npc.velocity = Vector2.Zero;
			npc.Bottom = new Vector2(x, floor * 16);
			return npc;
		}

		private static void Clear()
		{
			foreach (NPC npc in Raiders())
				npc.active = false;
			foreach (Projectile p in Main.ActiveProjectiles)
				p.active = false;
			Raids.Reset();
		}

		/// <summary>Empty sky away from any building, so that raiders have somewhere to walk to. Gives the floor's middle.</summary>
		private static Point? FindStage(VillageState village)
		{
			int hall = village.Hall.Area.Center.X, x = hall;
			bool IsClear(int column) => village.Buildings.All(b => column < b.Area.Left - 5 || column > b.Area.Right + 5);
			for (int away = 0; !IsClear(x); away++)
				x = away % 2 == 0 ? hall + away / 2 : hall - away / 2;
			for (int floor = village.Buildings.Min(b => b.Area.Top) - 20; floor > 100; floor -= 5) {
				var stage = new Point(x, floor);
				if (Air(stage).All(p => !Main.tile[p.X, p.Y].HasTile && Main.tile[p.X, p.Y].WallType == WallID.None && Main.tile[p.X, p.Y].LiquidAmount == 0))
					return stage;
			}
			return null;
		}

		private static IEnumerable<Point> Air(Point stage)
		{
			for (int x = stage.X - Wing - 2; x <= stage.X + Wing + 2; x++) {
				for (int y = stage.Y - Headroom; y <= stage.Y + 3; y++)
					yield return new Point(x, y);
			}
		}

		// Set directly, so that nothing takes it for building or breaking.
		private static void Lay(int x, int y)
		{
			Tile tile = Main.tile[x, y];
			tile.HasTile = true;
			tile.TileType = TileID.Stone;
		}

		private static void Strike(Point stage)
		{
			foreach (Point p in Air(stage))
				Main.tile[p.X, p.Y].ClearEverything();
		}
	}
}
#endif
