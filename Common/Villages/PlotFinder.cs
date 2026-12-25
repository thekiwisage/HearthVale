using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>Finds room for new buildings on the village's land while the game is being played.</summary>
	public static class PlotFinder
	{
		public const int SpawnClearance = 25;

		/// <summary>Picks the plot nearest the hall, preferring flat ground. Null if nothing fits.</summary>
		public static Building TryFind(VillageState village, Blueprint plan)
		{
			foreach ((int range, int apron) in new[] { (4, 7), (8, 10), (14, 14), (22, 18) }) {
				for (int distance = 0; distance <= village.Right - village.Left; distance++) {
					foreach (int side in new[] { -1, 1 }) {
						int left = village.Hall.Area.Center.X + side * distance - plan.Width / 2;
						if (TryPlot(village, plan, left, range, apron) is Building found)
							return found;
					}
				}
			}
			return null;
		}

		private static Building TryPlot(VillageState village, Blueprint plan, int left, int range, int apron)
		{
			int first = left - apron, last = left + plan.Width - 1 + apron;
			if (first < village.Left || last > village.Right)
				return null;
			if (last > Main.spawnTileX - SpawnClearance && first < Main.spawnTileX + SpawnClearance)
				return null;
			if (village.Buildings.Any(b => first < b.Area.Right && last >= b.Area.Left))
				return null;

			int[] heights = new int[last - first + 1];
			for (int i = 0; i < heights.Length; i++) {
				heights[i] = Terrain.FindSurface(first + i, village.Hall.GroundY - 60);
				if (heights[i] < 0)
					return null;
			}

			int[] plot = heights.Skip(apron).Take(plan.Width).OrderBy(h => h).ToArray();
			if (plot[^1] - plot[0] > range)
				return null;

			// Beyond the doorstep the apron slopes one tile per column, so its ends must be within reach of the floor.
			int reach = apron - Terrain.Doorstep;
			int ground = plot[plot.Length / 2];
			if (Math.Abs(heights[0] - ground) > reach || Math.Abs(heights[^1] - ground) > reach)
				return null;

			int top = ground - plan.Height + 1;
			for (int x = first; x <= last; x++) {
				for (int y = top - 4; y <= ground + 3; y++) {
					Tile tile = Main.tile[x, y];
					bool aboveGround = y < heights[x - first];
					if (tile.LiquidAmount > 0
						|| tile.HasTile && !Terrain.IsNatural(tile)
						|| aboveGround && tile.WallType != WallID.None
						|| village.IsPlayerPlaced(x, y))
						return null;
				}
			}

			return new Building { Plan = plan.Key, Position = new Point(left, top), Apron = apron };
		}
	}
}
