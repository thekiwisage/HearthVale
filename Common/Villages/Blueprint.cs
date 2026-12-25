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
	public readonly record struct Furnishing(int X, int Y, ushort Tile, int Direction = 0, int Style = 0);

	/// <summary>
	/// A building drawn as text, one character per tile. The floor is the row that starts with F, level with the ground.
	/// Any rows below it are a cellar, where . means earth to be left alone.
	/// B stone brick, R roof, W timber, F floor, P platform, I beam, w wood wall, s stone wall, g window, D doorway, . open air.
	/// Villagers walk through buildings to get around, so every one needs a way through at ground level.
	/// </summary>
	public class Blueprint
	{
		/// <summary>What each letter of a drawing is made of in one age.</summary>
		private record Style(ushort Brick, ushort Roof, ushort Timber, ushort Floor, ushort WoodWall, ushort StoneWall);

		// Has to come before the blueprints, which look things up here as they are made.
		private static readonly Style[] Styles = {
			new(TileID.GrayBrick, TileID.BorealWood, TileID.WoodBlock, TileID.WoodBlock, WallID.Wood, WallID.GrayBrick),
			new(TileID.StoneSlab, TileID.RedBrick, TileID.GrayBrick, TileID.StoneSlab, WallID.GrayBrick, WallID.StoneSlab),
			new(TileID.IronBrick, TileID.BlueDynastyShingles, TileID.StoneSlab, TileID.DynastyWood, WallID.StoneSlab, WallID.IronBrick),
			new(TileID.MarbleBlock, TileID.RedDynastyShingles, TileID.MarbleBlock, TileID.GoldBrick, WallID.MarbleBlock, WallID.MarbleBlock)
		};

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

		/// <summary>Everything the village builds after the hall, in order. Most bring a resident.</summary>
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

			new Blueprint(Storehouse.Plan, 70, 20, null, new[] {
					"......RRRRR......",
					"...RRRRRRRRRRR...",
					".RRRwwwwwwwwwRRR.",
					"RRBwwwwwwwwwwwBRR",
					"..BwwwwwwwwwwwB..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"FFFFFFFFFFFFFFFFF"
				},
				new(2, 7, TileID.ClosedDoor), new(14, 7, TileID.ClosedDoor),
				new(4, 7, TileID.Containers), new(8, 7, TileID.Containers, Style: 5), new(11, 7, TileID.Containers, Style: 5),
				new(4, 4, TileID.Torches), new(12, 4, TileID.Torches)),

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
				new(5, 4, TileID.Banners), new(11, 4, TileID.Banners)),

			new Blueprint("Guildhall", 100, 90, Profession.Adventurer, new[] {
					"......RRR......",
					"....RRRRRRR....",
					"..RRRwwwwwRRR..",
					"RRBwwwwwwwwwBRR",
					"..BwwgwwwgwwB..",
					"..DwwwwwwwwwD..",
					"..DwwwwwwwwwD..",
					"..DwwwwwwwwwD..",
					"FFFFFFFFFFFFFFF"
				},
				new(2, 7, TileID.ClosedDoor), new(12, 7, TileID.ClosedDoor),
				new(5, 7, TileID.Beds), new(9, 7, TileID.Tables), new(11, 7, TileID.Chairs, -1),
				new(4, 3, TileID.Banners), new(10, 3, TileID.Banners), new(7, 5, TileID.Torches)),

			new Blueprint("University", 120, 200, Profession.Scholar, new[] {
					".......RRR.......",
					".....RRRRRRR.....",
					"...RRRsssssRRR...",
					".RRRsssssssssRRR.",
					"RRBsssssssssssBRR",
					"..BssgsssssgssB..",
					"..BsssssssssssB..",
					"..DsssssssssssD..",
					"..DsssssssssssD..",
					"..DsssssssssssD..",
					"FFFFFFFFFFFFFFFFF"
				},
				new(2, 9, TileID.ClosedDoor), new(14, 9, TileID.ClosedDoor),
				new(4, 9, TileID.Bookcases), new(6, 9, TileID.Chairs, 1), new(8, 9, TileID.Tables), new(11, 9, TileID.Beds),
				new(6, 2, TileID.Banners), new(10, 2, TileID.Banners), new(4, 5, TileID.Torches), new(12, 5, TileID.Torches))
		};

		/// <summary>Two rooms for Terraria's own townsfolk, one above the other. Built as they are needed, any number of times.</summary>
		private static readonly Blueprint Guesthouse = new(Guests.Plan, 80, 30, null, new[] {
				"......RRR......",
				"....RRRRRRR....",
				"..RRRwwwwwRRR..",
				"RRWwwwwwwwwwWRR",
				"..WwwgwwwgwwW..",
				"..WwwwwwwwwwW..",
				"..WwwwwwwwwwW..",
				"..WWWWWWWWPPW..",
				"..WwwgwwwgwwW..",
				"..DwwwwwwwwwD..",
				"..DwwwwwwwwwD..",
				"..DwwwwwwwwwD..",
				"FFFFFFFFFFFFFFF"
			},
			new(2, 11, TileID.ClosedDoor), new(12, 11, TileID.ClosedDoor),
			new(4, 11, TileID.Beds), new(7, 11, TileID.Chairs, 1), new(8, 11, TileID.WorkBenches), new(7, 9, TileID.Torches),
			new(3, 6, TileID.WorkBenches), new(5, 6, TileID.Chairs, -1), new(7, 6, TileID.Beds), new(7, 4, TileID.Torches));

		/// <summary>
		/// Second storeys and cellars, in the order they are added. The ground floor must match the version before it, apart
		/// from hatches in the floor, because people go on living and storing things there while the work is done.
		/// Hatches are two wide, since players do not fit through one.
		/// </summary>
		private static readonly IReadOnlyList<Blueprint> Enlarged = new[] {
			new Blueprint("Cottage2", 90, 50, Profession.Adventurer, new[] {
					".....RRR.....",
					"...RRRwRRR...",
					".RRRwwwwwRRR.",
					"RRWwwwwwwwWRR",
					"..WwgwwwgwW..",
					"..WwwwwwwwW..",
					"..WwwwwwwwW..",
					"..WWWWWWPPW..",
					"..WwwgggwwW..",
					"..DwwwwwwwD..",
					"..DwwwwwwwD..",
					"..DwwwwwwwD..",
					"FFFFFFFFFFFFF"
				},
				new(2, 11, TileID.ClosedDoor), new(10, 11, TileID.ClosedDoor),
				new(5, 11, TileID.Beds), new(8, 11, TileID.Chairs, -1), new(4, 9, TileID.Torches),
				new(5, 6, TileID.Beds), new(6, 4, TileID.Torches)),

			new Blueprint("Storehouse2", 120, 60, null, new[] {
					"......RRRRR......",
					"...RRRRRRRRRRR...",
					".RRRwwwwwwwwwRRR.",
					"RRBwwwwwwwwwwwBRR",
					"..BwwwgwwwgwwwB..",
					"..BwwwwwwwwwwwB..",
					"..BwwwwwwwwwwwB..",
					"..BFFFFPPFFFFFB..",
					"..BwwwwwwwwwwwB..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"FFFFFFFFFFFFFFFFF"
				},
				new(2, 11, TileID.ClosedDoor), new(14, 11, TileID.ClosedDoor),
				new(4, 11, TileID.Containers), new(8, 11, TileID.Containers, Style: 5), new(11, 11, TileID.Containers, Style: 5),
				new(4, 8, TileID.Torches), new(12, 8, TileID.Torches),
				new(4, 6, TileID.Containers, Style: 5), new(10, 6, TileID.Containers, Style: 5), new(8, 4, TileID.Torches)),

			new Blueprint("Lodge2", 50, 120, Profession.Quarrier, new[] {
					"..B.B.B.B.B.B..",
					"..BBBBBBBBBBB..",
					"..BsssssssssB..",
					"..BssgsssgssB..",
					"..BsssssssssB..",
					"..BBBBBBPPBBB..",
					"..BsssssssssB..",
					"..BssgsssgssB..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"FFFFFFFFFFFFFFF"
				},
				new(2, 10, TileID.ClosedDoor), new(12, 10, TileID.ClosedDoor),
				new(5, 10, TileID.Furnaces), new(8, 10, TileID.WorkBenches), new(10, 10, TileID.Chairs, -1),
				new(4, 8, TileID.Torches), new(10, 8, TileID.Torches),
				new(5, 4, TileID.Beds), new(7, 2, TileID.Torches)),

			new Blueprint("Smithy2", 40, 120, Profession.Guard, new[] {
					"......RRR......",
					"....RRRRRRR....",
					"..RRRsssssRRR..",
					"RRBsssssssssBRR",
					"..BssgsssgssB..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"..DsssssssssD..",
					"FFFFFFFFFFPPFFF",
					"..BsssssssssB..",
					"..BsssssssssB..",
					"..BsssssssssB..",
					"..BsssssssssB..",
					"..BBBBBBBBBBB.."
				},
				new(2, 7, TileID.ClosedDoor), new(12, 7, TileID.ClosedDoor),
				new(5, 7, TileID.Furnaces), new(7, 7, TileID.Anvils), new(10, 7, TileID.Chairs, -1),
				new(4, 5, TileID.Torches), new(10, 5, TileID.Torches),
				new(5, 12, TileID.Beds), new(9, 12, TileID.Beds), new(4, 10, TileID.Torches), new(9, 10, TileID.Torches)),

			new Blueprint("Farmstead2", 130, 50, Profession.Farmer, new[] {
					".......RRR.......",
					".....RRRRRRR.....",
					"...RRRwwwwwRRR...",
					".RRRwwwwwwwwwRRR.",
					"RRWwwwwwwwwwwwWRR",
					"..WwwgwwwwwgwwW..",
					"..WwwwwwwwwwwwW..",
					"..WwwwwwwwwwwwW..",
					"..WWWWWWPPWWWWW..",
					"..WwwgwwwwwgwwW..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"FFFFFFFFFFFFFFFFF"
				},
				new(2, 12, TileID.ClosedDoor), new(14, 12, TileID.ClosedDoor),
				new(5, 12, TileID.Beds), new(8, 12, TileID.Chairs, 1), new(10, 12, TileID.Tables),
				new(4, 10, TileID.Torches), new(12, 10, TileID.Torches),
				new(5, 7, TileID.Beds), new(11, 7, TileID.Beds), new(8, 5, TileID.Torches)),

			new Blueprint("Guildhall2", 60, 110, Profession.Adventurer, new[] {
					"......RRR......",
					"....RRRRRRR....",
					"..RRRwwwwwRRR..",
					"RRBwwwwwwwwwBRR",
					"..BwwgwwwgwwB..",
					"..DwwwwwwwwwD..",
					"..DwwwwwwwwwD..",
					"..DwwwwwwwwwD..",
					"FFFFFFFFFFPPFFF",
					"..BsssssssssB..",
					"..BsssssssssB..",
					"..BsssssssssB..",
					"..BsssssssssB..",
					"..BBBBBBBBBBB.."
				},
				new(2, 7, TileID.ClosedDoor), new(12, 7, TileID.ClosedDoor),
				new(5, 7, TileID.Beds), new(9, 7, TileID.Tables), new(11, 7, TileID.Chairs, -1),
				new(4, 3, TileID.Banners), new(10, 3, TileID.Banners), new(7, 5, TileID.Torches),
				new(5, 12, TileID.Beds), new(9, 12, TileID.Beds), new(7, 10, TileID.Torches)),

			new Blueprint("Storehouse3", 60, 160, null, new[] {
					"......RRRRR......",
					"...RRRRRRRRRRR...",
					".RRRwwwwwwwwwRRR.",
					"RRBwwwwwwwwwwwBRR",
					"..BwwwgwwwgwwwB..",
					"..BwwwwwwwwwwwB..",
					"..BwwwwwwwwwwwB..",
					"..BFFFFPPFFFFFB..",
					"..BwwwwwwwwwwwB..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"..DwwwwwwwwwwwD..",
					"FFFFFFPPFFFFFFFFF",
					"..BsssssssssssB..",
					"..BsssssssssssB..",
					"..BsssssssssssB..",
					"..BsssssssssssB..",
					"..BBBBBBBBBBBBB.."
				},
				new(2, 11, TileID.ClosedDoor), new(14, 11, TileID.ClosedDoor),
				new(4, 11, TileID.Containers), new(8, 11, TileID.Containers, Style: 5), new(11, 11, TileID.Containers, Style: 5),
				new(4, 8, TileID.Torches), new(12, 8, TileID.Torches),
				new(4, 6, TileID.Containers, Style: 5), new(10, 6, TileID.Containers, Style: 5), new(8, 4, TileID.Torches),
				new(4, 16, TileID.Containers, Style: 5), new(9, 16, TileID.Containers, Style: 5), new(12, 16, TileID.Containers, Style: 5),
				new(4, 14, TileID.Torches), new(12, 14, TileID.Torches)),

			new Blueprint("Hall2", 60, 140, Profession.Woodcutter, new[] {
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
					"FFFFFFFFFFFFFFFFFFFFPPFFF",
					"..BsssssssssssssssssssB..",
					"..BsssssssssssssssssssB..",
					"..BsssssssssssssssssssB..",
					"..BsssssssssssssssssssB..",
					"..BBBBBBBBBBBBBBBBBBBBB.."
				},
				new(2, 11, TileID.ClosedDoor), new(22, 11, TileID.ClosedDoor),
				new(4, 11, TileID.WorkBenches), new(6, 11, TileID.Anvils),
				new(9, 11, TileID.Tables), new(11, 11, TileID.Chairs, -1),
				new(13, 11, TileID.Fireplace), new(17, 11, TileID.Bookcases), new(19, 11, TileID.Chairs, -1),
				new(5, 8, TileID.Torches), new(12, 8, TileID.Torches), new(19, 8, TileID.Torches),
				new(7, 4, TileID.Banners), new(17, 4, TileID.Banners),
				new(5, 16, TileID.Beds), new(10, 16, TileID.Beds), new(15, 16, TileID.Beds),
				new(4, 14, TileID.Torches), new(12, 14, TileID.Torches), new(18, 14, TileID.Torches)),

			new Blueprint("Chapel2", 40, 160, null, new[] {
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
					"FFFFFFFFFFFFPPFFF",
					"..BsssssssssssB..",
					"..BsssssssssssB..",
					"..BsssssssssssB..",
					"..BsssssssssssB..",
					"..BBBBBBBBBBBBB.."
				},
				new(2, 10, TileID.ClosedDoor), new(14, 10, TileID.ClosedDoor),
				new(5, 10, TileID.Chairs, 1), new(7, 10, TileID.Chairs, 1), new(10, 10, TileID.Tables), new(12, 10, TileID.Chairs, -1),
				new(4, 8, TileID.Torches), new(12, 8, TileID.Torches), new(8, 7, TileID.Torches),
				new(5, 4, TileID.Banners), new(11, 4, TileID.Banners),
				new(5, 15, TileID.Statues), new(9, 15, TileID.Beds), new(7, 13, TileID.Torches))
		};

		public static readonly IReadOnlyDictionary<string, Blueprint> All = GrowthOrder.Prepend(Hall).Append(Guesthouse).Concat(Enlarged).ToDictionary(b => b.Key);

		/// <summary>Which buildings are enlarged, and to what level, in order.</summary>
		public static readonly IReadOnlyList<(string Plan, int Level)> Enlargements = Enlarged.Select(b => (b.Key[..^1], b.Key[^1] - '0')).ToArray();


		private static readonly Dictionary<(string, int), Blueprint> restyled = new();
		private int style;

		public static Blueprint Of(string plan, int level, int style = 0)
		{
			string key = level > 1 ? plan + level : plan;
			if (style <= 0)
				return All[key];
			if (!restyled.TryGetValue((key, style), out Blueprint print)) {
				print = (Blueprint)All[key].MemberwiseClone();
				print.style = Math.Min(style, Styles.Length - 1);
				restyled[(key, style)] = print;
			}
			return print;
		}

		/// <summary>The same building in the materials of an earlier age.</summary>
		private IEnumerable<Blueprint> Earlier => Enumerable.Range(0, style).Select(s => {
			var print = (Blueprint)MemberwiseClone();
			print.style = s;
			return print;
		});

		private Blueprint[] earlier;

		/// <summary>True for a block or a wall that an earlier age would have had in this place.</summary>
		public bool IsOutdated(int x, int y, Tile tile, out bool isWall)
		{
			isWall = false;
			if (style == 0 || IsEarth(x, y))
				return false;
			earlier ??= Earlier.ToArray();
			if (tile.HasTile && TileAt(x, y) is int wanted and >= 0 && tile.TileType != wanted && earlier.Any(e => e.TileAt(x, y) == tile.TileType))
				return true;
			isWall = WallAt(x, y) != WallID.None && tile.WallType != WallAt(x, y) && earlier.Any(e => e.WallAt(x, y) == tile.WallType);
			return isWall;
		}

		/// <summary>True for what is paid for in stone rather than wood.</summary>
		public static bool IsStonework(int tile) => tile >= 0 && tile is not (TileID.BorealWood or TileID.WoodBlock or TileID.DynastyWood or TileID.Platforms or TileID.WoodenBeam);

		private readonly string[] rows;

		public string Key { get; }
		public int Wood { get; }
		public int Stone { get; }
		/// <summary>Who moves in when it is finished, if anyone.</summary>
		public Profession? Resident { get; }
		public IReadOnlyList<Furnishing> Furnishings { get; }
		public int Width => rows[0].Length;
		public int Height => rows.Length;

		/// <summary>The row of the ground floor. Those after it are the cellar.</summary>
		public int Floor { get; }

		/// <summary>True for earth around a cellar, which is no part of the building.</summary>
		public bool IsEarth(int x, int y) => y > Floor && rows[y][x] == '.';

		private Blueprint(string key, int wood, int stone, Profession? resident, string[] rows, params Furnishing[] furnishings)
		{
			Key = key;
			Wood = wood;
			Stone = stone;
			Resident = resident;
			this.rows = rows;
			Floor = Array.FindIndex(rows, r => r.StartsWith('F'));
			Furnishings = furnishings.Concat(HatchRopes(furnishings)).ToArray();
		}

		/// <summary>The row of the highest floor with a hatch in it, or of the ground floor if there is none above.</summary>
		public int UpperFloor => Enumerable.Range(0, Floor).Where(row => HatchIn(row) >= 0).DefaultIfEmpty(Floor).First();

		/// <summary>The two columns of the hatch in a floor, as the left one, or -1 if it has none.</summary>
		private int HatchIn(int row) => rows[row].Count(c => c == 'P') == 2 ? rows[row].IndexOf("PP") : -1;

		/// <summary>The left column of the hatch that leads to whatever stands on a floor, or -1 if it is on the ground floor.</summary>
		public int HatchTo(Furnishing f) => f.Y + 1 == Floor ? -1 : HatchIn(f.Y < Floor ? f.Y + 1 : Floor);

		/// <summary>A rope below each hatch, on whichever side leaves the longer climb clear.</summary>
		private List<Furnishing> HatchRopes(Furnishing[] furnishings)
		{
			var ropes = new List<Furnishing>();
			for (int row = 0; row < rows.Length; row++) {
				int hatch = HatchIn(row);
				if (hatch < 0)
					continue;
				int Clear(int x)
				{
					int y = row + 1;
					while (y < rows.Length && TileAt(x, y) < 0 && !furnishings.Any(f => Covers(f, x, y)))
						y++;
					return y - row - 1;
				}
				int column = Clear(hatch) > Clear(hatch + 1) ? hatch : hatch + 1;
				for (int i = 1; i <= Clear(column); i++)
					ropes.Add(new Furnishing(column, row + i, TileID.Rope));
			}
			return ropes;
		}

		/// <summary>Whether a piece of furniture takes up this tile.</summary>
		public static bool Covers(Furnishing f, int x, int y)
		{
			(int left, int right, int height) = f.Tile switch {
				TileID.Beds => (1, 2, 2),
				TileID.Tables or TileID.Furnaces or TileID.Fireplace or TileID.Kegs => (1, 1, 2),
				TileID.Containers or TileID.Anvils => (0, 1, 2),
				TileID.WorkBenches => (0, 1, 1),
				TileID.Chairs => (0, 0, 2),
				_ => (0, 0, 1)
			};
			return x >= f.X - left && x <= f.X + right && y <= f.Y && y > f.Y - height;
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
			'B' => Styles[style].Brick,
			'R' => Styles[style].Roof,
			'W' => Styles[style].Timber,
			'F' => Styles[style].Floor,
			'P' => TileID.Platforms,
			'I' => TileID.WoodenBeam,
			_ => -1
		};

		/// <summary>Wall wanted at this position, or 0 for none.</summary>
		public ushort WallAt(int x, int y) => rows[y][x] switch {
			'w' => Styles[style].WoodWall,
			's' => Styles[style].StoneWall,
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
			if (f.Tile == TileID.Containers) {
				WorldGen.PlaceChest(x, y, f.Tile, style: f.Style);
				return IsFurnished(building, f);
			}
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
