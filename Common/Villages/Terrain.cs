using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ObjectData;

namespace HearthVale.Common.Villages
{
	/// <summary>Tells the land apart from things people built.</summary>
	public static class Terrain
	{
		// Stone slabs are the village's own paving, which it may lift again.
		private static readonly bool[] NaturalTiles = TileID.Sets.Factory.CreateBoolSet(
			TileID.Dirt, TileID.Stone, TileID.Grass, TileID.CorruptGrass, TileID.CrimsonGrass, TileID.HallowedGrass,
			TileID.ClayBlock, TileID.Mud, TileID.JungleGrass, TileID.Sand, TileID.HardenedSand, TileID.Sandstone,
			TileID.Ebonsand, TileID.Crimsand, TileID.Pearlsand, TileID.CorruptHardenedSand, TileID.CrimsonHardenedSand, TileID.HallowHardenedSand,
			TileID.CorruptSandstone, TileID.CrimsonSandstone, TileID.HallowSandstone, TileID.CorruptIce, TileID.FleshIce, TileID.HallowedIce,
			TileID.OasisPlants, TileID.SeaOats, TileID.RollingCactus, TileID.BeachPiles,
			TileID.SnowBlock, TileID.IceBlock, TileID.Silt, TileID.Slush, TileID.Ebonstone, TileID.Crimstone, TileID.Pearlstone,
			TileID.Copper, TileID.Tin, TileID.Iron, TileID.Lead,
			TileID.StoneSlab, TileID.Marble, TileID.Granite, TileID.MushroomGrass,
			TileID.Trees, TileID.PalmTree, TileID.VanityTreeSakura, TileID.VanityTreeYellowWillow, TileID.Saplings, TileID.Cactus,
			TileID.SmallPiles, TileID.LargePiles, TileID.LargePiles2, TileID.Sunflower, TileID.FallenLog, TileID.DyePlants,
			// Whatever else grows by itself, or it would stop a road.
			TileID.Bamboo, TileID.MushroomTrees, TileID.LilyPad, TileID.Cattail, TileID.PlantDetritus, TileID.Coral, TileID.Seaweed, TileID.Stalactite,
			TileID.GolfGrass, TileID.GolfGrassHallowed, TileID.CorruptJungleGrass, TileID.CrimsonJungleGrass,
			TileID.GreenMoss, TileID.BrownMoss, TileID.RedMoss, TileID.BlueMoss, TileID.PurpleMoss);

		/// <summary>Flat columns kept outside each door. Without them, people coming downhill bump into the lintel.</summary>
		public const int Doorstep = 3;

		private const int IslandReach = 50;
		private const int Overhang = 12;

		/// <summary>How far above or below the floor the ground may be at this column: 0 on the plot and doorstep, then one per tile.</summary>
		public static int SlopeAt(Microsoft.Xna.Framework.Rectangle area, int x) =>
			System.Math.Max(0, System.Math.Max(area.Left - x, x - area.Right + 1) - Doorstep);

		/// <summary>Grass, flowers and the like, which break at a touch. A few things do so with consequences, and are left alone.</summary>
		public static bool IsFlimsy(Tile tile) => tile.HasTile && Main.tileCut[tile.TileType] && tile.TileType is not (TileID.Larva or TileID.PlanteraBulb);

		public static bool IsNatural(Tile tile) => NaturalTiles[tile.TileType] || Main.tileCut[tile.TileType];

		private static readonly bool[] EarthWalls = WallID.Sets.Factory.CreateBoolSet(
			WallID.DirtUnsafe, WallID.DirtUnsafe1, WallID.DirtUnsafe2, WallID.DirtUnsafe3, WallID.DirtUnsafe4, WallID.GrassUnsafe, WallID.FlowerUnsafe,
			WallID.JungleUnsafe, WallID.JungleUnsafe1, WallID.JungleUnsafe2, WallID.JungleUnsafe3, WallID.JungleUnsafe4, WallID.MudUnsafe, WallID.SnowWallUnsafe, WallID.IceUnsafe,
			WallID.CorruptGrassUnsafe, WallID.CrimsonGrassUnsafe, WallID.HallowedGrassUnsafe, WallID.EbonstoneUnsafe, WallID.CrimstoneUnsafe);

		// Every kind of natural cave and desert wall, in the order the game numbers them, along with what corruption and the hallow turn them into.
		private static bool IsCaveWall(int type) => type is >= 54 and <= 59 or 61 or 185 or >= 187 and <= 222;

		/// <summary>True for the backing that natural ground leaves behind when it is dug away. The kinds a player can place are different.</summary>
		public static bool IsEarthWall(Tile tile) => EarthWalls[tile.WallType] || IsCaveWall(tile.WallType);

		/// <summary>Takes away any such backing left hanging in the air above the ground.</summary>
		public static void ClearEarthWalls(int x, int ground, int height)
		{
			// Behind the surface itself it would show above the edge.
			for (int y = ground - height; y <= ground; y++) {
				if (!IsEarthWall(Main.tile[x, y]) || y < ground && IsGround(Main.tile[x, y]) || VillageSystem.Village?.IsPlayerPlaced(x, y) == true)
					continue;
				if (Construction.IsHeld(x, y))
					return;
				Main.tile[x, y].WallType = WallID.None;
				WorldGen.SquareWallFrame(x, y);
				Construction.Sync(x, y);
			}
		}

