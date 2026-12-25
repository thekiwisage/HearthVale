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
	/// A long floor through the underworld, level with the doors of the ruined houses it passes and always above the lava.
	/// Its course is planned once. The work itself compares the world with the plan, so gaps and spills are put right later.
	/// </summary>
	public class Causeway
	{
		private const int HalfLength = 300;
		private const int Headroom = 6;
		private const int DoorHeight = 3;
		private const int EdgeOfWorld = 60;
		private const int FewSpills = 8;

		// Rows below the top of the underworld.
		private const int CeilingDepth = 44;
		private const int UsualDepth = 55;

		private int left;
		private int[] rows;

		/// <summary>The column it was started from, where the shaft comes down.</summary>
		public int Start { get; private set; }

		public int Left => left;
		public int Right => left + rows.Length - 1;

		public bool Covers(int x) => x >= Left && x <= Right;

		/// <summary>The row of the floor itself in a column.</summary>
		public int RowAt(int x) => rows[x - left];

		/// <summary>True for the space people need to walk along it.</summary>
		public bool IsHeadroom(int x, int y) => Covers(x) && y >= RowAt(x) - Headroom && y < RowAt(x);

		public static bool IsRuin(Tile tile) => tile.HasTile && tile.TileType is TileID.ObsidianBrick or TileID.HellstoneBrick;

		private static bool IsRuinWall(Tile tile) => tile.WallType is WallID.ObsidianBrickUnsafe or WallID.HellstoneBrickUnsafe;

		/// <summary>The front doors of ruined houses between two columns, as the floor tile beneath each and the far end of the house.</summary>
		public static List<(Point Sill, int FarEnd)> FindHouses(int first, int last)
		{
			var houses = new List<(Point, int)>();
			for (int x = first; x <= last; x++) {
				for (int y = Main.UnderworldLayer; y < Main.maxTilesY - 20; y++) {
					if (!IsDoor(x, y) || IsDoor(x, y + 1))
						continue;
					bool openLeft = !IsRuinWall(Main.tile[x - 1, y]), openRight = !IsRuinWall(Main.tile[x + 1, y]);
					if (openLeft == openRight)
						continue;
					int inward = openLeft ? 1 : -1, end = x;
					while (end + inward >= first && end + inward <= last && (IsRuinWall(Main.tile[end + inward, y - 1]) || IsRuin(Main.tile[end + inward, y - 1])))
						end += inward;
					houses.Add((new Point(x, y + 1), end));
				}
			}
			return houses;
		}

		private static bool IsDoor(int x, int y) => Main.tile[x, y].HasTile && Main.tile[x, y].TileType is TileID.ClosedDoor or TileID.OpenDoor;

		public static Causeway Plan(int start)
		{
			int first = Math.Max(EdgeOfWorld, start - HalfLength), last = Math.Min(Main.maxTilesX - EdgeOfWorld, start + HalfLength);

			// Level from one end of each house to the other. Houses standing over or under one already chosen are left out.
			var levels = new List<(int From, int To, int Row)>();
			foreach ((Point sill, int farEnd) in FindHouses(first, last)) {
				int from = Math.Min(sill.X, farEnd) - 1, to = Math.Max(sill.X, farEnd) + 1;
				if (levels.All(l => from > l.To || to < l.From))
					levels.Add((from, to, sill.Y));
			}
			levels.Sort();

			var wanted = new int[last - first + 1];
			for (int x = first; x <= last; x++) {
				int before = levels.FindLastIndex(l => l.From <= x);
				int row;
				if (levels.Count == 0)
					row = Main.UnderworldLayer + UsualDepth;
				else if (before < 0)
					row = levels[0].Row;
				else if (x <= levels[before].To || before == levels.Count - 1)
					row = levels[before].Row;
				else {
					var (a, b) = (levels[before], levels[before + 1]);
					row = (int)Math.Round(MathHelper.Lerp(a.Row, b.Row, (x - a.To) / (float)(b.From - a.To)));
				}
				wanted[x - first] = Math.Min(row, LavaSurface(x) - 1);
			}

			// Never climb faster than one tile per column, always giving way to whatever has to be higher.
			for (int i = 1; i < wanted.Length; i++)
				wanted[i] = Math.Min(wanted[i], wanted[i - 1] + 1);
			for (int i = wanted.Length - 2; i >= 0; i--)
				wanted[i] = Math.Min(wanted[i], wanted[i + 1] + 1);
			return new Causeway { left = first, rows = wanted, Start = start };
		}

		/// <summary>Top row of the open lava in a column.</summary>
		private static int LavaSurface(int x)
		{
			int air = 0;
			for (int y = Main.UnderworldLayer + CeilingDepth - Headroom; y < Main.maxTilesY - 20; y++) {
				Tile tile = Main.tile[x, y];
				if (tile.LiquidAmount > 0 && air >= Headroom)
					return y;
				air = Terrain.IsGround(tile) || tile.LiquidAmount > 0 ? 0 : air + 1;
			}
			return Main.maxTilesY;
		}

		/// <summary>The next column that needs work, going outward from the start on one side and then the other. Null when all is well.</summary>
		/// <param name="leftFirst">Which side to start with, so that two people can take one each.</param>
		public int? NextColumn(VillageState village, bool leftFirst = false)
		{
			int? right = null, left = null;
			for (int x = Start; x <= Right && right == null && !(leftFirst && left != null); x++) {
				if (Work(village, x, apply: false))
					right = x;
			}
			if (right != null && !leftFirst)
				return right;
			for (int x = Start - 1; x >= Left && left == null; x--) {
				if (Work(village, x, apply: false))
					left = x;
			}
			return left ?? right;
		}

		/// <summary>True once it can be used from end to end, apart from the odd drip of lava still to be mopped up.</summary>
		public bool IsWalkable(VillageState village) =>
			Enumerable.Range(Left, rows.Length).Count(x => Work(village, x, apply: false)) <= FewSpills
			&& Enumerable.Range(Left, rows.Length).All(x => Main.tile[x, RowAt(x)].HasTile);

		/// <summary>Clears, drains and floors one column. Returns whether there is, or was, anything to do.</summary>
		public bool Work(VillageState village, int x, bool apply)
		{
			int row = RowAt(x);
			bool needed = false;

			for (int y = Math.Min(row - Headroom, DoorTop(x)); y < row; y++) {
				Tile tile = Main.tile[x, y];
				if (Terrain.IsGround(tile) && CanClear(village, x, y)) {
					needed = true;
					if (apply)
						Construction.Dig(village, x, y);
				}
				if (tile.LiquidAmount > 0) {
					needed = true;
					if (apply)
						Drain(x, y);
				}
			}
			int above = row - Headroom - 1;
			Tile ceiling = Main.tile[x, above];
			// The stairs come down through here.
			if (IsBesideShaft(village, x) is bool isInside && isInside) {
				bool isPlug = ceiling.HasTile && ceiling.TileType == TileID.GrayBrick && !village.IsPlayerPlaced(x, above);
				if (isPlug || IsWet(x, above)) {
					needed = true;
					if (apply && isPlug)
						Construction.Dig(village, x, above);
					if (apply)
						Drain(x, above);
				}
			}
			else if (IsWet(x, above) && !village.IsPlayerPlaced(x, above) && (!ceiling.HasTile || Terrain.IsFlimsy(ceiling))) {
				needed = true;
				if (apply)
					Seal(x, above);
			}

			Tile floor = Main.tile[x, row];
			// Furniture from a ruin is not something to walk on.
			bool isClutter = floor.HasTile && !Terrain.IsGround(floor) && floor.TileType != TileID.Platforms && !Main.tileContainer[floor.TileType] && !village.IsPlayerPlaced(x, row);
			if (!floor.HasTile || Terrain.IsFlimsy(floor) || isClutter) {
				needed = true;
				if (apply) {
					if (floor.HasTile)
						Construction.Dig(village, x, row);
					Seal(x, row, TileID.ObsidianBrick);
				}
			}
			if (Terrain.IsGround(floor) && !village.IsPlayerPlaced(x, row) && !village.IsSupport(x, row) && (floor.Slope != SlopeOf(x) || floor.IsHalfBlock)) {
				needed = true;
				if (apply)
					Construction.SetSlope(x, row, SlopeOf(x));
			}
			return needed;
		}

		/// <summary>Ramps where the floor steps down to one side only.</summary>
		private SlopeType SlopeOf(int x)
		{
			int row = RowAt(x);
			bool lowerLeft = Covers(x - 1) && RowAt(x - 1) > row, lowerRight = Covers(x + 1) && RowAt(x + 1) > row;
			return lowerLeft == lowerRight ? SlopeType.Solid : lowerRight ? SlopeType.SlopeDownLeft : SlopeType.SlopeDownRight;
		}

		/// <summary>True inside a shaft, false in the column on either side of one, and null anywhere else.</summary>
		private static bool? IsBesideShaft(VillageState village, int x)
		{
			foreach (Quarry quarry in village.Quarries) {
				if (quarry.IsOpening(x))
					return x >= quarry.Mouth.X && x < quarry.Mouth.X + Quarry.Width;
			}
			return null;
		}

		/// <summary>The top row a wall has to be opened to. People stepping up need room over their heads before they are through.</summary>
		private int DoorTop(int x)
		{
			int row = RowAt(x);
			for (int side = x - 1; side <= x + 1; side++) {
				if (Covers(side))
					row = Math.Min(row, RowAt(side));
			}
			return row - DoorHeight;
		}

		// The walls of a ruin are opened no higher than a door.
		private bool CanClear(VillageState village, int x, int y) =>
			!village.IsPlayerPlaced(x, y) && !village.IsSupport(x, y) && (IsHellish(Main.tile[x, y])
			// Older versions bricked up the sides of the shaft even here.
			|| Main.tile[x, y].TileType == TileID.GrayBrick && IsBesideShaft(village, x) != null || IsRuin(Main.tile[x, y]) && y >= DoorTop(x));

		private static bool IsHellish(Tile tile) =>
			Terrain.IsNatural(tile) || tile.TileType is TileID.Ash or TileID.AshGrass or TileID.Hellstone or TileID.Obsidian;

		public static bool IsWet(int x, int y) => Main.tile[x, y].LiquidAmount > 0 && !Terrain.IsGround(Main.tile[x, y]);

		public static void Drain(int x, int y)
		{
			Main.tile[x, y].LiquidAmount = 0;
			Construction.Sync(x, y);
		}

		/// <summary>Bricks up one tile against whatever would flow through it. Anything that stands there already is only drained.</summary>
		public static void Seal(int x, int y, ushort type = TileID.GrayBrick)
		{
			Tile tile = Main.tile[x, y];
			if (tile.HasTile && !Terrain.IsFlimsy(tile) && !Terrain.IsGround(tile)) {
				Drain(x, y);
				return;
			}
			tile.LiquidAmount = 0;
			WorldGen.PlaceTile(x, y, type, mute: true, forced: true);
			Construction.Square(x, y);
			Construction.Sync(x, y);
		}

		/// <summary>Places for the feet from one column to another.</summary>
		public List<Vector2> Way(int from, int to)
		{
			var way = new List<Vector2>();
			for (int x = from; x != to; x += Math.Sign(to - from))
				way.Add(Feet(x));
			way.Add(Feet(to));
			return way;
		}

		private Vector2 Feet(int x) => new(x * 16 + 8, RowAt(x) * 16);

		public TagCompound Save() => new() { ["left"] = left, ["rows"] = rows, ["start"] = Start };

		public static Causeway Load(TagCompound tag) => new() { left = tag.GetInt("left"), rows = tag.GetIntArray("rows"), Start = tag.GetInt("start") };
	}
}
