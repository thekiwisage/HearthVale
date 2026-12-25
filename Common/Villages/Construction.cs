using System;
using System.Collections.Generic;
using System.Linq;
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
		private static bool isDecorating;
		private static double decorWait;
		/// <summary>The day on which there turned out to be no room for anything still wanted.</summary>
		private static int gaveUpOn = -1;
		private const double MostDecorWait = 10000;

		// Work on roads and decorations happens within this many tiles of the mason, if anyone is there to see it.
		private const int MasonReach = 12;
		private const int WatchedFrom = 100;
		private const int PatiencePerPiece = 180;
		// Long enough to walk from one end of a large village to the other.
		private const int RoadPatience = 4500;

		private static bool isSupervised;
		private static float masonX;
		private static int roadWaited;
		private static Point? held, last;

		/// <summary>Where along the roads the mason is wanted, or null if there is nothing to do there.</summary>
		public static Point? WorkSpot { get; private set; }

		/// <summary>True once something has had to wait for the mason. Whoever goes through the work column by column resets it.</summary>
		public static bool TookHold { get; set; }

		/// <summary>Call before changing anything along the road. Returns true if it has to wait until the mason gets there.</summary>
		public static bool IsHeld(int x, int y)
		{
			if (!isSupervised)
				return false;
			bool isNear = Math.Abs(x - masonX) <= MasonReach;
			if (isNear || roadWaited > RoadPatience || !IsWatched(x)) {
				last = new Point(x, y);
				return false;
			}
			TookHold = true;
			if (held is not Point other || Math.Abs(x - masonX) < Math.Abs(other.X - masonX))
				held = new Point(x, y);
			return true;
		}

		private static bool IsWatched(int x)
		{
			foreach (Player player in Main.ActivePlayers) {
				if (Math.Abs(player.Center.X / 16 - x) < WatchedFrom)
					return true;
			}
			return false;
		}

		/// <summary>Does a piece of work along the roads, nearest the mason first, and calls them over if it is out of reach.</summary>
		/// <param name="isErrand">True if they have something better to do than come over.</param>
		/// <returns>Whether there is more to do.</returns>
		private static bool Supervise(VillageState village, VillagerRecord mason, Func<VillageState, bool> work, int ticks, bool isErrand = false)
		{
			NPC npc = VillageSystem.FindNpc(mason.Id);
			masonX = npc?.Center.X / 16 ?? 0;
			held = last = null;
			isSupervised = npc != null;
			bool worked;
			try {
				worked = work(village);
			}
			finally {
				isSupervised = false;
			}

			if (worked && last is Point at && Math.Abs(at.X - masonX) <= MasonReach) {
				roadWaited = 0;
				(npc?.ModNPC as Villager)?.ShowWork();
			}
			else if (worked) {
				// Someone who cannot get there does not hold things up for ever.
				roadWaited = Math.Max(0, roadWaited - PatiencePerPiece);
			}
			else if (held != null && !isErrand) {
				roadWaited += ticks;
			}
			if (isErrand)
				return worked;
			// Work done out of sight is no reason to walk over there.
			bool isMore = worked || held != null;
			WorkSpot = !isMore ? null : last is Point here && Math.Abs(here.X - masonX) <= MasonReach ? last : held;
			return isMore;
		}

		/// <summary>Has the village search for land again today, now that the player has cleared something away.</summary>
		public static void LookAgain()
		{
			gaveUpOn = -1;
			lookAgainIn = 0;
			Quarry.LookAgain();
		}

		// How many more times to plan before searching again. It starts over whenever the player clears something else.
		private static int lookAgainIn;

		/// <summary>The same, but only once the player seems to be done, since searching all the land takes a moment.</summary>
		public static void LookAgainSoon() => lookAgainIn = 2;

		public static void Reset()
		{
			clock = planningClock = repairClock = decorClock = tendClock = mendPause = 0;
			tending = null;
			tries = 0;
			passedOver.Clear();
			isLookedOver = false;
			blockedSteps = waited = roadWaited = 0;
			roadsNeeded = true;
			isDecorating = false;
			decorWait = 0;
			LookAgain();
			WorkSpot = null;
		}

		/// <summary>Call every tick of daylight. <paramref name="rate"/> is how many ticks of game time have passed.</summary>
		public static void Update(VillageState village, double rate)
		{
			VillagerRecord mason = village.Villagers.Find(v => v.Profession == Profession.Mason);
			if (mason is not { Alive: true })
				return;

			rate *= Wellbeing.Pace(mason) * (village.Knows("Masonry") ? 1.25 : 1) * (village.Knows("GreatWorks") ? 1.5 : 1);
			if (TendBuildings(village, mason, rate))
				return;

			Building site = village.Site;
			// Make sure people can get about, and reach a new site, before building anything.
			if (roadsNeeded) {
				clock += rate;
				for (int i = 0; clock >= TicksPerStep && i < 10 && roadsNeeded; i++) {
					clock -= TicksPerStep;
					roadsNeeded = Supervise(village, mason, Roads.Grade, TicksPerStep);
				}
				if (!roadsNeeded)
					Obstructions.CheckRoad(village);
				return;
			}

			// While there is something to build, the mason only sees to what is close by.
			decorClock += rate;
			if (decorClock >= TicksPerDecoration) {
				isDecorating = Supervise(village, mason, Decor.Step, TicksPerDecoration, isErrand: site != null);
				decorClock = isDecorating ? 0 : TicksPerDecoration - DecorationInterval;
			}

			if (site == null) {
				decorWait = isDecorating ? decorWait + rate : 0;
				planningClock += rate;
				if (planningClock >= PlanningInterval) {
					planningClock = 0;
					// Finish one thing before starting the next, within reason.
					if (!isDecorating || decorWait > MostDecorWait)
						TryBreakGround(village);
				}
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

		private const int TicksPerMend = 30;
		private const int TicksPerRework = 12;
		private const int MendAgainAfter = 3000;
		private const int MostTries = 4;

		private static Building tending;
		private static double tendClock, mendPause;
		private static int tries;
		// Damaged buildings that nothing more could be done for just now.
		private static readonly HashSet<Building> passedOver = new();
		// Whether the buildings have been compared with their age since the world was loaded. In a save from before furniture
		// changed with the age, some of it is still in the old style although the mason was done.
		private static bool isLookedOver;

		/// <summary>Puts right what raiders broke, or reworks the buildings for a new age, one building at a time. Returns true while that keeps the mason busy.</summary>
		private static bool TendBuildings(VillageState village, VillagerRecord mason, double rate)
		{
			if (Raids.IsOn)
				return true;
			if (mendPause > 0)
				mendPause -= rate;
			bool isMending = village.NeedsRepair && mendPause <= 0, isReworking = !village.NeedsRepair && village.Age > 0 && (village.Styled < village.Age || !isLookedOver) && village.Site == null;
			if (!isMending && !isReworking) {
				tending = null;
				return false;
			}

			tendClock = Math.Min(tendClock + rate, TicksPerMend * 10);
			int step = isMending ? TicksPerMend : TicksPerRework;
			while (tendClock >= step) {
				tendClock -= step;
				int here = (int)((VillageSystem.FindNpc(mason.Id)?.Center.X ?? village.Hall.Area.Center.X * 16) / 16);
				tending ??= village.Buildings.Where(b => isMending ? !passedOver.Contains(b) && Raids.DamageTo(b) > 0 : NextToRework(village, b) != null || NextToRefurnish(village, b) != null).OrderBy(b => Math.Abs(b.Area.Center.X - here)).FirstOrDefault();
				if (tending == null) {
					// Bring in more goods before another try, and in the end live with what cannot be mended.
					if (isMending && passedOver.Count > 0 && ++tries < MostTries) {
						passedOver.Clear();
						mendPause = MendAgainAfter;
						WorkSpot = null;
					}
					else
						FinishTending(village, isMending);
					return false;
				}
				WorkSpot = new Point(tending.Area.Center.X, tending.GroundY - 1);
				if (!IsMasonReady(mason, tending))
					return true;
				if (isMending ? Mend(village, tending) : Rework(village, tending)) {
					(VillageSystem.FindNpc(mason.Id)?.ModNPC as Villager)?.ShowWork();
					continue;
				}
				WorkSpot = null;
				// Short of goods, or something is in the way. See to the others in the meantime.
				if (isMending && Raids.DamageTo(tending) > 0)
					passedOver.Add(tending);
				tending = null;
			}
			return true;
		}

		private static void FinishTending(VillageState village, bool isMending)
		{
			tending = null;
			WorkSpot = null;
			tries = 0;
			mendPause = 0;
			passedOver.Clear();
			roadsNeeded = true;
			if (isMending) {
				village.NeedsRepair = false;
				VillageSystem.Announce("Raids.Repaired");
				return;
			}
			isLookedOver = true;
			// Only touched up after loading, which is no news.
			if (village.Styled >= village.Age)
				return;
			village.Styled = village.Age;
			VillageSystem.Announce("Ages.Reworked", Ages.Name(village.Age));
		}

		private static bool Mend(VillageState village, Building building)
		{
			Working = true;
			try {
				return Build(village, building, repairing: true) == Outcome.Worked;
			}
			finally {
				Working = false;
			}
		}

		private static (int X, int Y, bool IsWall)? NextToRework(VillageState village, Building building)
		{
			Blueprint plan = building.Blueprint;
			for (int row = plan.Height - 1; row >= 0; row--) {
				for (int column = 0; column < plan.Width; column++) {
					int x = building.Position.X + column, y = building.Position.Y + row;
					if (plan.IsOutdated(column, row, Main.tile[x, y], out bool isWall) && !(isWall ? village.IsPlayersWall(x, y) : village.IsPlayersTile(x, y)))
						return (x, y, isWall);
				}
			}
			return null;
		}

		/// <summary>The next piece of furniture still in the style of an earlier age, or null.</summary>
		private static Furnishing? NextToRefurnish(VillageState village, Building building)
		{
			foreach (Furnishing f in building.Blueprint.Furnishings) {
				if (building.Blueprint.IsOutdated(building, f) && !village.IsPlayersTile(building.Position.X + f.X, building.Position.Y + f.Y))
					return f;
			}
			return null;
		}

		/// <summary>
		/// Swaps one block or wall for its counterpart where it stands, so that nothing resting on it is disturbed. Once those are
		/// done, the furniture follows a piece at a time.
		/// </summary>
		private static bool Rework(VillageState village, Building building)
		{
			Blueprint plan = building.Blueprint;
			if (NextToRework(village, building) is not (int x, int y, bool isWall)) {
				if (NextToRefurnish(village, building) is not Furnishing f || !plan.Restyle(building, f))
					return false;
				// From the middle, or the far corner of a bookcase would be left out.
				var at = new Point(building.Position.X + f.X, building.Position.Y + f.Y);
				at = Terrain.ObjectAt(at.X, at.Y)?.Center ?? at;
				Sync(at.X, at.Y);
				return true;
			}
			int column = x - building.Position.X, row = y - building.Position.Y;
			if (isWall) {
				Main.tile[x, y].WallType = plan.WallNow(column, row, Main.tile[x, y].WallType);
				WorldGen.SquareWallFrame(x, y);
			}
			else {
				Main.tile[x, y].TileType = (ushort)plan.TileAt(column, row);
				WorldGen.SquareTileFrame(x, y);
			}
			Sync(x, y);
			return true;
		}

		/// <summary>Breaks one piece of a building, as raiders do. Nothing is left behind to be picked up.</summary>
		public static bool Wreck(int x, int y)
		{
			var loose = new HashSet<Item>(ReferenceEqualityComparer.Instance);
			foreach (Item item in Main.ActiveItems)
				loose.Add(item);
			Working = true;
			try {
				WorldGen.KillTile(x, y, noItem: true);
			}
			finally {
				Working = false;
			}
			for (int i = 0; i < Main.maxItems; i++) {
				if (Main.item[i].active && !loose.Contains(Main.item[i]))
					Main.item[i].TurnToAir();
			}
			Sync(x, y);
			return !Main.tile[x, y].HasTile;
		}

		/// <summary>With a player watching, building waits for the mason to walk over, within reason.</summary>
		private static bool IsMasonReady(VillagerRecord mason, Building site)
		{
			NPC npc = VillageSystem.FindNpc(mason.Id);
			int center = site.Area.Center.X;
			bool near = npc == null || Math.Abs(npc.Center.X / 16 - center) < site.Area.Width / 2 + 10;
			bool watched = false;
			foreach (Player player in Main.ActivePlayers)
				watched |= Math.Abs(player.Center.X / 16 - center) < WatchedFrom;

			if (near || !watched) {
				waited = 0;
				return true;
			}
			waited += TicksPerStep;
			return waited > MasonPatience;
		}

		private static void TryBreakGround(VillageState village)
		{
			if (lookAgainIn > 0 && --lookAgainIn == 0)
				LookAgain();
			if (village.NeedsRepair || Ages.IsSavingUp(village))
				return;
			if (Guests.WantHouses(village) is { Count: > 0 } guests) {
				Blueprint house = Blueprint.Of(Guests.Plan, 1);
				if (village[Good.Wood] < house.Wood || village[Good.Stone] < house.Stone)
					return;
				if (Guests.FindPlot(village, guests) is Building plot) {
					BreakGround(village, plot);
					return;
				}
			}

			while (village.NextToGrow is Building building) {
				Blueprint plan = village.NextPlan;
				if (village[Good.Wood] < plan.Wood || village[Good.Stone] < plan.Stone)
					return;
				if (InTheWay(village, building, plan) is not Point spot) {
					Enlarge(village, building, plan);
					return;
				}
				building.CannotGrow = true;
				Obstructions.Report(village, "Build", VillageSystem.BuildingName(plan.Key), new Rectangle(spot.X, spot.Y, 1, 1));
			}

			// With all the land searched there is no point in looking again before something has had time to change.
			if (gaveUpOn == village.Day)
				return;
			village.AwaitingGoods = null;
			foreach (Blueprint plan in village.UnbuiltPlans) {
				if (village[Good.Wood] < plan.Wood || village[Good.Stone] < plan.Stone) {
					village.AwaitingGoods = plan;
					return;
				}

				// A narrow design close by is better than a wide one further out.
				if (PlotFinder.TryFindAny(village, plan) is Building site) {
					BreakGround(village, site);
					return;
				}

				// Look further out before settling for a different building.
				village.NoRoom = true;
				if (GrowClaim(village))
					return;
			}
			gaveUpOn = village.Day;
			TryAddStudy(village);
		}

		/// <summary>Gives the scholar an upper floor of the hall once all the land has been searched for a university in vain.</summary>
		private static void TryAddStudy(VillageState village)
		{
			if (village.Hall is not { Complete: true, Level: 2 } hall || village.UnbuiltPlans.All(p => p.Key != "University"))
				return;
			Blueprint plan = Blueprint.Of(hall.Plan, 3);
			if (village[Good.Wood] < plan.Wood || village[Good.Stone] < plan.Stone)
				return;
			if (InTheWay(village, hall, plan) is Point spot) {
				Obstructions.Report(village, "Build", VillageSystem.BuildingName(plan.Key), new Rectangle(spot.X, spot.Y, 1, 1));
				return;
			}
			// The banners hang from the roof that is about to go, and would fall as items.
			foreach (Furnishing f in hall.Blueprint.Furnishings.Where(f => f.Tile == TileID.Banners)) {
				int x = hall.Position.X + f.X, y = hall.Position.Y + f.Y;
				if (!Blueprint.IsFurnished(hall, f) || village.IsPlayerPlaced(x, y))
					continue;
				Working = true;
				try {
					Remove(village, x, y);
				}
				finally {
					Working = false;
				}
			}
			Enlarge(village, hall, plan);
		}

		/// <summary>What stops a storey or a cellar from being added: something of the player's if there is any, as only they can do something about it.</summary>
		private static Point? InTheWay(VillageState village, Building building, Blueprint plan)
		{
			Blueprint before = building.Blueprint;
			int added = plan.Floor - before.Floor;
			Point? found = null;
			bool IsPlayers(int x, int y) => village.IsPlayerPlaced(x, y) && (Main.tile[x, y].HasTile || Main.tile[x, y].WallType != WallID.None);
			bool Stops(int x, int y, bool isBlocked)
			{
				if (IsPlayers(x, y)) {
					found = new Point(x, y);
					return true;
				}
				if (isBlocked)
					found ??= new Point(x, y);
				return false;
			}
			for (int x = building.Area.Left; x < building.Area.Right; x++) {
				for (int y = building.Area.Top - added - 1; added > 0 && y < building.Area.Top; y++) {
					if (Stops(x, y, Main.tile[x, y].HasTile && !CanRemove(village, x, y)))
						return found;
				}
				for (int row = before.Height; row + added < plan.Height; row++) {
					int y = building.Position.Y + row;
					Tile tile = Main.tile[x, y];
					if (plan.IsEarth(x - building.Area.Left, row + added))
						continue;
					if (Stops(x, y, tile.LiquidAmount > 0 || tile.HasTile && !CanExcavate(village, x, y) || village.QuarryAt(new Vector2(x * 16 + 8, y * 16)) != null))
						return found;
				}
				// Furniture of the player's would break if the floor it stands on or the ceiling it hangs from were opened up.
				for (int row = 0; row < before.Height; row++) {
					int y = building.Position.Y + row, column = x - building.Area.Left;
					if (before.TileAt(column, row) < 0 || before.TileAt(column, row) == plan.TileAt(column, row + added))
						continue;
					foreach (int beside in new[] { y - 1, y + 1 }) {
						if (Terrain.ObjectAt(x, beside) != null && village.IsPlayersTile(x, beside))
							return new Point(x, beside);
					}
				}
			}
			return found;
		}

		private static void Enlarge(VillageState village, Building building, Blueprint plan)
		{
			int added = plan.Floor - building.Blueprint.Floor;
			WorkSpot = null;
			village[Good.Wood] -= plan.Wood;
			village[Good.Stone] -= plan.Stone;
			building.Level++;
			building.Position.Y -= added;
			building.Complete = false;
			blockedSteps = waited = 0;
			VillageSystem.Announce(added > 0 ? "Village.Enlarging" : "Village.Excavating", VillageSystem.BuildingName(building.Plan));
		}

		private static void BreakGround(VillageState village, Building site)
		{
			village.NoRoom = false;
			village[Good.Wood] -= site.Blueprint.Wood;
			village[Good.Stone] -= site.Blueprint.Stone;
			site.Style = village.Age;
			village.Buildings.Add(site);
			Decor.Clear(village, site);
			roadsNeeded = true;
			blockedSteps = waited = 0;
			VillageSystem.Announce("Village.Started", VillageSystem.BuildingName(site.Plan));
		}

		private static void Finish(VillageState village, Building site)
		{
			site.Complete = true;
			roadsNeeded = true;
			decorClock = 0;
			blockedSteps = 0;
			GrowClaim(village);
			if (site.Blueprint.Resident is not Profession profession) {
				VillageSystem.Announce("Village.FinishedEmpty", VillageSystem.BuildingName(site.Blueprint.Key));
				return;
			}
			VillagerRecord resident = village.Settle(profession, village.Buildings.IndexOf(site));
			// Set land aside for digging before other buildings take it.
			if (profession == Profession.Quarrier && village.QuarriesOf(resident).Count == 0 && Quarry.TryFind(village, site.Area.Center.X, resident.Id) is Quarry quarry)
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
				// A hill may rise higher than the building will.
				int surface = Terrain.FindSurface(x, village.Hall.GroundY - 60);

				// Within the plot itself, the blueprint decides what belongs above the floor.
				for (int y = (surface < 0 ? area.Top : Math.Min(area.Top, surface)) - 4; onPlot ? y < area.Top : y < ground - slope; y++) {
					Tile tile = Main.tile[x, y];
					// A tree or some furniture of the player's stands here, so leave the rise under it.
					if (village.IsSupport(x, y))
						break;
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
			SquareGround(village, building);

			for (int row = plan.Height - 1; row >= 0; row--) {
				for (int column = 0; column < plan.Width; column++) {
					int x = building.Position.X + column, y = building.Position.Y + row;
					int wanted = plan.TileAt(column, row);
					Tile tile = Main.tile[x, y];
					if (plan.IsEarth(column, row))
						continue;

					if (tile.HasTile) {
						bool isOldRoof = before != null && row >= added && row - added < before.Height && before.TileAt(column, row - added) == tile.TileType && !village.IsPlayerPlaced(x, y);
						bool isDebris = tile.TileType == TileID.Meteorite && repairing && !village.IsPlayerPlaced(x, y);
						if (tile.TileType != wanted && isDebris || tile.TileType != wanted && !repairing && (isOldRoof || CanRemove(village, x, y) || row > plan.Floor && CanExcavate(village, x, y))) {
							Remove(village, x, y);
							return Outcome.Worked;
						}
						if (tile.TileType == wanted)
							Square(x, y);
						else if (wanted >= 0 && !repairing)
							Obstructions.Report(village, "Build", VillageSystem.BuildingName(plan.Key), new Rectangle(x, y, 1, 1));
						continue;
					}
					Good cost = Blueprint.IsStonework(wanted) ? Good.Stone : Good.Wood;
					if (wanted < 0 || repairing && village[cost] < 1)
						continue;

					ShooCritters(x, y);
					// Fails while someone is standing in the way, so move on and come back to it.
					WorldGen.PlaceTile(x, y, wanted);
					if (Main.tile[x, y].HasTile) {
						if (repairing)
							village[cost]--;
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
					// Outside the walls of the house, what a hillside leaves behind would hang in the air.
					// Behind the ends of the floor it would show above the edge.
					bool isOpen = row < plan.Floor ? !Terrain.IsGround(Main.tile[x, y]) : row == plan.Floor && plan.TileAt(column, row - 1) < 0 && plan.WallAt(column, row - 1) == WallID.None;
					if (wanted == WallID.None && isOpen && !plan.IsEarth(column, row) && Terrain.IsEarthWall(Main.tile[x, y]) && !village.IsPlayerPlaced(x, y)) {
						Main.tile[x, y].WallType = WallID.None;
						WorldGen.SquareWallFrame(x, y);
						Sync(x, y);
						// It costs nothing, so in a finished building it does not use up the round of repairs.
						if (repairing)
							continue;
						return Outcome.Worked;
					}
					// Bare earth is covered over too, whether behind a cellar or left from a hillside.
					bool isFree = wall == WallID.None || Blueprint.IsFence(wall) && !village.IsPlayersWall(x, y) || wanted != WallID.None && Terrain.IsEarthWall(Main.tile[x, y]) && !village.IsPlayersWall(x, y) || row > plan.Floor && wall != wanted && !village.IsPlayersWall(x, y);
					if (wanted == WallID.None || !isFree)
						continue;
					if (repairing && !Pay(village, wanted != WallID.Wood))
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
				if (f.Tile == TileID.Beds && ClearForBed(village, building, f))
					return Outcome.Worked;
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

		/// <summary>Some rooms had other things in them before there were beds for everyone.</summary>
		private static bool ClearForBed(VillageState village, Building building, Furnishing bed)
		{
			for (int column = 0; column < building.Blueprint.Width; column++) {
				for (int row = bed.Y - 1; row <= bed.Y; row++) {
					int x = building.Position.X + column, y = building.Position.Y + row;
					if (!Blueprint.Covers(bed, column, row) || !Main.tile[x, y].HasTile || village.IsPlayerPlaced(x, y) || Main.tile[x, y].TileType is not (TileID.Kegs or TileID.Statues or TileID.WorkBenches))
						continue;
					Remove(village, x, y);
					return true;
				}
			}
			return false;
		}

		/// <summary>Natural ground often slopes, which would leave holes showing beneath a floor.</summary>
		private static void SquareGround(VillageState village, Building building)
		{
			Blueprint plan = building.Blueprint;
			for (int column = 0; column < plan.Width; column++) {
				for (int row = plan.Floor + 1; row <= plan.Height; row++) {
					if (row < plan.Height && !plan.IsEarth(column, row))
						continue;
					int x = building.Position.X + column, y = building.Position.Y + row;
					if (Terrain.IsGround(Main.tile[x, y]) && CanExcavate(village, x, y))
						Square(x, y);
					break;
				}
			}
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
			if (IsHeld(x, y))
				return;
			Tile tile = Main.tile[x, y];
			tile.IsHalfBlock = false;
			tile.Slope = slope;
			WorldGen.SquareTileFrame(x, y);
			Sync(x, y);
		}

		/// <summary>Places a platform, torch, beam or the like, clearing any flowers in the way. Returns whether it is there afterwards.</summary>
		public static bool PlaceFitting(int x, int y, ushort type)
		{
			if (IsHeld(x, y))
				return false;
			Tile tile = Main.tile[x, y];
			Working = true;
			try {
				if (Terrain.IsFlimsy(tile))
					WorldGen.KillTile(x, y, noItem: true);
				if (!tile.HasTile) {
					// Forced, or the game would refuse wherever someone is standing.
					WorldGen.PlaceTile(x, y, type, mute: true, forced: true);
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
		/// <param name="everyone">True to lift people too, where a block is laid whether or not anyone is standing there.</param>
		private static void ShooCritters(int x, int y, bool everyone = false)
		{
			var cell = new Rectangle(x * 16, y * 16, 16, 16);
			foreach (NPC npc in Main.ActiveNPCs) {
				if ((everyone && !npc.noTileCollide || NPCID.Sets.CountsAsCritter[npc.type]) && npc.Hitbox.Intersects(cell)) {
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
		/// <param name="salvage">False for miners, who count what they dig out themselves.</param>
		public static void Dig(VillageState village, int x, int y, bool salvage = true)
		{
			if (IsHeld(x, y))
				return;
			Working = true;
			try {
				Remove(village, x, y, salvage);
			}
			finally {
				Working = false;
			}
		}

		/// <summary>Lays one block of ground, in keeping with the soil beneath.</summary>
		public static bool PlaceSoil(int x, int y, bool isTop)
		{
			if (IsHeld(x, y))
				return false;
			(ushort top, ushort fill) = Terrain.SoilAt(x, y + 1);
			return PlaceSoil(x, y, isTop ? top : fill, fill);
		}

		// The game refuses to place grass where there is no soil yet, so lay the soil and then turn it.
		private static bool PlaceSoil(int x, int y, ushort type, ushort fill)
		{
			// Never bury the player. It can wait until they have moved.
			foreach (Player player in Main.ActivePlayers) {
				if (!player.dead && player.Hitbox.Intersects(new Rectangle(x * 16, y * 16, 16, 16)))
					return false;
			}
			ShooCritters(x, y, everyone: true);
			if (!WorldGen.PlaceTile(x, y, fill, mute: true, forced: true))
				return false;
			Main.tile[x, y].TileType = type;
			Main.tile[x, y].LiquidAmount = 0;
			Square(x, y);
			WorldGen.SquareTileFrame(x, y);
			Sync(x, y);
			return true;
		}

		private static void Remove(VillageState village, int x, int y, bool salvage = true)
		{
			// Fell a tree from its base so that none of it is left floating, and keep the timber.
			if (TileID.Sets.IsATreeTrunk[Main.tile[x, y].TileType]) {
				while (Main.tile[x, y + 1].HasTile && TileID.Sets.IsATreeTrunk[Main.tile[x, y + 1].TileType])
					y++;
				village[Good.Wood] += 5;
			}

			// A meteor is worth something, so the pieces are left for whoever comes for them.
			WorldGen.KillTile(x, y, noItem: !(salvage && Main.tile[x, y].TileType == TileID.Meteorite));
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
