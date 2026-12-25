using System;
using System.Collections.Generic;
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
		private const int WidestPond = 12;
		private const int NeighbourDistance = 14;

		/// <summary>How uneven a plot may be, how much ground is graded on each side, and how much further away an easier plot may be to be chosen instead.</summary>
		private static readonly (int Range, int Apron, int Detour)[] Terms = { (4, 3, 0), (6, 5, 0), (8, 7, 5), (10, 10, 20), (14, 14, 40), (22, 18, 70), (30, 24, 100) };

		/// <summary>The lie of the land during one search, which looks at each column many times over.</summary>
		private static readonly Dictionary<int, int> surfaces = new();

		private static int SurfaceAt(VillageState village, int x)
		{
			if (!surfaces.TryGetValue(x, out int row))
				surfaces[x] = row = Terrain.FindSurface(x, village.Hall.GroundY - 60);
			return row;
		}

		/// <summary>Picks a plot for a building, or for its narrower design if there is no room for the usual one. Null if neither fits.</summary>
		public static Building TryFindAny(VillageState village, Blueprint plan) =>
			TryFind(village, plan) ?? (plan.Narrower is Blueprint narrower ? TryFind(village, narrower) : null);

		/// <summary>Picks the plot nearest the hall, going a little further for flat ground. Null if nothing fits.</summary>
		/// <param name="suits">Any further demands on where the middle of the ground floor may be.</param>
		public static Building TryFind(VillageState village, Blueprint plan, Func<Point, bool> suits = null)
		{
			// Look on this side of any lake first, and only bridge it if there is nowhere else.
			surfaces.Clear();
			(int Left, int Right) dry = Roads.DryLand(village, WidestPond), all = (village.Left, village.Right);
			foreach ((int Left, int Right) land in dry == all ? new[] { all } : new[] { dry, all }) {
				Building best = null;
				int least = village.Right - village.Left;
				foreach ((int range, int apron, int detour) in Terms) {
					for (int distance = 0; distance + detour < least; distance++) {
						foreach (int side in new[] { -1, 1 }) {
							int left = village.Hall.Area.Center.X + side * distance - plan.Width / 2;
							if (left >= land.Left && left + plan.Width <= land.Right && TryPlot(village, plan, left, range, apron, suits) is Building found) {
								best = found;
								least = distance + detour;
								break;
							}
						}
					}
				}
				if (best != null)
					return best;
			}
			return null;
		}

		/// <summary>Whether a road between the floors of two places, rising at most one tile per column, has room to meet both.</summary>
		public static bool IsRoadPossible(Rectangle a, Rectangle b) =>
			a.Bottom == b.Bottom ||
			Math.Abs(a.Bottom - b.Bottom) <= Math.Max(a.Left - b.Right, b.Left - a.Right) - Terrain.Doorstep * 2;

		private static Building TryPlot(VillageState village, Blueprint plan, int left, int range, int apron, Func<Point, bool> suits)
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
				heights[i] = SurfaceAt(village, first + i);
				if (heights[i] < 0)
					return null;
			}

			int[] plot = heights.Skip(apron).Take(plan.Width).OrderBy(h => h).ToArray();
			if (plot[^1] - plot[0] > range)
				return null;

			// Beyond the doorstep the apron slopes one tile per column, so its ends must be within reach of the floor.
			int reach = apron - Terrain.Doorstep;
			int ground = plot[plot.Length / 2];
			// Close neighbours share a floor level.
			foreach (Building b in village.Buildings) {
				if (first - b.Area.Right < NeighbourDistance && b.Area.Left - last < NeighbourDistance && b.GroundY >= plot[0] - 1 && b.GroundY <= plot[^1] + 1)
					ground = b.GroundY;
			}
			if (Math.Abs(heights[0] - ground) > reach || Math.Abs(heights[^1] - ground) > reach)
				return null;

			if (suits?.Invoke(new Point(left + plan.Width / 2, ground)) == false)
				return null;

			// A road must be able to climb from here to every other building.
			var floor = new Rectangle(left, ground, plan.Width, 1);
			if (!village.Buildings.Select(b => b.Area).Concat(village.Quarries.Select(q => q.Opening)).All(a => IsRoadPossible(a, floor)))
				return null;
			if (village.Quarries.Any(q => q.Undermines(first, last)))
				return null;

			int top = ground - plan.Height + 1;
			for (int x = first; x <= last; x++) {
				for (int y = top - 4; y <= ground + 3; y++) {
					Tile tile = Main.tile[x, y];
					bool aboveGround = y < heights[x - first];
					if (tile.LiquidAmount > 0
						|| tile.HasTile && !Terrain.IsNatural(tile) && !Decor.IsOurs(tile)
						|| aboveGround && tile.WallType != WallID.None && !Blueprint.IsFence(tile.WallType)
						|| village.IsPlayerPlaced(x, y))
						return null;
				}
			}

			return new Building { Plan = plan.Key, Position = new Point(left, top), Apron = apron };
		}
	}
}
