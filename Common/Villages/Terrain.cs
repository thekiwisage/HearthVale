using Terraria;
using Terraria.ID;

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
			TileID.SmallPiles, TileID.LargePiles, TileID.LargePiles2, TileID.Sunflower, TileID.FallenLog, TileID.DyePlants);

		/// <summary>Flat columns kept outside each door. Without them, people coming downhill bump into the lintel.</summary>
		public const int Doorstep = 3;

		/// <summary>How far above or below the floor the ground may be at this column: 0 on the plot and doorstep, then one per tile.</summary>
		public static int SlopeAt(Microsoft.Xna.Framework.Rectangle area, int x) =>
			System.Math.Max(0, System.Math.Max(area.Left - x, x - area.Right + 1) - Doorstep);

		public static bool IsNatural(Tile tile) => NaturalTiles[tile.TileType] || Main.tileCut[tile.TileType];

		/// <summary>The giant hollow trees that some worlds have. Roads pass straight through them.</summary>
		public static bool IsLivingTree(Tile tile) => tile.HasTile && tile.TileType is TileID.LivingWood or TileID.LeafBlock;

		public static bool IsGround(Tile tile) =>
			tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];

		/// <summary>Where to start looking down for the surface: <paramref name="top"/>, or higher if that is inside a hill.</summary>
		public static int OpenAir(int x, int top)
		{
			int y = System.Math.Max(50, top);
			while (y > 50 && IsGround(Main.tile[x, y]))
				y--;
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
			if (TileID.Sets.Grass[type])
				return (type, type == TileID.JungleGrass ? TileID.Mud : TileID.Dirt);
			// Loose sand would fall straight through.
			if (TileID.Sets.Falling[type])
				return (TileID.HardenedSand, TileID.HardenedSand);
			return (type, type);
		}
	}
}
