using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>Furniture position within a blueprint. X and Y are the tile Terraria's placement code expects.</summary>
	public readonly record struct Furnishing(int X, int Y, ushort Tile);

	/// <summary>
	/// A building drawn as text, one character per tile. The last row is the floor and sits level with the ground.
	/// B = stone brick, R = roof, F = floor, w = wood wall, g = window, D = doorway, . = open air
	/// </summary>
	public class Blueprint
	{
		public static readonly Blueprint Hall = new(
			new[] {
				"...........RRR...........",
				".........RRRRRRR.........",
				".......RRRwwwwwRRR.......",
				".....RRRwwwwwwwwwRRR.....",
				"...RRRwwwwwwwwwwwwwRRR...",
				".RRRwwwwwwwwwwwwwwwwwRRR.",
				"RRBwwwwwwwwwwwwwwwwwwwBRR",
				"..BwwwwwggwwwwwggwwwwwB..",
				"..BwwwwwggwwwwwggwwwwwB..",
				"..DwwwwwwwwwwwwwwwwwwwD..",
				"..DwwwwwwwwwwwwwwwwwwwD..",
				"..DwwwwwwwwwwwwwwwwwwwD..",
				"FFFFFFFFFFFFFFFFFFFFFFFFF"
			},
			// No seating on purpose: a chair would make this valid housing and
			// the Guide or Merchant would move in.
			new Furnishing[] {
				new(2, 11, TileID.ClosedDoor),
				new(22, 11, TileID.ClosedDoor),
				new(4, 11, TileID.WorkBenches),
				new(6, 11, TileID.Anvils),
				new(9, 11, TileID.Tables),
				new(13, 11, TileID.Fireplace),
				new(17, 11, TileID.Bookcases),
				new(5, 8, TileID.Torches),
				new(12, 8, TileID.Torches),
				new(19, 8, TileID.Torches),
				new(7, 4, TileID.Banners),
				new(17, 4, TileID.Banners)
			});

		private readonly string[] rows;

		public IReadOnlyList<Furnishing> Furnishings { get; }
		public int Width => rows[0].Length;
		public int Height => rows.Length;

		public Blueprint(string[] rows, Furnishing[] furnishings)
		{
			this.rows = rows;
			Furnishings = furnishings;
		}

		/// <summary>Throws if the drawing is malformed, so a typo fails when the mod loads and not mid world generation.</summary>
		public void Validate()
		{
			foreach (string row in rows) {
				if (row.Length != Width)
					throw new InvalidOperationException($"Blueprint row '{row}' is {row.Length} wide, expected {Width}.");
				foreach (char c in row) {
					if (!"BRFwgD.".Contains(c))
						throw new InvalidOperationException($"Unknown blueprint character '{c}'.");
				}
			}
		}

		/// <summary>Places the whole building at once. The caller must have levelled the ground first.</summary>
		public void PlaceAll(int left, int top)
		{
			for (int y = 0; y < Height; y++) {
				for (int x = 0; x < Width; x++) {
					Tile tile = Main.tile[left + x, top + y];
					tile.ClearEverything();
					switch (rows[y][x]) {
						case 'B': SetTile(tile, TileID.GrayBrick); break;
						case 'R': SetTile(tile, TileID.BorealWood); break;
						case 'F': SetTile(tile, TileID.WoodBlock); break;
						case 'w': tile.WallType = WallID.Wood; break;
						case 'g': tile.WallType = WallID.Glass; break;
					}
				}
			}

			WorldGen.RangeFrame(left - 1, top - 1, left + Width, top + Height);

			foreach (Furnishing f in Furnishings) {
				// PlaceTile handles doors and torches, but for some furniture (the fireplace) it
				// reports success without placing anything, so look at the tile itself.
				WorldGen.PlaceTile(left + f.X, top + f.Y, f.Tile, mute: true);
				Tile placed = Main.tile[left + f.X, top + f.Y];
				if (!placed.HasTile || placed.TileType != f.Tile)
					WorldGen.PlaceObject(left + f.X, top + f.Y, f.Tile, mute: true);
			}
		}

		private static void SetTile(Tile tile, ushort type)
		{
			tile.HasTile = true;
			tile.TileType = type;
		}
	}
}
