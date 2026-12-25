using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Finds ways into the caves for someone on foot with a coil of rope: they can walk, hop small steps, climb short
	/// cliffs, lower themselves down long drops, and lay platforms across gaps. A quarry's stairs lead into any cave it breaks into.
	/// Where no cave can be reached at all, they may sink one well outside the village.
	/// All points are the open tile that a person's feet are in.
	/// </summary>
	public static class CavePaths
	{
		private const int MaxNodes = 15000;
		private const int MaxSteps = 1100;
		private const int MaxDrop = 80;
		private const int MaxClimb = 10;
		private const int MaxBridge = 12;
		private const int BodyHeight = 3;
		private const int MinDepth = 12;
		private const int OreReach = 6;
		private const int RevisitDistance = 30;
		private const int MaxWell = 80;
		private const int WellClearance = 12;

		private static bool IsSolid(Tile tile) => Terrain.IsGround(tile) && tile.TileType != TileID.ClosedDoor;

		private static bool IsOpen(int x, int y)
		{
			if (!WorldGen.InWorld(x, y, 60))
				return false;
			Tile tile = Main.tile[x, y];
			return !IsSolid(tile) && tile.LiquidAmount == 0 && !Main.wallDungeon[tile.WallType] && tile.WallType != WallID.LihzahrdBrickUnsafe;
		}

		private static bool Fits(int x, int y)
		{
			for (int i = 0; i < BodyHeight; i++) {
				if (!IsOpen(x, y - i))
					return false;
			}
			return true;
		}

		public static bool HasFloor(int x, int y)
		{
			Tile floor = Main.tile[x, y + 1];
			return IsSolid(floor) || floor.HasTile && floor.TileType == TileID.Platforms;
		}

		/// <summary>Picks somewhere worth visiting underground and returns every step of the way there, or null if there is no way in.</summary>
		public static List<Point> Find(VillageState village, Point start, int maxDepth, bool mayDig)
		{
			for (int i = 0; i < 4 && !(Fits(start.X, start.Y) && HasFloor(start.X, start.Y)); i++)
				start.Y++;

			var from = new Dictionary<Point, Point> { [start] = start };
			var steps = new Dictionary<Point, int> { [start] = 0 };
			var queue = new Queue<Point>();
			queue.Enqueue(start);
			int surface = village.Hall.GroundY;
			int first = village.Buildings.Min(b => b.Area.Left) - WellClearance, last = village.Buildings.Max(b => b.Area.Right) + WellClearance;

			while (queue.Count > 0 && from.Count < MaxNodes) {
				Point here = queue.Dequeue();
				if (steps[here] > MaxSteps)
					continue;
				IEnumerable<Point> moves = Neighbours(village, here);
				if (mayDig && (here.X < first || here.X > last) && here.X % 4 == 0 && BottomOfWell(village, here) is Point below)
					moves = moves.Append(below);
				foreach (Point next in moves) {
					if (next.Y > surface + maxDepth || from.ContainsKey(next))
						continue;
					from[next] = here;
					steps[next] = steps[here] + Math.Abs(next.X - here.X) + Math.Abs(next.Y - here.Y);
					queue.Enqueue(next);
				}
			}

			Point? goal = null;
			double best = 0;
			foreach (Point p in from.Keys) {
				// Thin them out; neighbouring spots are as good as each other.
				if ((p.X + p.Y) % 3 != 0 || IsInShaft(village, p) || !IsUnderground(p) || village.Explored.Any(e => Math.Abs(e.X - p.X) + Math.Abs(e.Y - p.Y) < RevisitDistance))
					continue;
				double score = 5 + OresNear(village, p).Count() * 3 + Math.Max(0, p.Y - surface) * 0.2 + Main.rand.NextDouble() * 10;
				if (score > best) {
					best = score;
					goal = p;
				}
			}
			if (goal is not Point end)
				return null;

			var stops = new List<Point> { end };
			while (stops[^1] != start)
				stops.Add(from[stops[^1]]);
			stops.Reverse();

			var way = new List<Point> { start };
			for (int i = 1; i < stops.Count; i++)
				way.AddRange(Between(stops[i - 1], stops[i]));
			return way;
		}

		/// <summary>The cave floor straight below, if only soil and rock lie between.</summary>
		private static Point? BottomOfWell(VillageState village, Point top)
		{
			bool hasDug = false;
			for (int y = top.Y + 1; y <= top.Y + MaxWell; y++) {
				Tile tile = Main.tile[top.X, y];
				if (tile.LiquidAmount > 0 || village.IsPlayerPlaced(top.X, y) || Main.wallDungeon[tile.WallType] || tile.HasTile && !Terrain.IsNatural(tile) && Ores.ItemFor(tile.TileType) == 0)
					return null;
				if (IsSolid(tile)) {
					if (hasDug && y - top.Y > MinDepth && Fits(top.X, y - 1))
						return new Point(top.X, y - 1);
					hasDug = true;
				}
			}
			return null;
		}

		/// <summary>True below natural rock, but not in a building or out in the open.</summary>
		public static bool IsUnderground(Point p)
		{
			for (int y = p.Y - BodyHeight; y > p.Y - 60; y--) {
				if (IsSolid(Main.tile[p.X, y]) && Terrain.IsNatural(Main.tile[p.X, y]))
					return Terrain.FindSurface(p.X, p.Y - 80) is int surface && (surface < 0 || p.Y - surface > MinDepth);
			}
			return false;
		}

		public static bool IsInShaft(VillageState village, Point p) => village.Quarries.Any(q => q.Encloses(p));

		private static IEnumerable<Point> Neighbours(VillageState village, Point p)
		{
			// Down through the platforms that cover a quarry, onto its stairs.
			if (village.Quarries.Any(q => q.Depth > 0 && p == new Point(q.Mouth.X, q.Mouth.Y - 1)))
				yield return new Point(p.X, p.Y + 1);

			bool inShaft = IsInShaft(village, p);
			foreach (int side in new[] { -1, 1 }) {
				int x = p.X + side;
				// Keep to the stairs of a quarry, one step at a time.
				bool onStairs = IsInShaft(village, new Point(x, p.Y));
				int maxDrop = onStairs ? 1 : MaxDrop, maxClimb = onStairs || inShaft ? 1 : MaxClimb;
				if (Fits(x, p.Y)) {
					// Walk on, or go over the edge until there is something to stand on.
					for (int y = p.Y; y <= p.Y + maxDrop && IsOpen(x, y); y++) {
						if (HasFloor(x, y)) {
							yield return new Point(x, y);
							// Someone may have laid platforms across the stairs, which go on beneath.
							if (!onStairs || IsSolid(Main.tile[x, y + 1]))
								break;
						}
					}
				}
				// Or climb to whatever is above, which may be a ledge or the edge of a platform.
				for (int climb = 1; climb <= maxClimb && Fits(p.X, p.Y - climb); climb++) {
					if (Fits(x, p.Y - climb) && HasFloor(x, p.Y - climb)) {
						yield return new Point(x, p.Y - climb);
						break;
					}
				}
				// Or lay platforms straight across, as from the stairs to a cave in the side of the shaft.
				// Out in the open that would only get in the way of the roads.
				if (!inShaft && (!Fits(x, p.Y) || HasFloor(x, p.Y) || !IsUnderground(p)))
					continue;
				for (int reach = 1; reach <= MaxBridge && Fits(p.X + side * reach, p.Y); reach++) {
					if (HasFloor(p.X + side * reach, p.Y)) {
						if (reach > 1)
							yield return new Point(p.X + side * reach, p.Y);
						break;
					}
				}
			}
		}

		/// <summary>Every tile passed on one move, not counting the first.</summary>
		private static IEnumerable<Point> Between(Point a, Point b)
		{
			if (b.Y == a.Y) {
				for (int x = a.X; x != b.X; x += Math.Sign(b.X - a.X))
					yield return new Point(x + Math.Sign(b.X - a.X), a.Y);
				yield break;
			}
			if (b.Y > a.Y) {
				for (int y = a.Y; y <= b.Y; y++)
					yield return new Point(b.X, y);
				yield break;
			}
			for (int y = a.Y - 1; y >= b.Y; y--)
				yield return new Point(a.X, y);
			yield return b;
		}

		/// <summary>Ore and gems within arm's reach.</summary>
		public static IEnumerable<Point> OresNear(VillageState village, Point p)
		{
			for (int x = p.X - OreReach; x <= p.X + OreReach; x++) {
				for (int y = p.Y - OreReach; y <= p.Y + OreReach; y++) {
					if (WorldGen.InWorld(x, y, 20) && Main.tile[x, y].HasTile && Ores.ItemFor(Main.tile[x, y].TileType) != 0 && !village.IsPlayerPlaced(x, y))
						yield return new Point(x, y);
				}
			}
		}
	}
}
