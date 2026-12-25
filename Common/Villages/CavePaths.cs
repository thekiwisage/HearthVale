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
		private const int ChestReach = 4;
		private const int MaxDetour = 30;
		private const int WantedWeight = 30;
		// For floating islands: how far to walk, how far below the village the way may dip, and how much of an island to look at.
		private const int SkySteps = 1800;
		private const int SkyNodes = 40000;
		private const int SurfaceDip = 25;
		private const int IslandSteps = 150;
		private const int IslandNodes = 3000;
		private const int IslandDepth = 12;
		private const int RopeRoom = 6;
		private const int MaxOverhang = 40;
		// More than any amount of ore, even the kind they are looking for.
		private const int ChestWeight = 5000;
		private const int RevisitDistance = 30;
		private const int MaxWell = 80;
		private const int WellClearance = 12;

		private static bool IsSolid(Tile tile) => Terrain.IsGround(tile) && tile.TileType != TileID.ClosedDoor;

		// Set while looking for the way to someone, which may lead through water, the Dungeon, or up a long rope.
		private static bool isRoaming;
		private const int LongClimb = 80;
		private const int RoamNodes = 25000;
		private const int CloseBy = 3;
		private const int LongestGap = 30;

		/// <summary>
		/// Looks for the way from one place to another, a little at a time so that the game never has to wait for it.
		/// If there is none, or it is very long, leads as near as was found instead.
		/// </summary>
		public class Search
		{
			private readonly Point goal;
			private readonly Dictionary<Point, Point> from = new();
			private readonly Dictionary<Point, int> costs = new();
			private readonly HashSet<Point> done = new();
			private readonly PriorityQueue<Point, int> queue = new();
			private Point nearest;

			public bool IsComplete { get; private set; }
			public int Length => costs[nearest];
			public int Seen => done.Count;

			public Search(Point start, Point goal)
			{
				this.goal = goal;
				isRoaming = true;
				start = Foothold(start);
				isRoaming = false;
				(from[start], costs[start], nearest) = (start, 0, start);
				queue.Enqueue(start, Left(start));
			}

			private int Left(Point p) => Math.Abs(p.X - goal.X) + Math.Abs(p.Y - goal.Y);

			/// <summary>Returns true once finished.</summary>
			public bool Continue(VillageState village, int nodes)
			{
				isRoaming = true;
				try {
					for (; nodes > 0 && queue.Count > 0 && done.Count < RoamNodes; nodes--) {
						Point here = queue.Dequeue();
						if (!done.Add(here))
							continue;
						if (Left(here) < Left(nearest))
							nearest = here;
						if (Math.Abs(here.X - goal.X) <= CloseBy && Math.Abs(here.Y - goal.Y) <= CloseBy) {
							IsComplete = true;
							nearest = here;
							return true;
						}
						foreach (Point next in Neighbours(village, here)) {
							int cost = costs[here] + Math.Abs(next.X - here.X) + Math.Abs(next.Y - here.Y) * (next.Y < here.Y ? 2 : 1);
							if (done.Contains(next) || costs.TryGetValue(next, out int known) && known <= cost)
								continue;
							(costs[next], from[next]) = (cost, here);
							queue.Enqueue(next, cost + Left(next));
						}
					}
				}
				finally {
					isRoaming = false;
				}
				return queue.Count == 0 || done.Count >= RoamNodes;
			}

			public List<Point> Way() => Trace(from, nearest);
		}
		/// <summary>The nearest place to stand, for someone on a slope, in mid-jump or half in a wall.</summary>
		private static Point Foothold(Point p)
		{
			Point best = p;
			int least = int.MaxValue;
			for (int x = p.X - 3; x <= p.X + 3; x++) {
				for (int y = p.Y - 3; y <= p.Y + 6; y++) {
					int away = Math.Abs(x - p.X) * 2 + Math.Abs(y - p.Y);
					if (away < least && Fits(x, y) && (HasFloor(x, y) || Main.tile[x, y].LiquidAmount > 0))
						(best, least) = (new Point(x, y), away);
				}
			}
			return best;
		}

		private static bool IsOpen(int x, int y)
		{
			if (!WorldGen.InWorld(x, y, 60))
				return false;
			Tile tile = Main.tile[x, y];
			if (isRoaming)
				return !IsSolid(tile) && !(tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Shimmer);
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
		/// <param name="wanted">Ores to make for above all else.</param>
		/// <param name="toUnderworld">Go straight down a finished quarry and look around at the bottom.</param>
		public static List<Point> Find(VillageState village, Point start, int maxDepth, bool mayDig, ICollection<int> wanted = null, bool toUnderworld = false)
		{
			for (int i = 0; i < 4 && !(Fits(start.X, start.Y) && HasFloor(start.X, start.Y)); i++)
				start.Y++;

			var from = new Dictionary<Point, Point> { [start] = start };
			var steps = new Dictionary<Point, int> { [start] = 0 };
			var queue = new Queue<Point>();
			queue.Enqueue(start);
			int surface = village.Hall.GroundY;
			int first = village.Buildings.Min(b => b.Area.Left) - WellClearance, last = village.Buildings.Max(b => b.Area.Right) + WellClearance;

			int maxSteps = toUnderworld ? Main.maxTilesY * 3 : MaxSteps;
			while (queue.Count > 0 && from.Count < MaxNodes) {
				Point here = queue.Dequeue();
				if (steps[here] > maxSteps)
					continue;
				IEnumerable<Point> moves = Neighbours(village, here);
				if (mayDig && (here.X < first || here.X > last) && here.X % 4 == 0 && BottomOfWell(village, here) is Point below)
					moves = moves.Append(below);
				foreach (Point next in moves) {
					if (next.Y > surface + maxDepth || from.ContainsKey(next))
						continue;
					if (toUnderworld && next.Y > surface + MinDepth && next.Y < Main.UnderworldLayer && !IsInShaft(village, next))
						continue;
					from[next] = here;
					steps[next] = steps[here] + Math.Abs(next.X - here.X) + Math.Abs(next.Y - here.Y);
					queue.Enqueue(next);
				}
			}

			List<Chest> chests = Treasure.All(village);
			// Every spot from which one can be reached, since there may be thousands to go through.
			var besideChests = new HashSet<Point>();
			foreach (Chest chest in chests) {
				for (int x = chest.x - ChestReach; x <= chest.x + ChestReach; x++) {
					for (int y = chest.y - ChestReach; y <= chest.y + ChestReach; y++) {
						// A wall may stand between.
						var beside = new Point(x, y);
						if (from.ContainsKey(beside) && Treasure.CanOpen(beside, chest))
							besideChests.Add(beside);
					}
				}
			}
			Point? goal = null;
			double best = 0;
			foreach (Point p in from.Keys) {
				// Thin them out; neighbouring spots are as good as each other.
				if ((p.X + p.Y) % 3 != 0 && !besideChests.Contains(p) || IsInShaft(village, p) || village.BuildingAt(p.X, p.Y) != null || (toUnderworld ? p.Y < Main.UnderworldLayer : !IsUnderground(p)) || !besideChests.Contains(p) && village.Explored.Any(e => Math.Abs(e.X - p.X) + Math.Abs(e.Y - p.Y) < RevisitDistance))
					continue;
				List<Point> ores = OresNear(village, p).ToList();
				int prizes = wanted == null ? 0 : ores.Count(o => wanted.Contains(Ores.ItemFor(Main.tile[o.X, o.Y].TileType)));
				double score = 5 + ores.Count * 3 + prizes * WantedWeight + (besideChests.Contains(p) ? ChestWeight : 0) + Math.Max(0, p.Y - surface) * 0.2 + Main.rand.NextDouble() * 10;
				if (score > best) {
					best = score;
					goal = p;
				}
			}
			return goal is Point end ? WithDetours(from, steps, end, chests) : null;
		}

		/// <summary>The way to a point, stepping aside to any chests that lie close to it.</summary>
		private static List<Point> WithDetours(Dictionary<Point, Point> from, Dictionary<Point, int> steps, Point end, List<Chest> chests)
		{
			List<Point> stops = Stops(from, end);
			var main = new HashSet<Point>(stops);
			var detours = new Dictionary<Point, List<Point>>();
			foreach (Chest chest in chests.Where(c => !Treasure.CanOpen(end, c))) {
				List<Point> best = null;
				int least = MaxDetour + 1;
				for (int x = chest.x - ChestReach; x <= chest.x + ChestReach; x++) {
					for (int y = chest.y - ChestReach; y <= chest.y + ChestReach; y++) {
						var beside = new Point(x, y);
						if (!steps.TryGetValue(beside, out int total) || !Treasure.CanOpen(beside, chest))
							continue;
						var branch = new List<Point>();
						Point at = beside;
						while (!main.Contains(at)) {
							branch.Add(at);
							at = from[at];
						}
						if (total - steps[at] >= least)
							continue;
						least = total - steps[at];
						branch.Add(at);
						branch.Reverse();
						best = branch;
					}
				}
				if (best == null || best.Count == 1)
					continue;
				// There and back again.
				if (!detours.TryGetValue(best[0], out List<Point> trip))
					detours[best[0]] = trip = new List<Point>();
				trip.AddRange(best.Skip(1));
				trip.AddRange(Enumerable.Reverse(best).Skip(1));
			}
			return Expand(stops.SelectMany(s => detours.TryGetValue(s, out List<Point> trip) ? trip.Prepend(s) : new[] { s }).ToList());
		}

		/// <summary>The same way without going back on itself.</summary>
		public static List<Point> Straighten(List<Point> way)
		{
			var straight = new List<Point>();
			var seen = new Dictionary<Point, int>();
			foreach (Point p in way) {
				if (seen.TryGetValue(p, out int index)) {
					foreach (Point dropped in straight.Skip(index + 1))
						seen.Remove(dropped);
					straight.RemoveRange(index + 1, straight.Count - index - 1);
					continue;
				}
				seen[p] = straight.Count;
				straight.Add(p);
			}
			return straight;
		}

		/// <summary>Every step of the way to a point that a search has reached.</summary>
		private static List<Point> Trace(Dictionary<Point, Point> from, Point end) => Expand(Stops(from, end));

		private static List<Point> Stops(Dictionary<Point, Point> from, Point end)
		{
			var stops = new List<Point> { end };
			while (from[stops[^1]] != stops[^1])
				stops.Add(from[stops[^1]]);
			stops.Reverse();
			return stops;
		}

		private static List<Point> Expand(List<Point> stops)
		{
			var way = new List<Point> { stops[0] };
			for (int i = 1; i < stops.Count; i++)
				way.AddRange(Between(stops[i - 1], stops[i]));
			return way;
		}

		/// <summary>Everywhere that can be walked and climbed to, without going far down.</summary>
		private static Dictionary<Point, Point> Wander(VillageState village, Point start, int lowest, int maxSteps, int maxNodes)
		{
			var from = new Dictionary<Point, Point> { [start] = start };
			var steps = new Dictionary<Point, int> { [start] = 0 };
			var queue = new Queue<Point>();
			queue.Enqueue(start);
			while (queue.Count > 0 && from.Count < maxNodes) {
				Point here = queue.Dequeue();
				if (steps[here] > maxSteps)
					continue;
				foreach (Point next in Neighbours(village, here)) {
					if (next.Y > lowest || !from.TryAdd(next, here))
						continue;
					steps[next] = steps[here] + Math.Abs(next.X - here.X) + Math.Abs(next.Y - here.Y);
					queue.Enqueue(next);
				}
			}
			return from;
		}

		/// <summary>
		/// The way to the chest of a floating island, up a rope hung beside the island, or null if none can be reached
		/// with this much rope. Prefers whichever takes the least.
		/// </summary>
		/// <param name="climbFrom">How many steps of the way there are before the rope begins.</param>
		public static List<Point> FindIsland(VillageState village, Point start, int rope, out int ropeNeeded, out int climbFrom)
		{
			ropeNeeded = climbFrom = 0;
			List<Chest> chests = Treasure.InSky(village).Where(c => !village.Explored.Any(e => IsBeside(e, c))).ToList();
			if (chests.Count == 0)
				return null;

			for (int i = 0; i < 4 && !(Fits(start.X, start.Y) && HasFloor(start.X, start.Y)); i++)
				start.Y++;
			Dictionary<Point, Point> ground = Wander(village, start, village.Hall.GroundY + SurfaceDip, SkySteps, SkyNodes);

			Dictionary<Point, Point> island = null;
			Point top = default, foot = default;
			int least = rope + 1;
			var edges = new Dictionary<Point, Point>();
			var footing = new Dictionary<Point, Point>();
			foreach (Chest chest in chests) {
				var beside = new Point(chest.x, chest.y + 1);
				Dictionary<Point, Point> land = Wander(village, beside, chest.y + IslandDepth, IslandSteps, IslandNodes);
				foreach (Point edge in land.Keys) {
					// Islands bulge underneath, so the rope may have to hang from a few platforms laid out past the edge.
					foreach (int side in new[] { -1, 1 }) {
						for (int reach = 1; reach <= MaxOverhang && Fits(edge.X + side * reach, edge.Y); reach++) {
							int x = edge.X + side * reach;
							if (village.Buildings.Any(b => x >= b.Area.Left - RopeRoom && x < b.Area.Right + RopeRoom))
								continue;
							if (GroundBelow(x, edge.Y, least) is Point below && below.Y - edge.Y + 1 < least && Near(ground, below) is Point walked) {
								least = below.Y - edge.Y + 1;
								(island, top, foot) = (land, new Point(x, edge.Y), below);
								footing[below] = walked;
								edges[top] = edge;
							}
						}
					}
				}
			}
			if (island == null)
				return null;

			ropeNeeded = least;
			List<Point> way = Trace(ground, footing[foot]);
			if (footing[foot] != foot)
				way.AddRange(Between(footing[foot], foot));
			climbFrom = way.Count - 1;
			for (int y = foot.Y - 1; y >= top.Y; y--)
				way.Add(new Point(foot.X, y));
			Point edgeOf = edges[top];
			for (int x = top.X; x != edgeOf.X; x -= Math.Sign(top.X - edgeOf.X))
				way.Add(new Point(x - Math.Sign(top.X - edgeOf.X), top.Y));
			way.AddRange(Enumerable.Reverse(Trace(island, edgeOf)).Skip(1));
			return way;
		}

#if DEBUG
		public static string ExplainIslands(VillageState village, Point start)
		{
			Dictionary<Point, Point> ground = Wander(village, start, village.Hall.GroundY + SurfaceDip, SkySteps, SkyNodes);
			List<Point> found = FindIsland(village, start, 400, out int need, out _);
			Point adjusted = start;
			for (int i = 0; i < 4 && !(Fits(adjusted.X, adjusted.Y) && HasFloor(adjusted.X, adjusted.Y)); i++)
				adjusted.Y++;
			string text = $"direct {(found == null ? "null" : found.Count.ToString())} need {need}, start {start} -> {adjusted}, explored {village.Explored.Count}, ground {ground.Count} points, x {ground.Keys.Min(p => p.X)}..{ground.Keys.Max(p => p.X)}";
			foreach (Chest chest in Treasure.InSky(village)) {
				Dictionary<Point, Point> land = Wander(village, new Point(chest.x, chest.y + 1), chest.y + IslandDepth, IslandSteps, IslandNodes);
				var drops = land.Keys.SelectMany(p => new[] { -1, 1 }.Select(d => (p, x: p.X + d))).SelectMany(e => Enumerable.Range(0, MaxOverhang).Select(k => GroundBelow(e.x + Math.Sign(e.x - e.p.X) * k, e.p.Y, 500))).Where(g => g != null).Select(g => g.Value).Distinct().ToList();
				foreach (Point e in new[] { land.Keys.OrderBy(p => p.X).First(), land.Keys.OrderBy(p => -p.X).First() }) {
					int dir = e.X < chest.x ? -1 : 1;
					text += $"\nSTEP from {e}: " + string.Join(" ", Enumerable.Range(1, 30).Select(r => { int x = e.X + dir * r; Point? g = GroundBelow(x, e.Y, 401); return $"{r}:{(Fits(x, e.Y) ? "f" : "X")}{(g is Point gg ? (Near(ground, gg) != null ? "G" : "g") : "-")}"; }));
					for (int k = 4; k <= 40; k += 4) {
						int x = e.X + (e.X < chest.x ? -k : k);
						text += $"\nCOLUMN {x} from {e.Y}: " + string.Join("", Enumerable.Range(e.Y - 2, 140).Select(y => { Tile t = Main.tile[x, y]; return t.LiquidAmount > 0 ? "~" : !t.HasTile ? "." : t.TileType == TileID.Trees ? "T" : Main.tileCut[t.TileType] ? "," : IsSolid(t) ? "#" : "o"; }));
					}
				}
				text += $"; chest {chest.x},{chest.y}: land {land.Count} x {land.Keys.Min(p => p.X)}..{land.Keys.Max(p => p.X)}, drops {string.Join(" ", drops.Take(6).Select(g => $"{g.X},{g.Y}{(ground.ContainsKey(g) ? "*" : "")}"))}";
			}
			return text;
		}
#endif

		/// <summary>A walked-to spot within a short hop of this one, or null.</summary>
		private static Point? Near(Dictionary<Point, Point> walked, Point p)
		{
			for (int dx = 0; dx <= 3; dx++) {
				for (int dy = -MaxClimb; dy <= MaxClimb; dy++) {
					foreach (int side in dx == 0 ? new[] { 1 } : new[] { -1, 1 }) {
						var near = new Point(p.X + dx * side, p.Y + dy);
						if (walked.ContainsKey(near) && (dy >= 0 || Enumerable.Range(near.Y, -dy).All(y => Fits(near.X, y))))
							return near;
					}
				}
			}
			return null;
		}

		/// <summary>Where a rope hung down from here would meet the ground, if nothing is in its way.</summary>
		private static Point? GroundBelow(int x, int top, int longest)
		{
			for (int y = top - BodyHeight + 1; y <= top + longest; y++) {
				if (!IsOpen(x, y))
					return null;
				Tile tile = Main.tile[x, y];
				if (tile.HasTile && !Main.tileCut[tile.TileType] && tile.TileType != TileID.Rope)
					return null;
				if (y > top && IsSolid(Main.tile[x, y + 1]))
					return y - top > MaxClimb ? new Point(x, y) : null;
			}
			return null;
		}

		/// <summary>The cave floor straight below, if only soil and rock lie between.</summary>
		private static Point? BottomOfWell(VillageState village, Point top)
		{
			bool hasDug = false;
			for (int y = top.Y + 1; y <= top.Y + MaxWell; y++) {
				Tile tile = Main.tile[top.X, y];
				if (tile.LiquidAmount > 0 || village.IsPlayerPlaced(top.X, y) || village.IsSupport(top.X, y) || Main.wallDungeon[tile.WallType] || tile.HasTile && !Terrain.IsNatural(tile) && (Ores.ItemFor(tile.TileType) == 0 || !Outfitting.CanMine(village, tile.TileType)))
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

		private const int WellReach = 12;
		private const int WellHeight = 30;

		/// <summary>True in the middle of a long, straight shaft of the kind that players dig to get about, where a platform would be in the way.</summary>
		public static bool IsWell(int x, int y)
		{
			int left = x, right = x;
			while (x - left <= WellReach && !IsSolid(Main.tile[left, y]))
				left--;
			while (right - x <= WellReach && !IsSolid(Main.tile[right, y]))
				right++;
			if (right - left > WellReach + 1)
				return false;
			for (int row = y - WellHeight; row <= y + WellHeight; row++) {
				if (!WorldGen.InWorld(x, row) || IsSolid(Main.tile[x, row]) || !IsSolid(Main.tile[left, row]) || !IsSolid(Main.tile[right, row]))
					return false;
			}
			return true;
		}

		public static bool IsInShaft(VillageState village, Point p) => village.Quarries.Any(q => q.Encloses(p));

		private static IEnumerable<Point> Neighbours(VillageState village, Point p)
		{
			// Down through the platforms that cover a quarry, onto its stairs.
			if (village.Quarries.Any(q => q.Depth > 0 && p == new Point(q.Mouth.X, q.Mouth.Y - 1)))
				yield return new Point(p.X, p.Y + 1);

			bool inShaft = IsInShaft(village, p);
			// Treasure left standing in a quarry takes the place of a step or two, which have to be climbed past.
			if (inShaft) {
				foreach (int side in new[] { -1, 1 }) {
					var next = new Point(p.X + side, p.Y);
					if (!IsInShaft(village, next) || Enumerable.Range(-1, 3).Any(d => HasFloor(next.X, p.Y + d)))
						continue;
					foreach (int step in new[] { 2, -2, 3, -3 }) {
						if (Fits(next.X, Math.Min(p.Y, p.Y + step)) && Fits(next.X, p.Y + step) && HasFloor(next.X, p.Y + step)) {
							yield return new Point(next.X, p.Y + step);
							break;
						}
					}
				}
			}
			// Drop through the platform underfoot, as from a bridge.
			if (isRoaming && !inShaft && HasFloor(p.X, p.Y) && !IsSolid(Main.tile[p.X, p.Y + 1])) {
				for (int y = p.Y + 1; y <= p.Y + MaxDrop && IsOpen(p.X, y); y++) {
					if (HasFloor(p.X, y)) {
						yield return new Point(p.X, y);
						break;
					}
				}
			}
			// Swim.
			if (isRoaming && Main.tile[p.X, p.Y].LiquidAmount > 0) {
				if (Fits(p.X, p.Y - 1))
					yield return new Point(p.X, p.Y - 1);
				foreach (int side in new[] { -1, 1 }) {
					if (Fits(p.X + side, p.Y))
						yield return new Point(p.X + side, p.Y);
				}
			}
			foreach (int side in new[] { -1, 1 }) {
				int x = p.X + side;
				// Keep to the stairs of a quarry, one step at a time.
				bool onStairs = IsInShaft(village, new Point(x, p.Y));
				int maxDrop = onStairs ? 1 : MaxDrop, maxClimb = onStairs || inShaft ? 1 : isRoaming ? LongClimb : MaxClimb;
				// Where steps are missing, lower themselves to the next ones, or climb back up.
				if (isRoaming && (onStairs || inShaft) && !Enumerable.Range(-1, 3).Any(d => HasFloor(x, p.Y + d)))
					maxDrop = maxClimb = LongestGap;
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
				for (int climb = 1; climb <= maxClimb && IsOpen(p.X, p.Y - climb - BodyHeight + 1); climb++) {
					if (HasFloor(x, p.Y - climb) && Fits(x, p.Y - climb)) {
						yield return new Point(x, p.Y - climb);
						// A small ledge on the way up should not hide the top.
						if (!isRoaming)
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

		/// <summary>True if someone standing here could get at a chest.</summary>
		public static bool IsBeside(Point p, Chest chest) => Math.Abs(chest.x - p.X) <= ChestReach && Math.Abs(chest.y - p.Y) <= ChestReach;

		private static bool HoldsSomething(VillageState village, int x, int y)
		{
			bool IsTorch(int column) => Main.tile[column, y].HasTile && Main.tile[column, y].TileType == TileID.Torches && village.IsPlayersTile(column, y);
			return village.IsSupport(x, y) || IsTorch(x - 1) || IsTorch(x + 1) || !WorldGen.CanKillTile(x, y);
		}

		/// <summary>Ore and gems within arm's reach that the village's pickaxes can break.</summary>
		public static IEnumerable<Point> OresNear(VillageState village, Point p)
		{
			for (int x = p.X - OreReach; x <= p.X + OreReach; x++) {
				for (int y = p.Y - OreReach; y <= p.Y + OreReach; y++) {
					if (WorldGen.InWorld(x, y, 20) && Main.tile[x, y].HasTile && Ores.ItemFor(Main.tile[x, y].TileType) != 0 && !village.IsPlayerPlaced(x, y) && !HoldsSomething(village, x, y) && Outfitting.CanMine(village, Main.tile[x, y].TileType))
						yield return new Point(x, y);
				}
			}
		}
	}
}