		/// <summary>True if a torch or the like of the player's hangs on this block, or stands on it.</summary>
		public static bool HoldsFitting(VillageState village, int x, int y)
		{
			bool IsFitting(int column, int row) => Main.tile[column, row].HasTile && !IsGround(Main.tile[column, row]) && village.IsPlayersTile(column, row);
			// What stands on ground of its own does not need the block beside it.
			bool Hangs(int column) => IsFitting(column, y) && !TileID.Sets.IsATreeTrunk[Main.tile[column, y].TileType] && !IsGround(Main.tile[column, ObjectAt(column, y)?.Bottom ?? y + 1]);
			return Hangs(x - 1) || Hangs(x + 1) || IsFitting(x, y - 1) || IsFitting(x, y + 1);
		}

		/// <summary>The giant hollow trees that some worlds have. Roads pass straight through them.</summary>
		public static bool IsLivingTree(Tile tile) => tile.HasTile && tile.TileType is TileID.LivingWood or TileID.LeafBlock;

		/// <summary>The whole of any piece of furniture or the like that takes up more than one tile, or null.</summary>
		public static Rectangle? ObjectAt(int x, int y)
		{
			Tile tile = Main.tile[x, y];
			if (!tile.HasTile || !Main.tileFrameImportant[tile.TileType] || TileObjectData.GetTileData(tile) is not TileObjectData data || data.Width * data.Height <= 1)
				return null;
			Point16 corner = TileObjectData.TopLeft(x, y);
			return corner == Point16.NegativeOne ? null : new Rectangle(corner.X, corner.Y, data.Width, data.Height);
		}

		public static bool IsGround(Tile tile) =>
			tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];

		/// <summary>Floating islands rest on clouds, which are found nowhere else.</summary>
		private static bool IsCloud(Tile tile) => tile.HasTile && tile.TileType is TileID.Cloud or TileID.RainCloud or TileID.SnowCloud;

		/// <summary>Where to start looking down for the surface: <paramref name="top"/>, or higher if that is inside a hill, or lower if it is over an island.</summary>
		public static int OpenAir(int x, int top)
		{
			int y = System.Math.Max(50, top);
			for (int below = y + IslandReach; below > System.Math.Max(50, y - IslandReach); below--) {
				if (IsCloud(Main.tile[x, below]))
					return below + 1;
			}
			while (y > 50 && IsGround(Main.tile[x, y]))
				y--;
			// That may only be a cave with more of the hill on top.
			for (int above = y; above > 50 && above > y - Overhang; above--) {
				if (IsCloud(Main.tile[x, above]))
					break;
				if (IsGround(Main.tile[x, above]) && IsNatural(Main.tile[x, above]))
					y = above - 1;
			}
			return y;
		}

		/// <summary>Row of the topmost ground tile at or below <paramref name="top"/>, or -1 if the column is unusable.</summary>
		public static int FindSurface(int x, int top)
		{
			if (x < 100 || x > Main.maxTilesX - 100)
				return -1;

			for (int y = OpenAir(x, top); y < Main.worldSurface; y++) {
				Tile tile = Main.tile[x, y];
				if (tile.LiquidAmount > 0)
					return -1;
				if (IsGround(tile))
					return IsNatural(tile) ? y : -1;
			}
			return -1;
		}

		/// <summary>Soil to match the ground in a column, looking beneath any paving.</summary>
		public static (ushort Top, ushort Fill) SoilAt(int x, int y)
		{
			for (int limit = y + 40; y < limit; y++) {
				if (IsGround(Main.tile[x, y]) && Main.tile[x, y].TileType != TileID.StoneSlab)
					break;
			}
			return SoilLike(Main.tile[x, y]);
		}

		/// <summary>Block types to raise the ground with, matching what is already there.</summary>
		public static (ushort Top, ushort Fill) SoilLike(Tile sample)
		{
			ushort type = sample.TileType;
			if (!IsGround(sample) || type == TileID.StoneSlab || !IsNatural(sample))
				return (TileID.Dirt, TileID.Dirt);
			if (type is TileID.JungleGrass or TileID.MushroomGrass or TileID.CorruptJungleGrass or TileID.CrimsonJungleGrass)
				return (type, TileID.Mud);
			if (TileID.Sets.Grass[type] || TileID.Sets.GrassSpecial[type])
				return (type, TileID.Dirt);
			if (Main.tileMoss[type])
				return (type, TileID.Stone);
			// Loose ground would fall straight through.
			if (TileID.Sets.Falling[type]) {
				ushort firm = type switch {
					TileID.Ebonsand => TileID.CorruptHardenedSand,
					TileID.Crimsand => TileID.CrimsonHardenedSand,
					TileID.Pearlsand => TileID.HallowHardenedSand,
					TileID.Slush => TileID.SnowBlock,
					TileID.Silt => TileID.Stone,
					_ => TileID.HardenedSand
				};
				return (firm, firm);
			}
			return (type, type);
		}
	}
}
