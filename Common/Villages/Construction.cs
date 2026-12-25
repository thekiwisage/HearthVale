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
		private const int MaxClaimHalfWidth = 500;

		/// <summary>True while the village itself is changing tiles, so its own work is not mistaken for vandalism.</summary>
		public static bool Working { get; private set; }

		private const int TicksPerDecoration = 60;
		private const int DecorationInterval = 1800;
		/// <summary>Hollows beside a building deeper than this are left for a bridge.</summary>
		private const int MaxApronFill = 3;

		private static double clock, planningClock, repairClock, decorClock;
		private static int blockedSteps, waited;
		private static bool roadsNeeded = true;

		public static void Reset()
		{
			clock = planningClock = repairClock = decorClock = 0;
			blockedSteps = waited = 0;
			roadsNeeded = true;
		}

		/// <summary>Call every tick of daylight. <paramref name="rate"/> is how many ticks of game time have passed.</summary>
		public static void Update(VillageState village, double rate)
		{
			VillagerRecord mason = village.Villagers.Find(v => v.Profession == Profession.Mason);
			if (mason is not { Alive: true })
				return;

			Building site = village.Site;
			if (site == null) {
				// Make sure people can get about before building anything else.
				if (roadsNeeded) {
					clock += rate;
					for (int i = 0; clock >= TicksPerStep && i < 10 && roadsNeeded; i++) {
						clock -= TicksPerStep;
						roadsNeeded = Roads.Grade(village);
					}
					if (!roadsNeeded)
						Obstructions.CheckRoad(village);
					return;
				}
				planningClock += rate;
				if (planningClock >= PlanningInterval) {
					planningClock = 0;
					TryBreakGround(village);
				}
				decorClock += rate;
				if (decorClock >= TicksPerDecoration)
					decorClock = Decor.Step(village) ? 0 : TicksPerDecoration - DecorationInterval;
				repairClock += rate;
				if (repairClock >= RepairInterval) {
					repairClock = 0;
					roadsNeeded = true;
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
			while (village.NextToGrow is Building building) {
				Blueprint plan = village.NextPlan;
				if (village[Good.Wood] < plan.Wood || village[Good.Stone] < plan.Stone)
					return;
				if (TryEnlarge(village, building, plan))
					return;
				building.CannotGrow = true;
				int added = plan.Floor - building.Blueprint.Floor;
				var needed = new Rectangle(building.Area.X, building.Area.Y - added - 1, plan.Width, plan.Height + 1);
				Obstructions.Report(village, "Build", VillageSystem.BuildingName(plan.Key), needed);
			}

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

		/// <summary>Starts adding a storey or a cellar, if nothing is in the way above or below.</summary>
		private static bool TryEnlarge(VillageState village, Building building, Blueprint plan)
		{
			int added = plan.Floor - building.Blueprint.Floor;
			for (int x = building.Area.Left; x < building.Area.Right; x++) {
				for (int y = building.Area.Top - added - 1; added > 0 && y < building.Area.Top; y++) {
					if (Main.tile[x, y].HasTile && !CanRemove(village, x, y) || village.IsPlayerPlaced(x, y))
						return false;
				}
				for (int row = building.Blueprint.Height; row + added < plan.Height; row++) {
					int y = building.Position.Y + row;
					Tile tile = Main.tile[x, y];
					if (plan.IsEarth(x - building.Area.Left, row + added))
						continue;
					if (tile.LiquidAmount > 0 || tile.HasTile && !CanExcavate(village, x, y) || village.IsPlayerPlaced(x, y) || village.QuarryAt(new Vector2(x * 16 + 8, y * 16)) != null)
						return false;
				}
			}
			village[Good.Wood] -= plan.Wood;
			village[Good.Stone] -= plan.Stone;
			building.Level++;
			building.Position.Y -= added;
			building.Complete = false;
			blockedSteps = waited = 0;
			VillageSystem.Announce(added > 0 ? "Village.Enlarging" : "Village.Excavating", VillageSystem.BuildingName(building.Plan));
			return true;
		}

		private static void BreakGround(VillageState village, Building site)
		{
			village.NoRoom = false;
			village[Good.Wood] -= site.Blueprint.Wood;
			village[Good.Stone] -= site.Blueprint.Stone;
			village.Buildings.Add(site);
			Decor.Clear(village, site);
			blockedSteps = waited = 0;
			VillageSystem.Announce("Village.Started", VillageSystem.BuildingName(site.Plan));
		}

		private static void Finish(VillageState village, Building site)
		{
			site.Complete = true;
			roadsNeeded = true;
			blockedSteps = 0;
			GrowClaim(village);
			if (site.Blueprint.Resident is not Profession profession) {
				VillageSystem.Announce("Village.FinishedEmpty", VillageSystem.BuildingName(site.Blueprint.Key));
				return;
			}
			VillagerRecord resident = village.Settle(profession, village.Buildings.IndexOf(site));
			// Set land aside for digging before other buildings take it.
			if (profession == Profession.Quarrier && Quarry.TryFind(village, site.Area.Center.X, resident.Id) is Quarry quarry)
				village.Quarries.Add(quarry);
			VillageSystem.Announce("Village.Finished", VillageSystem.BuildingName(site.Blueprint.Key), resident.Name, VillageSystem.ProfessionName(resident.Profession));
		}

		/// <summary>Extends the village's land, but never past the spawn point. Returns false once it cannot grow.</summary>
		public static bool GrowClaim(VillageState village)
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
				Outcome levelled = site.Before == null ? Level(village, site) : Outcome.Done;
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
			(ushort top, ushort fill) = Terrain.SoilAt(area.Center.X, ground + 1);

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
				if (solid == fillFrom || !onPlot && solid - fillFrom > MaxApronFill)
					continue;

				// Raise a hollow from its floor upward, or bridge one that is too deep to fill.
				int target = solid == fillFrom + 14 ? fillFrom : solid - 1;
				if (Main.tile[x, target].HasTile) {
					if (!CanRemove(village, x, target))
						continue;
					Remove(village, x, target);
				}
				if (PlaceSoil(x, target, target == fillFrom ? top : fill, fill))
					return Outcome.Worked;
			}
			return Outcome.Done;
		}

		/// <summary>Places or clears the next piece of a building: blocks from the floor up, then walls, then furniture.</summary>
		private static Outcome Build(VillageState village, Building building, bool repairing)
		{
			Blueprint plan = building.Blueprint, before = building.Before;
			int attempts = 0, added = before == null ? 0 : plan.Floor - before.Floor;

			for (int row = plan.Height - 1; row >= 0; row--) {
				for (int column = 0; column < plan.Width; column++) {
					int x = building.Position.X + column, y = building.Position.Y + row;
					int wanted = plan.TileAt(column, row);
					Tile tile = Main.tile[x, y];
					if (plan.IsEarth(column, row))
						continue;

					if (tile.HasTile) {
						bool isOldRoof = before != null && row >= added && row - added < before.Height && before.TileAt(column, row - added) == tile.TileType && !village.IsPlayerPlaced(x, y);
						if (tile.TileType != wanted && !repairing && (isOldRoof || CanRemove(village, x, y) || row > plan.Floor && CanExcavate(village, x, y))) {
							Remove(village, x, y);
							return Outcome.Worked;
						}
						if (tile.TileType == wanted)
							Square(x, y);
						else if (wanted >= 0 && !repairing)
							Obstructions.Report(village, "Build", VillageSystem.BuildingName(plan.Key), new Rectangle(x, y, 1, 1));
						continue;
					}
					if (wanted < 0 || repairing && !Pay(village, wanted == TileID.GrayBrick))
						continue;

					ShooCritters(x, y);
					// Fails while someone is standing in the way, so move on and come back to it.
					WorldGen.PlaceTile(x, y, wanted);
					if (Main.tile[x, y].HasTile) {
						Square(x, y);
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
					ushort wall = Main.tile[x, y].WallType;
					// Bare earth behind a cellar is covered over too.
					bool isFree = wall is WallID.None or WallID.WoodenFence || row > plan.Floor && wall != wanted && !village.IsPlayerPlaced(x, y);
					if (wanted == WallID.None || !isFree)
						continue;
					if (repairing && !Pay(village, wanted == WallID.GrayBrick))
						continue;

					Main.tile[x, y].WallType = WallID.None;
					WorldGen.PlaceWall(x, y, wanted);
					Sync(x, y);
					return Outcome.Worked;
				}
			}

			foreach (Furnishing f in plan.Furnishings) {
				if (Blueprint.IsFurnished(building, f))
					continue;
				ShooCritters(building.Position.X + f.X, building.Position.Y + f.Y);
				if (Blueprint.Furnish(building, f)) {
					Sync(building.Position.X + f.X, building.Position.Y + f.Y);
					return Outcome.Worked;
				}
				attempts++;
				if (!repairing)
					Obstructions.Report(village, "Build", VillageSystem.BuildingName(plan.Key), new Rectangle(building.Position.X + f.X - 1, building.Position.Y + f.Y - 1, 3, 3));
			}
			return attempts > 0 ? Outcome.Blocked : Outcome.Done;
		}

		/// <summary>A block can inherit the slope of the ground it replaced, and doors will not hang from a sloped one.</summary>
		public static void Square(int x, int y)
		{
			Tile tile = Main.tile[x, y];
			if (tile.Slope != SlopeType.Solid || tile.IsHalfBlock)
				SetSlope(x, y, SlopeType.Solid);
		}

		/// <summary>Hammers a block or platform into shape. Sloped platforms make stairs.</summary>
		public static void SetSlope(int x, int y, SlopeType slope)
		{
			Tile tile = Main.tile[x, y];
			tile.IsHalfBlock = false;
			tile.Slope = slope;
			WorldGen.SquareTileFrame(x, y);
			Sync(x, y);
		}

		/// <summary>Places a platform, torch, beam or the like, clearing any flowers in the way. Returns whether it is there afterwards.</summary>
		public static bool PlaceFitting(int x, int y, ushort type)
		{
			Tile tile = Main.tile[x, y];
			Working = true;
			try {
				if (tile.HasTile && Main.tileCut[tile.TileType])
					WorldGen.KillTile(x, y, noItem: true);
				if (!tile.HasTile) {
					WorldGen.PlaceTile(x, y, type, mute: true);
					Square(x, y);
				}
			}
			finally {
				Working = false;
			}
			Sync(x, y);
			return tile.HasTile && tile.TileType == type;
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

		private static bool CanExcavate(VillageState village, int x, int y) =>
			CanRemove(village, x, y) || Ores.ItemFor(Main.tile[x, y].TileType) != 0 && !village.IsPlayerPlaced(x, y);

		/// <summary>Digs out one block without leaving an item behind.</summary>
		public static void Dig(VillageState village, int x, int y)
		{
			Working = true;
			try {
				Remove(village, x, y);
			}
			finally {
				Working = false;
			}
		}

		/// <summary>Lays one block of ground, in keeping with the soil beneath.</summary>
		public static bool PlaceSoil(int x, int y, bool isTop)
		{
			(ushort top, ushort fill) = Terrain.SoilAt(x, y + 1);
			return PlaceSoil(x, y, isTop ? top : fill, fill);
		}

		// The game refuses to place grass where there is no soil yet, so lay the soil and then turn it.
		private static bool PlaceSoil(int x, int y, ushort type, ushort fill)
		{
			if (!WorldGen.PlaceTile(x, y, fill, mute: true, forced: true))
				return false;
			Main.tile[x, y].TileType = type;
			Main.tile[x, y].LiquidAmount = 0;
			Square(x, y);
			WorldGen.SquareTileFrame(x, y);
			Sync(x, y);
			return true;
		}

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

		public static void Sync(int x, int y)
		{
			if (Main.netMode == NetmodeID.Server)
				NetMessage.SendTileSquare(-1, x - 2, y - 2, 5, 5);
		}
	}
}
