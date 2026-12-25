using System;
using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Raises and repairs buildings one block at a time. It keeps no progress of its own: each step compares
	/// the world with the blueprint, so work resumes correctly after a reload or if something is knocked down.
	/// </summary>
	public static class Construction
	{
		private enum Outcome { Worked, Blocked, Done }

		private const int TicksPerStep = 24;
		private const int PlanningInterval = 300;
		private const int RepairInterval = 600;
		private const int MaxAttemptsPerStep = 12;
		private const int GiveUpAfter = 100;
		private const int MasonPatience = 1800;
		private const int ClaimGrowth = 15;
		private const int MaxClaimHalfWidth = 380;

		/// <summary>True while the village itself is changing tiles, so its own work is not mistaken for vandalism.</summary>
		public static bool Working { get; private set; }

		private static double clock, planningClock, repairClock;
		private static int blockedSteps, waited;

		public static void Reset()
		{
			clock = planningClock = repairClock = 0;
			blockedSteps = waited = 0;
		}

		/// <summary>Call every tick of daylight. <paramref name="rate"/> is how many ticks of game time have passed.</summary>
		public static void Update(VillageState village, double rate)
		{
			VillagerRecord mason = village.Villagers.Find(v => v.Profession == Profession.Mason);
			if (mason is not { Alive: true })
				return;

			Building site = village.Site;
			if (site == null) {
				planningClock += rate;
				if (planningClock >= PlanningInterval) {
					planningClock = 0;
					TryBreakGround(village);
				}
				repairClock += rate;
				if (repairClock >= RepairInterval) {
					repairClock = 0;
					Repair(village);
				}
				return;
			}

			clock += rate;
			for (int i = 0; clock >= TicksPerStep && i < 10 && !site.Complete; i++) {
				clock -= TicksPerStep;
				if (!IsMasonReady(mason, site))
					continue;

				Outcome outcome = Work(village, site);
				blockedSteps = outcome == Outcome.Blocked ? blockedSteps + 1 : 0;
				if (outcome == Outcome.Worked)
					(VillageSystem.FindNpc(mason.Id)?.ModNPC as Villager)?.ShowWork();
				// Being blocked for long means one piece cannot be placed. Repairs will try again later.
				if (outcome == Outcome.Done || blockedSteps > GiveUpAfter)
					Finish(village, site);
			}
		}

		/// <summary>With a player watching, building waits for the mason to walk over, within reason.</summary>
		private static bool IsMasonReady(VillagerRecord mason, Building site)
		{
			NPC npc = VillageSystem.FindNpc(mason.Id);
			int center = site.Area.Center.X;
			bool near = npc == null || Math.Abs(npc.Center.X / 16 - center) < site.Area.Width / 2 + 10;
			bool watched = false;
			foreach (Player player in Main.ActivePlayers)
				watched |= Math.Abs(player.Center.X / 16 - center) < 100;

			if (near || !watched) {
				waited = 0;
				return true;
			}
			waited += TicksPerStep;
			return waited > MasonPatience;
		}

		private static void TryBreakGround(VillageState village)
		{
			foreach (Blueprint plan in village.UnbuiltPlans) {
				if (village[Good.Wood] < plan.Wood || village[Good.Stone] < plan.Stone)
					return;

				if (PlotFinder.TryFind(village, plan) is Building site) {
					BreakGround(village, site);
					return;
				}

				// Look further out before settling for a different building.
				village.NoRoom = true;
				if (GrowClaim(village))
					return;
			}
		}

		private static void BreakGround(VillageState village, Building site)
		{
			village.NoRoom = false;
			village[Good.Wood] -= site.Blueprint.Wood;
			village[Good.Stone] -= site.Blueprint.Stone;
			village.Buildings.Add(site);
			blockedSteps = waited = 0;
			VillageSystem.Announce("Village.Started", VillageSystem.BuildingName(site.Plan));
		}

		private static void Finish(VillageState village, Building site)
		{
			site.Complete = true;
			blockedSteps = 0;
			VillagerRecord resident = village.Settle(site.Blueprint.Resident, village.Buildings.IndexOf(site));
			GrowClaim(village);
			VillageSystem.Announce("Village.Finished", VillageSystem.BuildingName(site.Plan), resident.Name, VillageSystem.ProfessionName(resident.Profession));
		}

		/// <summary>Extends the village's land, but never past the spawn point. Returns false once it cannot grow.</summary>
		private static bool GrowClaim(VillageState village)
		{
			(int left, int right) = (village.Left, village.Right);
			int center = village.Hall.Area.Center.X;
			int min = center - MaxClaimHalfWidth, max = center + MaxClaimHalfWidth;
			if (center > Main.spawnTileX)
				min = Main.spawnTileX + PlotFinder.SpawnClearance;
			else
				max = Main.spawnTileX - PlotFinder.SpawnClearance;

			// Min and Max against the current edge, so land already claimed is never given up.
			village.Left = Math.Min(left, Math.Max(left - ClaimGrowth, min));
			village.Right = Math.Max(right, Math.Min(right + ClaimGrowth, max));
			return village.Left != left || village.Right != right;
		}

		private static void Repair(VillageState village)
		{
			foreach (Building building in village.Buildings) {
				Working = true;
				try {
					if (Build(village, building, repairing: true) == Outcome.Worked)
						return;
				}
				finally {
					Working = false;
				}
			}
		}

		private static Outcome Work(VillageState village, Building site)
		{
			Working = true;
			try {
				Outcome levelled = Level(village, site);
				return levelled == Outcome.Done ? Build(village, site, repairing: false) : levelled;
			}
			finally {
				Working = false;
			}
		}

		/// <summary>Clears and evens out the ground, one tile per call.</summary>
		private static Outcome Level(VillageState village, Building site)
		{
			var area = site.Area;
			int ground = site.GroundY;
			(ushort top, ushort fill) = Terrain.SoilLike(Main.tile[area.Center.X, ground + 1]);

			for (int x = area.Left - site.Apron; x < area.Right + site.Apron; x++) {
				bool onPlot = x >= area.Left && x < area.Right;
				int slope = Terrain.SlopeAt(area, x);

				// Within the plot itself, the blueprint decides what belongs above the floor.
				for (int y = area.Top - 4; onPlot ? y < area.Top : y < ground - slope; y++) {
					Tile tile = Main.tile[x, y];
					if (tile.HasTile && !Main.tileCut[tile.TileType] && CanRemove(village, x, y)) {
						Remove(village, x, y);
						return Outcome.Worked;
					}
				}

				int fillFrom = ground + (onPlot ? 1 : slope);
				int solid = fillFrom;
				while (solid < fillFrom + 14 && !Terrain.IsGround(Main.tile[x, solid]))
					solid++;
				if (solid == fillFrom)
					continue;

				// Raise a hollow from its floor upward, or bridge one that is too deep to fill.
				int target = solid == fillFrom + 14 ? fillFrom : solid - 1;
				if (Main.tile[x, target].HasTile) {
					if (!CanRemove(village, x, target))
						continue;
					Remove(village, x, target);
				}
				if (WorldGen.PlaceTile(x, target, target == fillFrom ? top : fill, mute: true, forced: true)) {
					Sync(x, target);
					return Outcome.Worked;
				}
			}
			return Outcome.Done;
		}

		/// <summary>Places or clears the next piece of a building: blocks from the floor up, then walls, then furniture.</summary>
		private static Outcome Build(VillageState village, Building building, bool repairing)
		{
			Blueprint plan = building.Blueprint;
			int attempts = 0;

			for (int row = plan.Height - 1; row >= 0; row--) {
				for (int column = 0; column < plan.Width; column++) {
					int x = building.Position.X + column, y = building.Position.Y + row;
					int wanted = plan.TileAt(column, row);
					Tile tile = Main.tile[x, y];

					if (tile.HasTile) {
						if (tile.TileType != wanted && !repairing && Terrain.IsNatural(tile) && CanRemove(village, x, y)) {
							Remove(village, x, y);
							return Outcome.Worked;
						}
						continue;
					}
					if (wanted < 0 || repairing && !Pay(village, wanted == TileID.GrayBrick))
						continue;

					ShooCritters(x, y);
					// Fails while someone is standing in the way, so move on and come back to it.
					WorldGen.PlaceTile(x, y, wanted);
					if (Main.tile[x, y].HasTile) {
						Sync(x, y);
						return Outcome.Worked;
					}
					if (++attempts >= MaxAttemptsPerStep)
						return Outcome.Blocked;
				}
			}

			for (int row = plan.Height - 1; row >= 0; row--) {
				for (int column = 0; column < plan.Width; column++) {
					int x = building.Position.X + column, y = building.Position.Y + row;
					ushort wanted = plan.WallAt(column, row);
					if (wanted == WallID.None || Main.tile[x, y].WallType != WallID.None)
						continue;
					if (repairing && !Pay(village, wanted == WallID.GrayBrick))
						continue;

					WorldGen.PlaceWall(x, y, wanted);
					Sync(x, y);
					return Outcome.Worked;
				}
			}

			foreach (Furnishing f in plan.Furnishings) {
				if (Blueprint.IsFurnished(building, f))
					continue;
				if (Blueprint.Furnish(building, f)) {
					Sync(building.Position.X + f.X, building.Position.Y + f.Y);
					return Outcome.Worked;
				}
				attempts++;
			}
			return attempts > 0 ? Outcome.Blocked : Outcome.Done;
		}

		/// <summary>Lifts small animals out of the way. Digging often turns up worms, and one lying still would leave a hole in the floor.</summary>
		private static void ShooCritters(int x, int y)
		{
			var cell = new Rectangle(x * 16, y * 16, 16, 16);
			foreach (NPC npc in Main.ActiveNPCs) {
				if (NPCID.Sets.CountsAsCritter[npc.type] && npc.Hitbox.Intersects(cell)) {
					npc.position.Y = cell.Top - npc.height - 1;
					npc.netUpdate = true;
				}
			}
		}

		private static bool Pay(VillageState village, bool stone)
		{
			Good good = stone ? Good.Stone : Good.Wood;
			if (village[good] < 1)
				return false;
			village[good]--;
			return true;
		}

		private static bool CanRemove(VillageState village, int x, int y) =>
			Terrain.IsNatural(Main.tile[x, y]) && !village.IsPlayerPlaced(x, y);

		private static void Remove(VillageState village, int x, int y)
		{
			// Fell a tree from its base so that none of it is left floating, and keep the timber.
			if (TileID.Sets.IsATreeTrunk[Main.tile[x, y].TileType]) {
				while (Main.tile[x, y + 1].HasTile && TileID.Sets.IsATreeTrunk[Main.tile[x, y + 1].TileType])
					y++;
				village[Good.Wood] += 5;
			}

			WorldGen.KillTile(x, y, noItem: true);
			if (Main.tile[x, y].HasTile) {
				Main.tile[x, y].ClearTile();
				WorldGen.SquareTileFrame(x, y);
			}
			Sync(x, y);
		}

		private static void Sync(int x, int y)
		{
			if (Main.netMode == NetmodeID.Server)
				NetMessage.SendTileSquare(-1, x - 2, y - 2, 5, 5);
		}
	}
}
