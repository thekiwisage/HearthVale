#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HearthVale.Common.Villages;
using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace HearthVale
{
	/// <summary>Takes the village through the ages still ahead of it and looks at its furniture, fences and lamps. Puts every tile back afterwards.</summary>
	internal static class AgeTests
	{
		// Enough to mend and decorate with, but too little to start building anything.
		private const int Pocket = 35;
		private const int Fast = 20;
		private const int Patience = 40000;
		private const int LampSpacing = 16;
		private const int PostHeight = 4;

		public static void Run(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			CheckTable(check);
			if (village.Age >= Ages.Last) {
				report.AppendLine("INFO the village is in its last age already, so there is no change left to try");
				return;
			}

			(int age, int styled, int heralded, bool repair, int raid) = (village.Age, village.Styled, village.AgeHeralded, village.NeedsRepair, village.NextRaid);
			(bool day, double time, double rate) = (Main.dayTime, Main.time, Main.dayRate);
			(bool slime, bool eye, bool bones, bool hard) = (NPC.downedSlimeKing, NPC.downedBoss1, NPC.downedBoss3, Main.hardMode);
			int[] styles = village.Buildings.Select(b => b.Style).ToArray(), stock = village.Stock.ToArray();
			List<string> bosses = village.Heralded.ToList();
			var (tiles, walls) = (village.PlayerPlaced.ToList(), village.PlayerWalls.ToList());
			var land = new Land(village);
			try {
				// With the bosses unbeaten the village does not move on by itself.
				(NPC.downedSlimeKing, NPC.downedBoss1, NPC.downedBoss3, Main.hardMode) = (false, false, false, false);
				Main.dayRate = Fast;
				(village.NeedsRepair, village.NextRaid) = (false, int.MaxValue / 2);
				village.Villagers.First(v => v.Profession == Profession.Mason).Alive = true;
				if (Play(village, Patience, () => village.Site == null) < Patience)
					CheckAll(report, village, check);
				else
					report.AppendLine($"INFO {village.Site?.Plan} is never finished, so the ages cannot be tried");
			}
			finally {
				(village.PlayerPlaced, village.PlayerWalls) = (tiles.ToHashSet(), walls.ToHashSet());
				land.Restore();
				for (int i = 0; i < styles.Length; i++)
					village.Buildings[i].Style = styles[i];
				stock.CopyTo(village.Stock, 0);
				village.Heralded = bosses;
				(village.Age, village.Styled, village.AgeHeralded, village.NeedsRepair, village.NextRaid) = (age, styled, heralded, repair, raid);
				(Main.dayTime, Main.time, Main.dayRate) = (day, time, rate);
				(NPC.downedSlimeKing, NPC.downedBoss1, NPC.downedBoss3, Main.hardMode) = (slime, eye, bones, hard);
				Construction.Reset();
			}
		}

		/// <summary>A style of another size could not take the place of the usual one.</summary>
		private static void CheckTable(Action<string, bool> check)
		{
			var wrong = new HashSet<string>();
			foreach (string key in Blueprint.All.Keys) {
				for (int age = 0; age <= Ages.Last; age++) {
					Blueprint plan = Blueprint.Of(key, 1, age);
					foreach (Furnishing f in plan.Furnishings) {
						int style = plan.StyleOf(f);
						if (style == f.Style)
							continue;
						TileObjectData usual = TileObjectData.GetTileData(f.Tile, f.Style), data = TileObjectData.GetTileData(f.Tile, style);
						if (f.Tile == TileID.Containers || usual == null || data == null || data.Width != usual.Width || data.Height != usual.Height)
							wrong.Add($"{TileID.Search.GetName(f.Tile)} {style}");
					}
				}
			}
			check($"furniture is the same size in every age, and chests never change {string.Join(", ", wrong)}", wrong.Count == 0);
		}

		private static void CheckAll(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			check("decorating comes to an end before the next age", Decorate(village));
			(int fences, int lamps, _) = Roadside(village);
			CheckPlots(report, village, check);
			Dictionary<Point, (ushort Type, short X, short Y)> old = Frames(village);
			var rooms = Guests.Rooms(village).Where(IsFit).Select(r => (Room: r, Guest: r.Resident)).ToList();

			Point? door = null;
			foreach ((Building b, Furnishing f) in Furniture(village)) {
				Point at = At(b, f);
				if (f.Tile != TileID.ClosedDoor || Main.tile[at.X, at.Y].TileType != TileID.ClosedDoor || !(WorldGen.OpenDoor(at.X, at.Y, 1) || WorldGen.OpenDoor(at.X, at.Y, -1)))
					continue;
				door = at;
				break;
			}
			// One chair is taken for the player's until the first change is over.
			Point? chair = Furniture(village).Where(p => p.Piece.Tile == TileID.Chairs).Select(p => (Point?)At(p.House, p.Piece)).FirstOrDefault();
			Tile seat = Main.tile[chair?.X ?? 0, chair?.Y ?? 0];
			(short seatX, short seatY) = (seat.TileFrameX, seat.TileFrameY);
			if (chair is Point theirs)
				village.PlayerPlaced.Add(VillageState.Pack(theirs.X, theirs.Y));

			NPC sleeper = null;
			for (int age = village.Age + 1; age <= Ages.Last; age++) {
				string name = Ages.Name(age);
				if (age == Ages.Last)
					sleeper = PutToBed(report, village);
				List<(Building House, Furnishing Piece)> before = Furniture(village);
				(int loose, int chests) = (Loose(), Main.chest.Count(c => c != null));

				village.Age = age;
				foreach (Building b in village.Buildings)
					b.Style = age;
				int ticks = Play(village, Patience, () => village.Styled >= age);
				report.AppendLine($"INFO {name}: {ticks} ticks at {Fast} times the speed, {before.Count} pieces of furniture");

				check($"{name}: the mason gets it done", village.Styled == age);
				var gone = before.Where(p => !Blueprint.IsFurnished(p.House, p.Piece)).Select(Describe).ToList();
				check($"{name}: no furniture is lost {string.Join(" ", gone)}", gone.Count == 0);
				List<string> stale = Stale(village);
				check($"{name}: all furniture matches {string.Join(" ", stale)}", stale.Count == 0);
				check($"{name}: nothing is dropped, and every chest stays ({Loose() - loose})", Loose() == loose && Main.chest.Count(c => c != null) == chests);
				if (door is Point open)
					check($"{name}: an open door stays open", Main.tile[open.X, open.Y].HasTile && Main.tile[open.X, open.Y].TileType == TileID.OpenDoor);
				if (chair is Point kept && village.PlayerPlaced.Contains(VillageState.Pack(kept.X, kept.Y))) {
					check($"{name}: the player's chair is left alone", seat.HasTile && seat.TileType == TileID.Chairs && seat.TileFrameX == seatX && seat.TileFrameY == seatY);
					village.PlayerPlaced.Remove(VillageState.Pack(kept.X, kept.Y));
				}
			}

			if (sleeper != null) {
				Night(sleeper, 700, () => false);
				check("nobody is woken by a new bed", ((Villager)sleeper.ModNPC).IsInBed);
				((Villager)sleeper.ModNPC).LeaveCourseForTest();
				sleeper.Bottom = new Vector2(village.Hall.Area.Center.X * 16 + 8, village.Hall.GroundY * 16);
				sleeper.velocity = Vector2.Zero;
			}
			if (door is Point ajar) {
				int style = Blueprint.StyleNow(Main.tile[ajar.X, ajar.Y]);
				bool isShut = WorldGen.CloseDoor(ajar.X, ajar.Y, true);
				check("a new door shuts and keeps its look", isShut && Main.tile[ajar.X, ajar.Y].TileType == TileID.ClosedDoor && Blueprint.StyleNow(Main.tile[ajar.X, ajar.Y]) == style);
			}
			check($"guests keep their rooms ({rooms.Count})", rooms.All(r => IsFit(r.Room) && (r.Guest == null || r.Room.IsHomeOf(r.Guest))));

			// The chair is the village's again, but if there was only one age left to come it still has the look of the one before.
			// The mason sees to it the next time the buildings are looked over.
			Construction.Reset();
			Play(village, Patience, () => Stale(village).Count == 0);

			CheckFraming(village, check);
			CheckMending(report, village, check);
			CheckOldSave(report, village, old, check);
			CheckRoadside(report, village, fences, lamps, check);
		}

		/// <summary>The game looks everything over again whenever something beside it changes.</summary>
		private static void CheckFraming(VillageState village, Action<string, bool> check)
		{
			List<(Building House, Furnishing Piece)> before = Furniture(village);
			foreach (Building b in village.Buildings) {
				for (int x = b.Whole.Left; x < b.Whole.Right; x++) {
					for (int y = b.Whole.Top; y < b.Whole.Bottom; y++)
						WorldGen.SquareTileFrame(x, y);
				}
			}
			var gone = before.Where(p => !Blueprint.IsFurnished(p.House, p.Piece)).Select(Describe).Concat(Stale(village)).ToList();
			check($"the game accepts the furniture as it is {string.Join(" ", gone)}", gone.Count == 0);
		}

		private static void CheckMending(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			static bool IsAnyoneNear(Point at) => Main.npc.Any(n => n.active && n.Distance(at.ToVector2() * 16) < 90);
			var broken = new List<(Building House, Furnishing Piece)>();
			foreach (ushort type in new[] { TileID.Chairs, TileID.ClosedDoor }) {
				var piece = Furniture(village).Where(p => p.Piece.Tile == type && p.House.Complete && !IsAnyoneNear(At(p.House, p.Piece))).Take(1).ToList();
				foreach ((Building b, Furnishing f) in piece) {
					if (Construction.Wreck(At(b, f).X, At(b, f).Y))
						broken.Add((b, f));
				}
			}
			if (broken.Count == 0) {
				report.AppendLine("INFO no furniture to break and mend");
				return;
			}
			village.NeedsRepair = true;
			int ticks = Play(village, Patience, () => !village.NeedsRepair);
			check($"broken furniture comes back in the style of the age ({string.Join(" ", broken.Select(Describe))}, {ticks} ticks)", broken.All(p => Blueprint.IsFurnished(p.House, p.Piece)) && Stale(village).Count == 0);
		}

		/// <summary>A save from before furniture changed: the mason was done with the age, but the furniture is still the old kind.</summary>
		private static void CheckOldSave(StringBuilder report, VillageState village, Dictionary<Point, (ushort Type, short X, short Y)> old, Action<string, bool> check)
		{
			foreach ((Point at, (ushort type, short x, short y)) in old) {
				Tile tile = Main.tile[at.X, at.Y];
				if (!tile.HasTile || tile.TileType != type)
					continue;
				tile.TileFrameX = x;
				tile.TileFrameY = y;
			}
			int stale = Stale(village).Count;
			Construction.Reset();
			int ticks = Play(village, Patience, () => Stale(village).Count == 0);
			report.AppendLine($"INFO old save: {stale} pieces to change, {ticks} ticks");
			check($"an old save is brought up to date {string.Join(" ", Stale(village))}", stale > 0 && Stale(village).Count == 0 && village.Styled == village.Age);

			Dictionary<Point, (ushort Type, short X, short Y)> done = Frames(village);
			Play(village, 3000, () => false);
			Dictionary<Point, (ushort Type, short X, short Y)> later = Frames(village);
			check("and then the mason leaves it be", done.All(p => later.TryGetValue(p.Key, out var now) && now == p.Value));
		}

		private static void CheckRoadside(StringBuilder report, VillageState village, int fences, int lamps, Action<string, bool> check)
		{
			check("decorating comes to an end in the new age", Decorate(village));
			(int fencesNow, int lampsNow, List<string> wrong) = Roadside(village);
			report.AppendLine($"INFO roadside: {fences} fences and {lamps} lamps before, {fencesNow} and {lampsNow} after");
			check($"fences and lamps are of the new age {string.Join(" ", wrong)}", wrong.Count == 0);
			check("no fence or lamp is lost", fencesNow >= fences && lampsNow >= lamps);

			Roads.Route route = Roads.Plan(village);
			for (int i = 1; i < route.Path.Length - 1; i++) {
				(int x, int y) = (route.Left + i, route.Path[i] - 1);
				if (route.Columns[i].Fixed || !route.Columns[i].Ours || Main.tile[x, y].WallType != Blueprint.FenceOf(village.Age) || village.IsPlayerPlaced(x, y))
					continue;
				Main.tile[x, y].WallType = WallID.WoodenFence;
				village.PlayerWalls.Add(VillageState.Pack(x, y));
				bool isDone = Decorate(village);
				check("a fence of the player's stays as it is", isDone && Main.tile[x, y].WallType == WallID.WoodenFence);
				village.PlayerWalls.Remove(VillageState.Pack(x, y));
				return;
			}
			report.AppendLine("INFO no fence to try as the player's");
		}

		/// <summary>The village may build where it has put up a fence, whatever age that is from.</summary>
		private static void CheckPlots(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			Blueprint plan = Blueprint.Of("Lodge", 1);
			if (PlotFinder.TryFind(village, plan) is not Building site) {
				report.AppendLine("INFO no plot to try a fence on");
				return;
			}
			int x = site.Area.Center.X, y = Terrain.FindSurface(x, village.Hall.GroundY - 60) - 1;
			ushort was = Main.tile[x, y].WallType;
			var refused = new List<string>();
			for (int age = 0; age <= Ages.Last; age++) {
				Main.tile[x, y].WallType = Blueprint.FenceOf(age);
				if (PlotFinder.TryFind(village, plan, at => at.X == x) == null)
					refused.Add(WallID.Search.GetName(Blueprint.FenceOf(age)));
			}
			Main.tile[x, y].WallType = was;
			check($"a fence of any age may be built over {string.Join(" ", refused)}", refused.Count == 0);
		}

		/// <summary>Runs the village by day with little in store, and returns how many ticks it took, or <paramref name="most"/> if it never got there.</summary>
		private static int Play(VillageState village, int most, Func<bool> isDone)
		{
			var system = ModContent.GetInstance<VillageSystem>();
			for (int ticks = 0; ticks < most; ticks++) {
				if (isDone())
					return ticks;
				(Main.dayTime, Main.time) = (true, 10000);
				foreach (Good good in Enum.GetValues<Good>())
					village[good] = Pocket;
				system.PostUpdateWorld();
			}
			return most;
		}

		private static void Night(NPC npc, int most, Func<bool> isDone)
		{
			for (int i = 0; i < most && !isDone(); i++) {
				(Main.dayTime, Main.time) = (false, 14000);
				npc.UpdateNPC(npc.whoAmI);
			}
		}

		private static NPC PutToBed(StringBuilder report, VillageState village)
		{
			VillagerRecord record = village.Villagers.FirstOrDefault(v => v.Alive && v.Profession == Profession.Adventurer && village.BedOf(v) != null);
			NPC npc = record == null ? null : VillageSystem.FindNpc(record.Id);
			if (npc?.ModNPC is not Villager villager)
				return null;
			Night(npc, 20000, () => villager.IsInBed);
			if (villager.IsInBed)
				return npc;
			report.AppendLine($"INFO nobody asleep for the change of beds: {villager.Activity} at {npc.Bottom / 16}");
			return null;
		}

		/// <summary>Dresses the roads until there is nothing left to do. Returns false if that never happens.</summary>
		private static bool Decorate(VillageState village)
		{
			for (int i = 0; i < 20000 && Roads.Grade(village); i++) { }
			for (int i = 0; i < 3000; i++) {
				village[Good.Stone] = village[Good.Wood] = 100;
				if (!Decor.Step(village))
					return true;
			}
			return false;
		}

		/// <summary>Counts the village's fences and lamps along the road, and names what does not go with its age.</summary>
		private static (int Fences, int Lamps, List<string> Wrong) Roadside(VillageState village)
		{
			Roads.Route route = Roads.Plan(village);
			(int fences, int lamps) = (0, 0);
			var wrong = new List<string>();
			for (int i = 1; i < route.Path.Length - 1; i++) {
				int x = route.Left + i, ground = route.Path[i], top = ground - PostHeight;
				Tile surface = Main.tile[x, ground];
				if (route.Columns[i].Fixed || !route.Columns[i].Ours || !Terrain.IsGround(surface) && !(surface.HasTile && surface.TileType == TileID.Platforms))
					continue;
				for (int y = ground - 2; y < ground; y++) {
					if (!Blueprint.IsFence(Main.tile[x, y].WallType) || village.IsPlayerPlaced(x, y))
						continue;
					fences++;
					if (Main.tile[x, y].WallType != Blueprint.FenceOf(village.Age))
						wrong.Add($"fence@{x},{y}");
				}
				if (x % LampSpacing != 0 || !Enumerable.Range(top, PostHeight).All(y => Main.tile[x, y].HasTile && Blueprint.IsBeam(Main.tile[x, y].TileType)))
					continue;
				lamps++;
				if (Enumerable.Range(top, PostHeight).Any(y => Main.tile[x, y].TileType != Blueprint.BeamOf(village.Age) && !village.IsPlayerPlaced(x, y)))
					wrong.Add($"post@{x},{ground}");
				foreach (int at in new[] { x - 1, x + 1 }) {
					Tile torch = Main.tile[at, top];
					if (torch.HasTile && torch.TileType == TileID.Torches && !village.IsPlayerPlaced(at, top) && Blueprint.StyleNow(torch) != Blueprint.TorchOf(village.Age))
						wrong.Add($"torch@{at},{top}");
				}
			}
			return (fences, lamps, wrong);
		}

		private static Point At(Building building, Furnishing f) => new(building.Position.X + f.X, building.Position.Y + f.Y);

		private static string Describe((Building House, Furnishing Piece) p) => $"{p.House.Plan}:{TileID.Search.GetName(p.Piece.Tile)}@{p.Piece.X},{p.Piece.Y}";

		/// <summary>All furniture that is in its place, apart from the player's.</summary>
		private static List<(Building House, Furnishing Piece)> Furniture(VillageState village)
		{
			var all = new List<(Building House, Furnishing Piece)>();
			foreach (Building b in village.Buildings) {
				foreach (Furnishing f in b.Blueprint.Furnishings) {
					if (Blueprint.IsFurnished(b, f) && !village.IsPlayersTile(At(b, f).X, At(b, f).Y))
						all.Add((b, f));
				}
			}
			return all;
		}

		/// <summary>Furniture that does not have the look of its building's age.</summary>
		private static List<string> Stale(VillageState village) => Furniture(village)
			.Where(p => Blueprint.StyleNow(Main.tile[At(p.House, p.Piece).X, At(p.House, p.Piece).Y]) is >= 0 and int now && now != p.House.Blueprint.StyleOf(p.Piece)).Select(Describe).ToList();

		/// <summary>Every tile of the furniture that changes with the age.</summary>
		private static Dictionary<Point, (ushort Type, short X, short Y)> Frames(VillageState village)
		{
			var frames = new Dictionary<Point, (ushort Type, short X, short Y)>();
			foreach ((Building b, Furnishing f) in Furniture(village)) {
				Point at = At(b, f);
				if (Blueprint.StyleNow(Main.tile[at.X, at.Y]) < 0)
					continue;
				Rectangle whole = Terrain.ObjectAt(at.X, at.Y) ?? new Rectangle(at.X, at.Y, 1, 1);
				for (int x = whole.Left; x < whole.Right; x++) {
					for (int y = whole.Top; y < whole.Bottom; y++)
						frames[new Point(x, y)] = (Main.tile[x, y].TileType, Main.tile[x, y].TileFrameX, Main.tile[x, y].TileFrameY);
				}
			}
			return frames;
		}

		private static bool IsFit(Guests.Room room) => Guests.Explain(room, NPCID.Nurse).Contains("is a room True");

		/// <summary>Furniture lying about as items.</summary>
		private static int Loose() => Main.item.Count(i => i.active && i.createTile is TileID.ClosedDoor or TileID.Chairs or TileID.Tables or TileID.Beds or TileID.WorkBenches or TileID.Bookcases or TileID.Banners or TileID.Torches);

		/// <summary>A copy of every tile in and around the village.</summary>
		private class Land
		{
			private readonly Rectangle area;
			private readonly (TileTypeData Type, WallTypeData Wall, LiquidData Liquid, TileWallWireStateData State, TileWallBrightnessInvisibilityData Paint)[] cells;

			public Land(VillageState village)
			{
				int left = Math.Max(10, village.Buildings.Min(b => b.Area.Left) - 100), right = Math.Min(Main.maxTilesX - 10, village.Buildings.Max(b => b.Area.Right) + 100);
				int top = Math.Max(10, village.Buildings.Min(b => b.Area.Top) - 60), bottom = village.Buildings.Max(b => b.Whole.Bottom) + 80;
				area = new Rectangle(left, top, right - left, bottom - top);
				cells = new (TileTypeData, WallTypeData, LiquidData, TileWallWireStateData, TileWallBrightnessInvisibilityData)[area.Width * area.Height];
				for (int i = 0; i < cells.Length; i++) {
					Tile tile = At(i);
					cells[i] = (tile.Get<TileTypeData>(), tile.Get<WallTypeData>(), tile.Get<LiquidData>(), tile.Get<TileWallWireStateData>(), tile.Get<TileWallBrightnessInvisibilityData>());
				}
			}

			private Tile At(int i) => Main.tile[area.Left + i % area.Width, area.Top + i / area.Width];

			public void Restore()
			{
				for (int i = 0; i < cells.Length; i++) {
					Tile tile = At(i);
					tile.Get<TileTypeData>() = cells[i].Type;
					tile.Get<WallTypeData>() = cells[i].Wall;
					tile.Get<LiquidData>() = cells[i].Liquid;
					tile.Get<TileWallWireStateData>() = cells[i].State;
					tile.Get<TileWallBrightnessInvisibilityData>() = cells[i].Paint;
				}
			}
		}
	}
}
#endif
