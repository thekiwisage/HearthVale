using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader.IO;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// A square shaft dug straight down, one row at a time. Platform stairs zigzag down its walls, one step per row,
	/// and more platforms cover the top so that people can walk across. It goes all the way to the underworld. Water and lava
	/// are drained from the shaft and bricked off at its sides, but dry caves are left open for the adventurers.
	/// </summary>
	public class Quarry
	{
		public const int Width = 8;
		/// <summary>Below this many rows, the diggers have the measure of the rock and work faster.</summary>
		public const int DeepFrom = 90;
		private const int DeepClearance = 14;
		private const int Clearance = 6;
		private const int MaxUnevenness = 7;
		private const int Headroom = 8;
		private const int TorchSpacing = 8;

		/// <summary>The leftmost column of the shaft, and the row of the ground there.</summary>
		public Point Mouth;

		/// <summary>Rows finished so far, not counting the one at ground level.</summary>
		public int Depth;

		/// <summary>True once it has hit something that must not be dug, such as the Dungeon or a player's building.</summary>
		public bool Exhausted;

#if DEBUG
		public string ClosedBy = "";
#endif

		/// <summary>True once it has come down to the causeway in the underworld.</summary>
		public bool Arrived;

		/// <summary>The kind of block that has stopped the digging until there is a better pickaxe, or 0. Not saved, as it is found again at once.</summary>
		public int HardRock;

		/// <summary>Id of the villager who digs here.</summary>
		public int Digger;

		private int RowOf(int step) => Mouth.Y + 1 + step;

		private static int StepColumn(int step)
		{
			int turn = step % (2 * (Width - 1));
			return turn < Width ? turn : 2 * (Width - 1) - turn;
		}

		/// <summary>Where the feet go on each step of the stairs. Step -1 is the ground beside them.</summary>
		private Vector2 Step(int step)
		{
			if (step < 0)
				return new Vector2(Mouth.X * 16 + 8, Mouth.Y * 16);
			bool landing = step % (Width - 1) == 0;
			return new Vector2((Mouth.X + StepColumn(step)) * 16 + 8, RowOf(step) * 16 + (landing ? 0 : 8));
		}

		/// <summary>The way between two steps, in either direction.</summary>
		public List<Vector2> Stairs(int from, int to)
		{
			var way = new List<Vector2>();
			for (int step = from; step != to; step += Math.Sign(to - from))
				way.Add(Step(step));
			way.Add(Step(to));
			return way;
		}

		/// <summary>The lowest step built so far, which is where the digger stands.</summary>
		public int LowestStep => Depth - 1;

		/// <summary>The column at the foot of the stairs.</summary>
		public int FootColumn => Mouth.X + StepColumn(Math.Max(0, LowestStep));

		/// <summary>True for a tile inside the shaft, below ground.</summary>
		public bool Encloses(Point p) => p.X >= Mouth.X && p.X < Mouth.X + Width && p.Y >= Mouth.Y && p.Y <= Mouth.Y + Depth;

		/// <summary>Where to stand to start down the stairs.</summary>
		public Rectangle Entrance => new(Mouth.X, Mouth.Y - 5, 2, 6);

		/// <summary>Solid ground beside the shaft.</summary>
		public Rectangle Exit => new(Mouth.X - 3, Mouth.Y - 5, 3, 6);

		/// <summary>The top of the shaft, which roads have to meet.</summary>
		public Rectangle Opening => new(Mouth.X - 1, Mouth.Y, Width + 2, 1);

		public bool IsOpening(int x) => x >= Mouth.X - 1 && x <= Mouth.X + Width;

		/// <summary>True for anyone standing below ground in the shaft.</summary>
		public bool Contains(Vector2 feet) =>
			feet.X >= Mouth.X * 16 && feet.X < (Mouth.X + Width) * 16 && feet.Y >= (Mouth.Y + 1) * 16 - 2 && feet.Y <= (RowOf(Depth) + 2) * 16;

		/// <summary>True if a building on these columns would sit on the shaft or crowd it.</summary>
		public bool Undermines(int first, int last) => last >= Mouth.X - 3 && first <= Mouth.X + Width + 2;

		/// <summary>The next block to dig, or null once there is nothing left. Builds the stairs on the way.</summary>
		public Point? NextBlock(VillageState village)
		{
			// The top first: level it and cover it, so that nobody passing by falls in.
			for (int x = Mouth.X; x < Mouth.X + Width; x++) {
				for (int y = Mouth.Y - Headroom; y <= Mouth.Y; y++) {
					Tile tile = Main.tile[x, y];
					if (!tile.HasTile || Main.tileCut[tile.TileType] || IsOurs(tile))
						continue;
					if (CanDig(village, x, y))
						return new Point(x, y);
					Close(village, x, y);
					return null;
				}
				Cover(new Point(x, Mouth.Y));
			}
			// Roads stop at the edges of the opening, so close any gap there.
			foreach (int x in new[] { Mouth.X - 1, Mouth.X + Width })
				Construction.PlaceFitting(x, Mouth.Y, TileID.Platforms);

			while (!Exhausted && !Arrived) {
				int row = RowOf(Depth);
				if (HasArrived(village, row)) {
					Arrived = true;
					break;
				}
				if (!KeepDry(village, row)) {
					Close(village, Mouth.X - 1, row, Width + 2);
					break;
				}
				for (int x = Mouth.X; x < Mouth.X + Width; x++) {
					Tile tile = Main.tile[x, row];
					if (!tile.HasTile || Main.tileCut[tile.TileType] || IsOurs(tile) || IsWorthLeaving(x, row))
						continue;
					if (CanDig(village, x, row))
						return new Point(x, row);
					Close(village, x, row);
					return null;
				}
				FinishRow(row);
				Depth++;
			}
			return null;
		}

		/// <summary>Gives up on this shaft, and says so if that is the player's doing. It opens again if they clear the way.</summary>
		private void Close(VillageState village, int x, int y, int width = 1)
		{
			Exhausted = true;
#if DEBUG
			ClosedBy = $"{(Main.tile[x, y].HasTile ? TileID.Search.GetName(Main.tile[x, y].TileType) : "liquid")}{(village.IsPlayerPlaced(x, y) ? "(player)" : "")} at {x},{y}, surface ends {Main.worldSurface}";
#endif
			Obstructions.Report(village, "Quarry", VillageSystem.Text("Village.TheQuarry"), new Rectangle(x, y, width, 1));
		}

		private bool HasArrived(VillageState village, int row)
		{
			if (row < Main.UnderworldLayer)
				return false;
			if (village.Causeway == null) {
				village.Causeway = Causeway.Plan(Mouth.X + Width / 2);
				VillageSystem.Announce("Village.ReachedUnderworld");
			}
			// A second shaft may come down beyond the end of the causeway, and then there is nothing to meet.
			return !village.Causeway.Covers(Mouth.X) || !village.Causeway.Covers(Mouth.X + Width - 1)
				|| row >= Enumerable.Range(Mouth.X, Width).Min(village.Causeway.RowAt);
		}

		/// <summary>Drains a row and bricks up the sides wherever more would flow in. Returns false if that would mean breaking something.</summary>
		private bool KeepDry(VillageState village, int row)
		{
			for (int x = Mouth.X - 1; x <= Mouth.X + Width; x++) {
				if (Main.tile[x, row].LiquidAmount == 0)
					continue;
				if (Main.tile[x, row].LiquidType == LiquidID.Shimmer)
					return false;
				bool isSide = x < Mouth.X || x >= Mouth.X + Width;
				if (isSide && village.IsPlayerPlaced(x, row))
					return false;
				if (isSide && Causeway.IsWet(x, row))
					Causeway.Seal(x, row);
				else
					Causeway.Drain(x, row);
			}
			return true;
		}

		/// <summary>Treasure is left for the player, along with what it stands on.</summary>
		private static bool IsWorthLeaving(int x, int y)
		{
			if (Main.tile[x, y].HasTile && Outfitting.IsHopeless(Main.tile[x, y].TileType))
				return true;
			static bool IsTreasure(Tile tile) => tile.HasTile && (Main.tileContainer[tile.TileType] || tile.TileType is TileID.Heart or TileID.ShadowOrbs or TileID.DemonAltar);
			return y > Main.worldSurface && (IsTreasure(Main.tile[x, y]) || IsTreasure(Main.tile[x, y - 1]));
		}

		private static bool IsOurs(Tile tile) => tile.TileType is TileID.Platforms or TileID.Torches;

		private static bool CanDig(VillageState village, int x, int y)
		{
			Tile tile = Main.tile[x, y];
			if (village.IsPlayerPlaced(x, y))
				return false;
			// Deep down, old cabins and mine tracks are fair game.
			if (y > Main.worldSurface)
				return !Main.tileDungeon[tile.TileType] && tile.TileType is not (TileID.LihzahrdBrick or TileID.LihzahrdAltar) && !Main.wallDungeon[tile.WallType];
			return Terrain.IsNatural(tile) || tile.TileType is TileID.Rope or TileID.Stalactite || Decor.IsOurs(tile) || Ores.ItemFor(tile.TileType) != 0;
		}

		/// <summary>Covers the top again as soon as its ground is dug out.</summary>
		public void Cover(Point block)
		{
			if (block.Y == Mouth.Y && block.X >= Mouth.X && block.X < Mouth.X + Width)
				Construction.PlaceFitting(block.X, block.Y, TileID.Platforms);
		}

		private void FinishRow(int row)
		{
			for (int x = Mouth.X; x < Mouth.X + Width; x++) {
				if (Main.tile[x, row].HasTile && Main.tileCut[Main.tile[x, row].TileType])
					WorldGen.KillTile(x, row, noItem: true);
			}

			int column = StepColumn(Depth), stepX = Mouth.X + column;
			if (Construction.PlaceFitting(stepX, row, TileID.Platforms) && Depth % (Width - 1) != 0) {
				bool goingRight = StepColumn(Depth + 1) > column;
				Construction.SetSlope(stepX, row, goingRight ? SlopeType.SlopeDownLeft : SlopeType.SlopeDownRight);
			}
			if (Depth % TorchSpacing == TorchSpacing / 2)
				Construction.PlaceFitting(column < Width / 2 ? Mouth.X + Width - 1 : Mouth.X, row, TileID.Torches);
		}

		/// <summary>Looks for flat, empty ground to start a quarry, as near to a given column as possible.</summary>
		public static Quarry TryFind(VillageState village, int near, int digger)
		{
			// Somewhere the road already goes is best. Otherwise the road will be extended to meet it.
			(int left, int right) = Roads.Reach(village);
			if (TryFind(village, near, digger, left, right) is Quarry close)
				return close;
			// A second shaft is not worth taking land from other buildings.
			if (village.Quarries.Any(q => !q.Exhausted))
				return null;
			if (TryFind(village, near, digger, village.Left, village.Right) is Quarry far)
				return far;
			ReportCrowding(village, near);
			// More land may have a place for it next time.
			Construction.GrowClaim(village);
			return null;
		}

		/// <summary>If only the player's things keep a quarry from being dug, says so about the nearest.</summary>
		private static void ReportCrowding(VillageState village, int near)
		{
			for (int distance = 0; distance <= village.Right - village.Left; distance++) {
				foreach (int side in new[] { -1, 1 }) {
					int x = near + side * distance;
					if (x - 4 < village.Left || x + Width + 4 > village.Right || TrySite(village, x, 0, Clearance, MaxUnevenness, ignorePlayer: true) is not Quarry site)
						continue;
					Obstructions.Report(village, "QuarrySite", VillageSystem.Text("Village.TheQuarry"), new Rectangle(x - 3, site.Mouth.Y - Headroom, Width + 6, Headroom + Clearance + 1));
					return;
				}
			}
		}

		private static Quarry TryFind(VillageState village, int near, int digger, int left, int right)
		{
			// Prefer a level spot with plenty to dig.
			foreach ((int clearance, int unevenness) in new[] { (DeepClearance, 3), (Clearance, 3), (Clearance, MaxUnevenness) }) {
				for (int distance = 0; distance <= right - left; distance++) {
					foreach (int side in new[] { -1, 1 }) {
						int x = near + side * distance;
						if (x - 4 >= left && x + Width + 4 <= right && TrySite(village, x, digger, clearance, unevenness) is Quarry found)
							return found;
					}
				}
			}
			return null;
		}

#if DEBUG
		/// <summary>Counts what rules out each possible site, for the self-test.</summary>
		public static string Explain(VillageState village)
		{
			(int left, int right) = Roads.Reach(village);
			int taken = 0, uneven = 0, wet = 0, cutOff = 0;
			var blockers = new Dictionary<string, int>();
			for (int at = left + 4; at < right - Width - 4; at++) {
				int ground = Terrain.FindSurface(at, village.Hall.GroundY - 60);
				var columns = Enumerable.Range(at - 3, Width + 6);
				if (columns.Any(x => Math.Abs(x - Main.spawnTileX) < PlotFinder.SpawnClearance || village.Buildings.Any(b => x >= b.Area.Left - 1 && x <= b.Area.Right)))
					taken++;
				else if (ground < 0 || columns.Any(x => Terrain.FindSurface(x, village.Hall.GroundY - 60) < 0))
					wet++;
				else if (columns.Any(x => Math.Abs(Terrain.FindSurface(x, village.Hall.GroundY - 60) - ground) > MaxUnevenness))
					uneven++;
				else if (!village.Buildings.All(b => PlotFinder.IsRoadPossible(b.Area, new Rectangle(at - 1, ground, Width + 2, 1))))
					cutOff++;
				else {
					string blocker = null;
					foreach (int x in columns) {
						for (int y = ground - Headroom; y <= ground + Clearance && blocker == null; y++) {
							Tile tile = Main.tile[x, y];
							if (tile.LiquidAmount > 0 || tile.HasTile && !Decor.IsOurs(tile) && !CanDig(village, x, y))
								blocker = $"{(tile.HasTile ? TileID.Search.GetName(tile.TileType) : "liquid")}{(village.IsPlayerPlaced(x, y) ? "(player)" : "")}@{x},{y}";
						}
					}
					blocker ??= "nothing";
					blockers[blocker] = blockers.GetValueOrDefault(blocker) + 1;
				}
			}
			return $"{right - left} columns, {taken} taken, {wet} wet or odd, {uneven} uneven, {cutOff} cut off; rest: {string.Join(" ", blockers.Select(b => $"{b.Key}x{b.Value}"))}";
		}
#endif

		private static Quarry TrySite(VillageState village, int left, int digger, int clearance, int unevenness, bool ignorePlayer = false)
		{
			int ground = Terrain.FindSurface(left, village.Hall.GroundY - 60);
			if (ground < 0 || village.Quarries.Any(q => q.Undermines(left - 4, left + Width + 3)))
				return null;

			for (int x = left - 3; x < left + Width + 3; x++) {
				if (Math.Abs(x - Main.spawnTileX) < PlotFinder.SpawnClearance || village.Buildings.Any(b => x >= b.Area.Left - 1 && x <= b.Area.Right))
					return null;
				int surface = Terrain.FindSurface(x, village.Hall.GroundY - 60);
				if (surface < 0 || surface < ground - unevenness || surface > ground + unevenness)
					return null;
				for (int y = ground - Headroom; y <= ground + clearance; y++) {
					Tile tile = Main.tile[x, y];
					if (tile.LiquidAmount > 0 || tile.HasTile && !Decor.IsOurs(tile) && !CanDig(village, x, y) && !(ignorePlayer && village.IsPlayerPlaced(x, y)))
						return null;
				}
			}

			var quarry = new Quarry { Mouth = new Point(left, ground), Digger = digger };
			return village.Buildings.Select(b => b.Area).Concat(village.Quarries.Select(q => q.Opening)).All(a => PlotFinder.IsRoadPossible(a, quarry.Opening)) ? quarry : null;
		}

		public TagCompound Save() => new() {
			["x"] = Mouth.X,
			["y"] = Mouth.Y,
			["depth"] = Depth,
			["exhausted"] = Exhausted,
			["arrived"] = Arrived,
			["digger"] = Digger
		};

		/// <summary>Returns null for the sloping tunnels of older versions, which are abandoned.</summary>
		public static Quarry Load(TagCompound tag) => !tag.ContainsKey("depth") ? null : new() {
			Mouth = new Point(tag.GetInt("x"), tag.GetInt("y")),
			Depth = tag.GetInt("depth"),
			// Older versions stopped at the first water, or at a set depth. Those shafts can go on now.
			Exhausted = tag.ContainsKey("arrived") && tag.GetBool("exhausted"),
			Arrived = tag.GetBool("arrived"),
			Digger = tag.GetInt("digger")
		};
	}
}
