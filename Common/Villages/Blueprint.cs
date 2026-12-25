using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Furniture position within a blueprint. X and Y are the tile Terraria's placement code expects.
	/// Direction matters only for chairs: -1 faces left, 1 faces right.
	/// </summary>
	public readonly record struct Furnishing(int X, int Y, ushort Tile, int Direction = 0);

	/// <summary>
	/// A building drawn as text, one character per tile. The last row is the floor and sits level with the ground.
	/// B stone brick, R roof, W timber, F floor, P platform, I beam, w wood wall, s stone wall, g window, D doorway, . open air.
	/// Villagers walk through buildings to get around, so every one needs a way through at ground level.
	/// </summary>
	public class Blueprint
	{
		public static readonly Blueprint Hall = new("Hall", 0, 0, Profession.Reeve, new[] {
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
			new(2, 11, TileID.ClosedDoor), new(22, 11, TileID.ClosedDoor),
			new(4, 11, TileID.WorkBenches), new(6, 11, TileID.Anvils),
			new(9, 11, TileID.Tables), new(11, 11, TileID.Chairs, -1),
			new(13, 11, TileID.Fireplace), new(17, 11, TileID.Bookcases), new(19, 11, TileID.Chairs, -1),
			new(5, 8, TileID.Torches), new(12, 8, TileID.Torches), new(19, 8, TileID.Torches),
			new(7, 4, TileID.Banners), new(17, 4, TileID.Banners));

		/// <summary>Everything the village builds after the hall, in order. Each building brings one resident.</summary>
		public static readonly IReadOnlyList<Blueprint> GrowthOrder = new[] {
			new Blueprint("Cottage", 60, 20, Profession.Woodcutter, new[] {
					".....RRR.....",
					"...RRRwRRR...",
					".RRRwwwwwRRR.",
					"RRWwwwwwwwWRR",
					"..WwwgggwwW..",
					"..DwwwwwwwD..",
					"..DwwwwwwwD..",
					"..DwwwwwwwD..",
					"FFFFFFFFFFFFF"
				},
				new(2, 7, TileID.ClosedDoor), new(10, 7, TileID.ClosedDoor),
				new(5, 7, TileID.Beds), new(8, 7, TileID.Chairs, -1), new(4, 5, TileID.Torches)),

			new Blueprint("Lodge", 40, 80, Profession.Quarrier, new[] {
					"..B.B.B.B.B.B..",
					"..BBBBBBBBBBB..",
					"..BsssssssssB..",
					"..BssgsssgssB..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"FFFFFFFFFFFFFFF"
				},
				new(2, 6, TileID.ClosedDoor), new(12, 6, TileID.ClosedDoor),
				new(5, 6, TileID.Furnaces), new(8, 6, TileID.WorkBenches), new(10, 6, TileID.Chairs, -1),
				new(4, 4, TileID.Torches), new(10, 4, TileID.Torches)),

			new Blueprint("Farmstead", 110, 30, Profession.Farmer, new[] {
					".......RRR.......",
					".....RRRRRRR.....",
					"...RRRwwwwwRRR...",
					".RRRwwwwwwwwwRRR.",
					"RRWwwwwwwwwwwwWRR",
					"..WwwgwwwwwgwwW..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"FFFFFFFFFFFFFFFFF"
				},
				new(2, 8, TileID.ClosedDoor), new(14, 8, TileID.ClosedDoor),
				new(5, 8, TileID.Beds), new(8, 8, TileID.Chairs, 1), new(10, 8, TileID.Tables),
				new(4, 6, TileID.Torches), new(12, 6, TileID.Torches)),

			new Blueprint("Market", 80, 30, Profession.Merchant, new[] {
					"..RRRRRRRRR..",
					".RRRRRRRRRRR.",
					"RRwwwwwwwwwRR",
					"..IwwwwwwwI..",
					"..IwwwwwwwI..",
					"..IwwwwwwwI..",
					"FFFFFFFFFFFFF"
				},
				new(5, 5, TileID.Tables), new(7, 5, TileID.Chairs, -1), new(6, 3, TileID.Torches),
				new(3, 2, TileID.Banners), new(9, 2, TileID.Banners)),

			new Blueprint("Smithy", 60, 120, Profession.Blacksmith, new[] {
					"......RRR......",
					"....RRRRRRR....",
					"..RRRsssssRRR..",
					"RRBsssssssssBRR",
					"..BssgsssgssB..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"FFFFFFFFFFFFFFF"
				},
				new(2, 7, TileID.ClosedDoor), new(12, 7, TileID.ClosedDoor),
				new(5, 7, TileID.Furnaces), new(7, 7, TileID.Anvils), new(10, 7, TileID.Chairs, -1),
				new(4, 5, TileID.Torches), new(10, 5, TileID.Torches)),

			new Blueprint("Watchtower", 60, 180, Profession.Guard, new[] {
					"B.B.B.B.B.B",
					"BBBBBBBBBBB",
					".BsssssssB.",
					".BssgsgssB.",
					".BsssssssB.",
					".BPPPPPPPB.",
					".BsssssssB.",
					".BssgsgssB.",
					".BsssssssB.",
					".BPPPPPPPB.",
					".DsssssssD.",
					".DsssssssD.",
					".DsssssssD.",
					"FFFFFFFFFFF"
				},
				new(1, 12, TileID.ClosedDoor), new(9, 12, TileID.ClosedDoor),
				new(3, 12, TileID.WorkBenches), new(6, 12, TileID.Chairs, -1),
				new(3, 7, TileID.Torches), new(7, 7, TileID.Torches), new(5, 11, TileID.Torches),
				new(3, 2, TileID.Banners), new(7, 2, TileID.Banners)),

			new Blueprint("Chapel", 100, 220, Profession.Priest, new[] {
					"........B........",
					".......BBB.......",
					".....BBBsBBB.....",
					"...BBBsssssBBB...",
					"..BBsssssssssBB..",
					"..BsssssssssssB..",
					"..BsgsgsssgsgsB..",
					"..BsgsgsssgsgsB..",
					"..DsssssssssssD..",
					"..DsssssssssssD..",
					"..DsssssssssssD..",
					"FFFFFFFFFFFFFFFFF"
				},
				new(2, 10, TileID.ClosedDoor), new(14, 10, TileID.ClosedDoor),
				new(5, 10, TileID.Chairs, 1), new(7, 10, TileID.Chairs, 1), new(10, 10, TileID.Tables), new(12, 10, TileID.Chairs, -1),
				new(4, 8, TileID.Torches), new(12, 8, TileID.Torches), new(8, 7, TileID.Torches),
				new(5, 4, TileID.Banners), new(11, 4, TileID.Banners))
		};

		public static readonly IReadOnlyDictionary<string, Blueprint> All = GrowthOrder.Prepend(Hall).ToDictionary(b => b.Key);

		private readonly string[] rows;

		public string Key { get; }
		public int Wood { get; }
		public int Stone { get; }
		public Profession Resident { get; }
		public IReadOnlyList<Furnishing> Furnishings { get; }
		public int Width => rows[0].Length;
		public int Height => rows.Length;

		private Blueprint(string key, int wood, int stone, Profession resident, string[] rows, params Furnishing[] furnishings)
		{
			Key = key;
			Wood = wood;
			Stone = stone;
			Resident = resident;
			this.rows = rows;
			Furnishings = furnishings;
		}

		/// <summary>Throws if a drawing is malformed, so a typo fails when the mod loads and not mid-construction.</summary>
		public void Validate()
		{
			foreach (string row in rows) {
				if (row.Length != Width)
					throw new InvalidOperationException($"{Key}: row '{row}' is {row.Length} wide, expected {Width}.");
				foreach (char c in row) {
					if (!"BRWFPIwsgD.".Contains(c))
						throw new InvalidOperationException($"{Key}: unknown blueprint character '{c}'.");
				}
			}
			foreach (Furnishing f in Furnishings) {
				if (TileAt(f.X, f.Y) >= 0)
					throw new InvalidOperationException($"{Key}: furnishing at {f.X},{f.Y} is inside a block.");
			}
		}

		/// <summary>Block wanted at this position, or -1 for none.</summary>
		public int TileAt(int x, int y) => rows[y][x] switch {
			'B' => TileID.GrayBrick,
			'R' => TileID.BorealWood,
			'W' or 'F' => TileID.WoodBlock,
			'P' => TileID.Platforms,
			'I' => TileID.WoodenBeam,
			_ => -1
		};

		/// <summary>Wall wanted at this position, or 0 for none.</summary>
		public ushort WallAt(int x, int y) => rows[y][x] switch {
			'w' => WallID.Wood,
			's' => WallID.GrayBrick,
			'g' => WallID.Glass,
			_ => WallID.None
		};

		public static bool IsFurnished(Building building, Furnishing f)
		{
			Tile tile = Main.tile[building.Position.X + f.X, building.Position.Y + f.Y];
			return tile.HasTile && (tile.TileType == f.Tile || f.Tile == TileID.ClosedDoor && tile.TileType == TileID.OpenDoor);
		}

		public static bool Furnish(Building building, Furnishing f)
		{
			int x = building.Position.X + f.X, y = building.Position.Y + f.Y;
			// PlaceTile handles doors and torches, but for some furniture (the fireplace) it
			// reports success without placing anything, so look at the tile itself.
			if (f.Direction == 0)
				WorldGen.PlaceTile(x, y, f.Tile, mute: true);
			if (!IsFurnished(building, f))
				WorldGen.PlaceObject(x, y, f.Tile, mute: true, direction: f.Direction == 0 ? -1 : f.Direction);
			return IsFurnished(building, f);
		}

		/// <summary>Places the whole building at once, for world generation. The ground must already be level.</summary>
		public static void PlaceAll(Building building)
		{
			Blueprint plan = building.Blueprint;
			for (int y = 0; y < plan.Height; y++) {
				for (int x = 0; x < plan.Width; x++) {
					Tile tile = Main.tile[building.Position.X + x, building.Position.Y + y];
					tile.ClearEverything();
					tile.WallType = plan.WallAt(x, y);
					if (plan.TileAt(x, y) is int type and >= 0) {
						tile.HasTile = true;
						tile.TileType = (ushort)type;
					}
				}
			}

			WorldGen.RangeFrame(building.Area.Left - 1, building.Area.Top - 1, building.Area.Right, building.Area.Bottom);
			foreach (Furnishing f in plan.Furnishings)
				Furnish(building, f);
		}
	}
}
