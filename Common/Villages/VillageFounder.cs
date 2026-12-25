using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>Chooses land for the village and raises the first hall. Only runs while a world is being generated.</summary>
	public static class VillageFounder
	{
		private const int ClaimHalfWidth = 60;
		// Keeps the claim clear of the spawn point, where most players build.
		private const int MinDistance = ClaimHalfWidth + 20;
		private const int MaxDistance = 450;
		private const int Apron = 12;

		/// <summary>Returns null if there is no suitable land near spawn.</summary>
		public static VillageState TryFound()
		{
			// Insist on flat land first, then accept rougher ground.
			foreach (int maxStep in new[] { 5, 9, 14 }) {
				if (FindSite(maxStep) is Point site)
					return Found(site.X, site.Y);
			}
			return null;
		}

		private static Point? FindSite(int maxHeightRange)
		{
			int half = Blueprint.Hall.Width / 2 + 1;
			Point? best = null;
			double bestScore = double.MaxValue;

			for (int distance = MinDistance; distance <= MaxDistance; distance += 4) {
				foreach (int side in new[] { -1, 1 }) {
					int center = Main.spawnTileX + side * distance;
					if (!TrySurvey(center - half, center + half, out int[] heights))
						continue;

					int range = heights.Max() - heights.Min();
					if (range > maxHeightRange)
						continue;

					Array.Sort(heights);
					int ground = heights[heights.Length / 2];
					if (!IsAreaFree(center, ground))
						continue;

					double score = range * 3 + ClaimRoughness(center, ground) + distance * 0.05;
					if (score < bestScore) {
						bestScore = score;
						best = new Point(center, ground);
					}
				}
			}
			return best;
		}

		private static bool TrySurvey(int left, int right, out int[] heights)
		{
			heights = new int[right - left + 1];
			for (int x = left; x <= right; x++) {
				int y = FindSurface(x);
				if (y < 0)
					return false;
				heights[x - left] = y;
			}
			return true;
		}

		/// <summary>Row of the topmost ground tile in a column, or -1 if the column is unusable.</summary>
		private static int FindSurface(int x)
		{
			if (x < 100 || x > Main.maxTilesX - 100)
				return -1;

			// Starting near spawn height skips floating islands.
			for (int y = Math.Max(50, Main.spawnTileY - 100); y < Main.worldSurface; y++) {
				Tile tile = Main.tile[x, y];
				if (tile.LiquidAmount > 0)
					return -1;
				if (tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
					return IsBuildable(tile) ? y : -1;
			}
			return -1;
		}

		private static bool IsBuildable(Tile tile)
		{
			int type = tile.TileType;
			return !Main.tileDungeon[type]
				&& type != TileID.LivingWood && type != TileID.LeafBlock
				&& type != TileID.Cloud && type != TileID.RainCloud
				&& !TileID.Sets.Corrupt[type] && !TileID.Sets.Crimson[type];
		}

		/// <summary>Rejects land that holds chests, water or part of another structure.</summary>
		private static bool IsAreaFree(int center, int ground)
		{
			int half = Blueprint.Hall.Width / 2 + Apron;
			for (int x = center - half; x <= center + half; x++) {
				for (int y = ground - Blueprint.Hall.Height - 4; y <= ground + Apron; y++) {
					if (!WorldGen.InWorld(x, y, 20))
						return false;
					Tile tile = Main.tile[x, y];
					if (tile.LiquidAmount > 0 || Main.wallDungeon[tile.WallType])
						return false;
					if (tile.HasTile && (Main.tileContainer[tile.TileType] || !IsBuildable(tile)))
						return false;
				}
			}
			return true;
		}

		/// <summary>Average height difference across the claim. Unusable columns count as very rough.</summary>
		private static double ClaimRoughness(int center, int ground)
		{
			double total = 0;
			int samples = 0;
			for (int x = center - ClaimHalfWidth; x <= center + ClaimHalfWidth; x += 3, samples++) {
				int y = FindSurface(x);
				total += y < 0 ? 40 : Math.Min(40, Math.Abs(y - ground));
			}
			return total / samples;
		}

		private static VillageState Found(int center, int ground)
		{
			Blueprint hall = Blueprint.Hall;
			var area = new Rectangle(center - hall.Width / 2, ground - hall.Height + 1, hall.Width, hall.Height);

			LevelGround(area, ground);
			hall.PlaceAll(area.X, area.Y);

			var village = new VillageState {
				Left = center - ClaimHalfWidth,
				Right = center + ClaimHalfWidth,
				Hall = area
			};
			foreach (Profession profession in Enum.GetValues<Profession>()) {
				village.Villagers.Add(new VillagerRecord {
					Id = village.Villagers.Count,
					Name = VillagerNames.PickUnused(village.Villagers),
					Profession = profession
				});
			}
			return village;
		}

		/// <summary>Flattens the hall's plot and grades one tile per column on either side so it can be walked up to.</summary>
		private static void LevelGround(Rectangle area, int ground)
		{
			Tile sample = Main.tile[area.Center.X, FindSurface(area.Center.X)];
			ushort top = sample.TileType;
			ushort fill = top;
			if (TileID.Sets.Grass[top])
				fill = top == TileID.JungleGrass ? TileID.Mud : TileID.Dirt;
			else if (TileID.Sets.Falling[top])
				top = fill = TileID.HardenedSand;

			for (int x = area.Left - Apron; x < area.Right + Apron; x++) {
				int outside = Math.Max(0, Math.Max(area.Left - x, x - area.Right + 1));
				int clearBelow = ground - outside; // Remove hills above this row...
				int fillFrom = ground + outside;   // ...and raise hollows up to this one.

				for (int y = area.Top - 4; y < clearBelow; y++) {
					// KillTile takes a tree down whole instead of leaving its crown floating.
					if (Main.tile[x, y].HasTile)
						WorldGen.KillTile(x, y, noItem: true);
					Main.tile[x, y].ClearEverything();
				}

				bool raised = false;
				for (int y = fillFrom; y < fillFrom + Apron * 2; y++) {
					Tile tile = Main.tile[x, y];
					if (tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
						break;
					tile.ClearEverything();
					tile.HasTile = true;
					tile.TileType = raised ? fill : top;
					raised = true;
				}
			}

			WorldGen.RangeFrame(area.Left - Apron - 2, area.Top - 6, area.Right + Apron + 2, ground + Apron * 3);
		}
	}
}
