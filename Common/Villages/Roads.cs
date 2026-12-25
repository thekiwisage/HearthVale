using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Lays the way between the village's buildings: smoothed ground where the land allows, and timber bridges with
	/// platform stairs over water and hollows. Like Construction, it compares the world with a plan and keeps no progress.
	/// </summary>
	public static class Roads
	{
		/// <summary>Highest step that villagers can hop up.</summary>
		private const int MaxStep = 3;
		private const int Skyline = 60;

		// Lower than any real ground. A path is free to pass over a column like this at any height.
		private const int NoGround = int.MaxValue / 2;

		/// <summary>Hollows no deeper than this are filled with soil. Anything more is bridged.</summary>
		private const int ShallowFill = 3;
		/// <summary>Hollows this deep and no wider than twice GapReach are crossed on the level instead of climbed through.</summary>
		private const int MinGapDepth = 6;
		private const int GapReach = 20;
		private const int PostSpacing = 8;
		private const int MaxPost = 45;
		private const int CutHeight = 16;
		private const int BuriedDepth = 5;
		private const int OldDeckDepth = 12;
		private const int OldDeckHeight = 20;
		private const int WalkUnder = 5;

		/// <summary>What the land is like at one column.</summary>
		/// <param name="Top">First solid row from the sky, even if it is only a thin crust.</param>
		/// <param name="Land">Row of firm ground.</param>
		/// <param name="Water">Row of the water's surface, or 0 if there is none.</param>
		/// <param name="Fixed">True inside buildings and over quarries, which have floors of their own.</param>
		/// <param name="Ours">False where the player has built, which must be left as it is.</param>
		public readonly record struct Column(int Top, int Land, int Water, bool Fixed, bool Ours);

		/// <summary>The planned road from the first building or quarry to the last.</summary>
		public class Route
		{
			public VillageState Village;
			public int Left;
			public Column[] Columns;
			/// <summary>Row people will walk on, per column.</summary>
			public int[] Path;

			public bool IsBridge(int i) => !Columns[i].Fixed && (Columns[i].Ours ? Columns[i].Water > 0 || Columns[i].Land - Path[i] > ShallowFill : IsOver(i));

			// Ground that must be left alone can still be passed over.
			private bool IsOver(int i)
			{
				Tile deck = Main.tile[Left + i, Path[i]];
				return Columns[i].Land > Path[i] && !Village.IsPlayerPlaced(Left + i, Path[i])
					&& (!deck.HasTile || Main.tileCut[deck.TileType] || deck.TileType == TileID.Platforms);
			}

			public bool IsFlat(int i) => i > 0 && i < Path.Length - 1 && Path[i - 1] == Path[i] && Path[i + 1] == Path[i];

			/// <summary>Which way the surface should slope to join its neighbours.</summary>
			public SlopeType Slope(int i)
			{
				if (i == 0 || i == Path.Length - 1)
					return SlopeType.Solid;
				bool upFromLeft = Path[i - 1] == Path[i] + 1, upFromRight = Path[i + 1] == Path[i] + 1;
				return upFromLeft == upFromRight ? SlopeType.Solid : upFromLeft ? SlopeType.SlopeDownRight : SlopeType.SlopeDownLeft;
			}
		}

		/// <summary>Floor of the building or quarry at this column, or 0 if it is open land.</summary>
		private static int FloorAt(VillageState village, int x)
		{
			foreach (Building b in village.Buildings) {
				if (x >= b.Area.Left && x < b.Area.Right)
					return b.GroundY;
			}
			return village.Quarries.Find(q => q.IsOpening(x))?.Mouth.Y ?? 0;
		}

		private static Column Survey(VillageState village, int x)
		{
			if (FloorAt(village, x) is int floor and > 0)
				return new Column(floor, floor, 0, true, false);
			if (x < 100 || x > Main.maxTilesX - 100)
				return new Column(NoGround, NoGround, 0, false, true);

			int top = 0, water = 0;
			for (int y = Terrain.OpenAir(x, village.Hall.GroundY - Skyline); y < Main.worldSurface; y++) {
				Tile tile = Main.tile[x, y];
				if (Terrain.IsLivingTree(tile) && !village.IsPlayerPlaced(x, y))
					continue;
				if (!Terrain.IsGround(tile)) {
					if (tile.LiquidAmount > 0 && water == 0)
						water = y;
					continue;
				}
				if (village.IsPlayerPlaced(x, y) && Underneath(x, y) is int below) {
					y = below;
					top = 0;
					continue;
				}
				if (top == 0)
					top = y;
				bool ours = CanDig(village, x, y);
				if (!ours || !IsCrust(x, y))
					return new Column(top, y, water, false, ours);
			}
			return new Column(top == 0 ? NoGround : top, NoGround, water, false, true);
		}

		/// <summary>The lowest row of a roof, bridge or lintel, if there is room to walk beneath it. Null if it stands on the ground.</summary>
		private static int? Underneath(int x, int y)
		{
			static bool IsDoor(int x, int y) => Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.ClosedDoor;
			while (y < Main.worldSurface && Terrain.IsGround(Main.tile[x, y + 1]) && !IsDoor(x, y + 1)) {
				y++;
				// It stands on the land itself, whatever caves there may be below.
				if (Terrain.IsNatural(Main.tile[x, y]) && VillageSystem.Village?.IsPlayerPlaced(x, y) != true)
					return null;
			}
			if (IsDoor(x, y + 1) && IsDoor(x, y + 3))
				return y + 3;
			for (int open = 1; open <= WalkUnder; open++) {
				if (Terrain.IsGround(Main.tile[x, y + open]) || Main.tile[x, y + open].LiquidAmount > 0)
					return null;
			}
			return y;
		}

		/// <summary>A single layer with nothing under it, which will not do for a road.</summary>
		private static bool IsCrust(int x, int y) =>
			!Terrain.IsGround(Main.tile[x, y + 1]) && !Terrain.IsGround(Main.tile[x, y + 2]) && !Terrain.IsGround(Main.tile[x, y + 3]);

		private static bool CanDig(VillageState village, int x, int y) =>
			// The tip of a buried pyramid gives way too, or it would cut the village in two.
			(Terrain.IsNatural(Main.tile[x, y]) || IsRope(Main.tile[x, y]) || Main.tile[x, y].TileType is TileID.SandstoneBrick or TileID.Meteorite) && !village.IsPlayerPlaced(x, y) && !village.IsSupport(x, y) && !Terrain.HoldsFitting(village, x, y);

		/// <summary>Adventurers hang ropes down cliffs, but a road there does the job better.</summary>
		private static bool IsRope(Tile tile) => tile.HasTile && tile.TileType == TileID.Rope;

		/// <summary>Where people can walk to from the hall as things stand.</summary>
		public class Walk
		{
			private readonly Dictionary<int, int> rows = new();

			public int Left { get; private set; }
			public int Right { get; private set; }

			/// <summary>Row of the floor at this column, or null if it cannot be reached.</summary>
			public int? RowAt(int x) => rows.TryGetValue(x, out int row) ? row : null;

			/// <summary>Whether something at this spot is within reach of the road, and not on the ground far below a bridge.</summary>
			public bool IsBeside(int x, int y) => rows.TryGetValue(x, out int row) && Math.Abs(row - y) <= MaxStep;

			public Walk(VillageState village)
			{
				Left = Right = village.Hall.Area.Center.X;
				rows[Left] = village.Hall.GroundY;
				foreach (int direction in new[] { -1, 1 }) {
					int x = village.Hall.Area.Center.X, limit = direction < 0 ? village.Left : village.Right;
					while (x != limit && Next(village, x + direction, rows[x]) is int row) {
						x += direction;
						rows[x] = row;
					}
					if (direction < 0)
						Left = x;
					else
						Right = x;
				}
			}

			private static int? Next(VillageState village, int x, int from)
			{
				if (FloorAt(village, x) is int floor and > 0)
					return Math.Abs(floor - from) <= MaxStep ? floor : null;
				for (int step = 0; step <= MaxStep; step++) {
					if (IsFloor(x, from - step))
						return from - step;
					if (IsFloor(x, from + step))
						return from + step;
				}
				return null;
			}

			private static bool IsFloor(int x, int y)
			{
				Tile tile = Main.tile[x, y];
				// A bridge may be laid around a tree that the player planted.
				bool isFirm = Terrain.IsGround(tile) && tile.TileType != TileID.ClosedDoor || tile.HasTile && (tile.TileType == TileID.Platforms
					|| TileID.Sets.IsATreeTrunk[tile.TileType] && Main.tile[x - 1, y].HasTile && Main.tile[x - 1, y].TileType == TileID.Platforms);
				if (!isFirm)
					return false;
				for (int above = 1; above <= 3; above++) {
					Tile space = Main.tile[x, y - above];
					if (Terrain.IsGround(space) && space.TileType != TileID.ClosedDoor || space.LiquidAmount > 0)
						return false;
				}
				return true;
			}
		}

		/// <summary>First and last columns that can be walked to from the hall.</summary>
		public static (int Left, int Right) Reach(VillageState village)
		{
			var walk = new Walk(village);
			return (walk.Left, walk.Right);
		}

		/// <summary>Nearest columns on each side of the hall where wide water begins, or the ends of the village's land.</summary>
		public static (int Left, int Right) DryLand(VillageState village, int widest)
		{
			int Walk(int direction, int limit)
			{
				int wet = 0;
				for (int x = village.Hall.Area.Center.X; x != limit; x += direction) {
					wet = Survey(village, x).Water > 0 ? wet + 1 : 0;
					if (wet > widest)
						return x - direction * wet;
				}
				return limit;
			}
			return (Walk(-1, village.Left), Walk(1, village.Right));
		}

		public static Route Plan(VillageState village)
		{
			int left = village.Buildings.Min(b => b.Area.Left), right = village.Buildings.Max(b => b.Area.Right) - 1;
			foreach (Quarry quarry in village.Quarries) {
				left = Math.Min(left, quarry.Opening.Left - 6);
				right = Math.Max(right, quarry.Opening.Right + 6);
			}

			var columns = new Column[right - left + 1];
			for (int i = 0; i < columns.Length; i++)
				columns[i] = Survey(village, left + i);
			return new Route { Village = village, Left = left, Columns = columns, Path = PlanPath(village, left, columns) };
		}

		/// <summary>A path meeting every building at its floor, never steeper than one tile per column, that otherwise follows the land.</summary>
		private static int[] PlanPath(VillageState village, int left, Column[] columns)
		{
			int length = columns.Length;
			// Bridges run just above the water.
			int[] land = columns.Select(c => c.Water > 0 ? Math.Min(c.Land, c.Water - 1) : c.Land).ToArray();

			// A single block sticking up is no hill, nor the rim of a hollow.
			var bumps = Enumerable.Range(1, Math.Max(0, length - 2)).Where(i => !columns[i].Fixed && columns[i].Water == 0 && land[i - 1] == land[i] + 1 && land[i + 1] == land[i] + 1).ToList();
			foreach (int i in bumps)
				land[i]++;

			// Lay a level across each hollow, from its lower rim. Shallow ones are left as they are.
			int[] rim = Slide(Slide(land, Math.Min), Math.Max);
			var path = (int[])land.Clone();
			for (int i = 0; i < length; i++) {
				if (rim[i] >= land[i])
					continue;
				int end = i, deepest = 0;
				for (; end < length && rim[end] < land[end]; end++)
					deepest = Math.Max(deepest, land[end] - rim[end]);
				if (deepest >= MinGapDepth)
					Array.Copy(rim, i, path, i, end - i);
				i = end;
			}

			// Where the player has something on such a block, the road goes over it all the same.
			foreach (int i in bumps.Where(i => !columns[i].Ours))
				path[i] = Math.Min(path[i], columns[i].Land);

			// Stay close enough to each place's floor to be able to reach it.
			Rectangle[] places = village.Buildings.Select(b => b.Area).Concat(village.Quarries.Select(q => q.Opening)).ToArray();
			for (int i = 0; i < length; i++) {
				int highest = int.MinValue, lowest = int.MaxValue;
				foreach (Rectangle place in places) {
					int distance = Terrain.SlopeAt(place, left + i), floor = place.Bottom - 1;
					highest = Math.Max(highest, floor - distance);
					lowest = Math.Min(lowest, floor + distance);
				}
				path[i] = Math.Max(highest, Math.Min(lowest, path[i]));
			}

			// Then raise whatever drops away faster than one tile per column.
			for (int i = 1; i < length; i++)
				path[i] = Math.Min(path[i], path[i - 1] + 1);
			for (int i = length - 2; i >= 0; i--)
				path[i] = Math.Min(path[i], path[i + 1] + 1);
			return path;
		}

		/// <summary>Replaces each value with the least or greatest of those within reach.</summary>
		private static int[] Slide(int[] values, Func<int, int, int> pick)
		{
			var result = new int[values.Length];
			for (int i = 0; i < values.Length; i++) {
				result[i] = values[i];
				for (int j = Math.Max(0, i - GapReach); j <= Math.Min(values.Length - 1, i + GapReach); j++)
					result[i] = pick(result[i], values[j]);
			}
			return result;
		}

		/// <summary>Does one block's worth of road. Returns false if there is nothing left to do.</summary>
		public static bool Grade(VillageState village)
		{
			Route route = Plan(village);
			for (int i = 0; i < route.Path.Length; i++) {
				Column column = route.Columns[i];
				if (column.Fixed || !column.Ours && !route.IsBridge(i))
					continue;
				Construction.TookHold = false;
				bool worked = Tunnel(village, route, i) || (route.IsBridge(i) ? Bridge(village, route, i) : Smooth(village, route, i));
				if (Construction.TookHold)
					continue;
				if (worked)
					return true;
				// The road is open to the sky, so nothing should hang behind it.
				if (column.Top >= route.Path[i]) {
					Terrain.ClearEarthWalls(route.Left + i, route.Path[i], CutHeight);
					// The block under a slope shows at its foot.
					if (!route.IsBridge(i) && route.Slope(i) != SlopeType.Solid && Terrain.IsGround(Main.tile[route.Left + i, route.Path[i] + 1]))
						Terrain.ClearEarthWalls(route.Left + i, route.Path[i] + 1, 0);
				}
			}
			return false;
		}

		/// <summary>Cuts an archway where the road meets a living tree.</summary>
		private static bool Tunnel(VillageState village, Route route, int i)
		{
			int x = route.Left + i, path = route.Path[i], highest = path;
			// Someone on the next step up reaches in here with their head.
			for (int near = Math.Max(0, i - 2); near <= Math.Min(route.Path.Length - 1, i + 2); near++)
				highest = Math.Min(highest, route.Path[near]);
			for (int y = highest - 4; y < path; y++) {
				if (!Terrain.IsLivingTree(Main.tile[x, y]) || village.IsPlayerPlaced(x, y))
					continue;
				Construction.Dig(village, x, y);
				return true;
			}
			return false;
		}

		/// <summary>Cuts through a rise, or fills a shallow hollow, and rounds off the steps.</summary>
		private static bool Smooth(VillageState village, Route route, int i)
		{
			int x = route.Left + i, path = route.Path[i];
			Column column = route.Columns[i];

			for (int y = column.Top; y < path; y++) {
				if (!Main.tile[x, y].HasTile)
					continue;
				if (!CanDig(village, x, y))
					return false;
				Construction.Dig(village, x, y);
				return true;
			}

			if (ClearOldDeck(village, x, path))
				return true;

			for (int y = column.Land - 1; y >= path; y--) {
				Tile tile = Main.tile[x, y];
				if (Terrain.IsGround(tile))
					continue;
				if (tile.HasTile && !CanDig(village, x, y) && !Decor.IsOurs(tile))
					return false;
				if (tile.HasTile)
					Construction.Dig(village, x, y);
				return Construction.PlaceSoil(x, y, isTop: y == path);
			}

			Tile surface = Main.tile[x, path], above = Main.tile[x, path - 1];
			SlopeType slope = route.Slope(i);
			bool isClear = !above.HasTile || Main.tileCut[above.TileType];
			if (Terrain.IsGround(surface) && surface.Slope != slope && isClear)
				Construction.SetSlope(x, path, slope);
			// Slopes that used to be the surface leave holes once they are buried.
			for (int y = path + 1; y <= path + BuriedDepth && Terrain.IsGround(Main.tile[x, y]); y++) {
				if (CanDig(village, x, y))
					Construction.Square(x, y);
			}
			return false;
		}

		/// <summary>Builds a stretch of timber deck, sloped into stairs where it climbs, on posts standing in whatever is below.</summary>
		private static bool Bridge(VillageState village, Route route, int i)
		{
			int x = route.Left + i, path = route.Path[i];
			Column column = route.Columns[i];

			// Clear the way, along with any soil laid over the gap before.
			int bottom = column.Ours ? Math.Min(column.Land, path + MaxPost) : path;
			for (int y = Math.Min(column.Top, path - 4); y < bottom; y++) {
				Tile tile = Main.tile[x, y];
				if (!tile.HasTile || Decor.IsOurs(tile) || y > path && !Terrain.IsGround(tile) || !CanDig(village, x, y))
					continue;
				Construction.Dig(village, x, y);
				return true;
			}
			if (ClearOldDeck(village, x, path))
				return true;

			Tile deck = Main.tile[x, path];
			// Whatever is growing or lying there goes, except furniture and graves.
			bool isInTheWay = deck.HasTile && deck.TileType != TileID.Platforms && !Terrain.IsGround(deck) && deck.TileType != TileID.Tombstones
				&& (Terrain.ObjectAt(x, path) == null || Terrain.IsNatural(deck));
			if (isInTheWay && !village.IsPlayerPlaced(x, path)) {
				Construction.Dig(village, x, path);
				return true;
			}
			if (!deck.HasTile)
				return Construction.PlaceFitting(x, path, TileID.Platforms);
			// An earlier bridge may have been lower. Its deck would show as a second one beneath.
			for (int y = path + 1; y < Math.Min(column.Land, path + OldDeckDepth); y++) {
				if (RemovePlatform(village, x, y))
					return true;
			}
			if (deck.TileType != TileID.Platforms)
				return false;
			if (deck.Slope != route.Slope(i))
				Construction.SetSlope(x, path, route.Slope(i));

			if (column.Land - path > MaxPost)
				return false;
			bool isPost = IsPost(village, route, i);
			for (int y = path + 1; y < column.Land; y++) {
				Tile tile = Main.tile[x, y];
				bool isBeam = tile.HasTile && tile.TileType == TileID.WoodenBeam;
				// Bridges keep to timber in every age. Any other post is a lamp from before the deck was raised, and goes.
				bool isOldLamp = tile.HasTile && !isBeam && Blueprint.IsBeam(tile.TileType);
				if (isBeam == isPost && !isOldLamp)
					continue;
				// Saplings, flowers and trees make way for a post. A post that has been moved is taken down.
				if (tile.HasTile && (isBeam || isOldLamp || tile.TileType == TileID.Stalactite || CanDig(village, x, y)) && !village.IsPlayerPlaced(x, y)) {
					Construction.Dig(village, x, y);
					return true;
				}
				if (isPost && !tile.HasTile && Construction.PlaceFitting(x, y, TileID.WoodenBeam))
					return true;
			}
			return false;
		}

		/// <summary>Whether a bridge or its stairs pass overhead, where a tree would be in the way.</summary>
		public static bool IsUnderBridge(int x, int y)
		{
			for (int above = y - 1; above >= y - MaxPost && above > 0; above--) {
				if (Main.tile[x, above].HasTile && Main.tile[x, above].TileType == TileID.Platforms)
					return true;
			}
			return false;
		}

		/// <summary>Whether a post stands in this column. They are evenly spaced, but step aside for anything the player has put below.</summary>
		private static bool IsPost(VillageState village, Route route, int i)
		{
			int x = route.Left + i, usual = (int)Math.Round(x / (double)PostSpacing) * PostSpacing;
			foreach (int aside in new[] { 0, 1, -1, 2, -2, 3, -3 }) {
				int at = usual + aside - route.Left;
				if (at >= 0 && at < route.Path.Length && route.IsBridge(at) && IsFree(at))
					return at == i;
			}
			return x == usual && route.Columns[i].Ours && !HasPlayers(i);

			bool HasPlayers(int at)
			{
				for (int y = route.Path[at] + 1; y < route.Columns[at].Land; y++) {
					if (Main.tile[route.Left + at, y].HasTile && village.IsPlayerPlaced(route.Left + at, y))
						return true;
				}
				return false;
			}

			bool IsFree(int at)
			{
				// Nor can one stand under the trunk of a giant tree, which carries the road there.
				if (!route.Columns[at].Ours || route.Columns[at].Land - route.Path[at] > MaxPost || Terrain.IsLivingTree(Main.tile[route.Left + at, route.Path[at]]))
					return false;
				return !HasPlayers(at);
			}
		}

		/// <summary>Takes down what is left above the road of an earlier one that ran higher up.</summary>
		private static bool ClearOldDeck(VillageState village, int x, int path)
		{
			for (int y = path - 1; y > path - OldDeckHeight; y--) {
				Tile tile = Main.tile[x, y];
				// Great trees have landings of their own inside.
				bool isInTree = tile.WallType is WallID.LivingWood or WallID.LivingWoodUnsafe && y < path - 4;
				if (Terrain.IsGround(tile) || isInTree)
					return false;
				if (RemovePlatform(village, x, y))
					return true;
				// Lamps stand four high on the road itself.
				if (y < path - 4 && tile.HasTile && Blueprint.IsBeam(tile.TileType) && !village.IsPlayerPlaced(x, y)) {
					Construction.Dig(village, x, y);
					return true;
				}
			}
			return false;
		}

		private static bool RemovePlatform(VillageState village, int x, int y)
		{
			if (!Main.tile[x, y].HasTile || Main.tile[x, y].TileType != TileID.Platforms || village.IsPlayerPlaced(x, y) || Terrain.ObjectAt(x, y - 1) != null)
				return false;
			Construction.Dig(village, x, y);
			return true;
		}
	}
}
