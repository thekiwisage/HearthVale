using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Dresses the roads once they are sound: paving by the buildings, timber lamp posts, fences and sunflowers.
	/// What goes where depends only on the column, so the pattern stays put as the village grows.
	/// </summary>
	public static class Decor
	{
		/// <summary>Lamp posts stand this far apart, with a stretch of fence or flowers between.</summary>
		private const int Spacing = 16;
		private const int PostHeight = 4;
		private const int PavedReach = 14;
		private const int DoorClearance = 4;

		// Kept back for building.
		private const int Reserve = 20;

		/// <summary>True for the kinds of thing put up here and on bridges, which may be cleared for a new building.</summary>
		public static bool IsOurs(Tile tile) => tile.TileType is TileID.Platforms or TileID.WoodenBeam or TileID.Torches;

		/// <summary>Adds one piece. Returns false if there is nothing to add, or nothing to spare.</summary>
		public static bool Step(VillageState village)
		{
			Roads.Route route = Roads.Plan(village);
			for (int i = 1; i < route.Path.Length - 1; i++) {
				if (route.Columns[i].Fixed || !route.Columns[i].Ours)
					continue;
				int x = route.Left + i;
				int near = village.Buildings.Select(b => b.Area).Concat(village.Quarries.Select(q => q.Opening)).Min(a => Math.Max(a.Left - x, x - a.Right + 1));
				bool bridge = route.IsBridge(i);

				if (!bridge && near <= PavedReach && Pave(village, x, route.Path[i]))
					return true;
				if (near < DoorClearance || !route.IsFlat(i))
					continue;

				int place = x % Spacing;
				bool fenced = bridge || x / Spacing % 2 == 0;
				if (place == 0 ? Lamp(village, x, route.Path[i])
					: fenced ? place != Spacing / 2 && Fence(village, x, route.Path[i] - 1)
					: place == Spacing / 2 && near > PavedReach && route.IsFlat(i + 1) && Flower(village, x, route.Path[i]))
					return true;
			}
			return false;
		}

		private static bool IsOpen(VillageState village, int x, int y) =>
			(!Main.tile[x, y].HasTile || Main.tileCut[Main.tile[x, y].TileType]) && Main.tile[x, y].LiquidAmount == 0 && !village.IsPlayerPlaced(x, y);

		private static bool Pave(VillageState village, int x, int y)
		{
			Tile tile = Main.tile[x, y];
			if (!Terrain.IsGround(tile) || !Terrain.IsNatural(tile) || tile.TileType == TileID.StoneSlab || village.IsPlayerPlaced(x, y) || !IsOpen(village, x, y - 1))
				return false;
			// One stone makes three slabs.
			if (!Pay(village, Good.Stone, x % 3 == 0))
				return false;
			if (Main.tile[x, y - 1].HasTile)
				Construction.Dig(village, x, y - 1);
			tile.TileType = TileID.StoneSlab;
			Construction.SetSlope(x, y, tile.Slope);
			return true;
		}

		private static bool Lamp(VillageState village, int x, int ground)
		{
			for (int y = ground - PostHeight; y < ground; y++) {
				bool isPost = Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.WoodenBeam;
				if (!isPost && !IsOpen(village, x, y))
					return false;
			}
			for (int y = ground - 1; y >= ground - PostHeight; y--) {
				if (!Main.tile[x, y].HasTile || Main.tile[x, y].TileType != TileID.WoodenBeam)
					return Pay(village, Good.Wood, y == ground - 1) && Construction.PlaceFitting(x, y, TileID.WoodenBeam);
			}
			foreach (int side in new[] { -1, 1 }) {
				int y = ground - PostHeight;
				if (!Main.tile[x + side, y].HasTile && IsOpen(village, x + side, y) && Construction.PlaceFitting(x + side, y, TileID.Torches))
					return true;
			}
			return false;
		}

		private static bool Fence(VillageState village, int x, int y)
		{
			if (Main.tile[x, y].WallType != WallID.None || !IsOpen(village, x, y) || !Pay(village, Good.Wood, x % 4 == 0))
				return false;
			WorldGen.PlaceWall(x, y, WallID.WoodenFence, mute: true);
			Construction.Sync(x, y);
			return Main.tile[x, y].WallType == WallID.WoodenFence;
		}

		private static bool Flower(VillageState village, int x, int ground)
		{
			for (int dx = 0; dx < 2; dx++) {
				Tile soil = Main.tile[x + dx, ground];
				if (!soil.HasTile || !TileID.Sets.Grass[soil.TileType] || soil.Slope != SlopeType.Solid)
					return false;
				for (int y = ground - 4; y < ground; y++) {
					if (!IsOpen(village, x + dx, y))
						return false;
				}
			}
			for (int dx = 0; dx < 2; dx++) {
				if (Main.tile[x + dx, ground - 1].HasTile)
					Construction.Dig(village, x + dx, ground - 1);
			}
			WorldGen.PlaceObject(x, ground - 1, TileID.Sunflower, mute: true);
			Construction.Sync(x, ground - 1);
			return Main.tile[x, ground - 1].HasTile;
		}

		private static bool Pay(VillageState village, Good good, bool due)
		{
			if (village[good] <= Reserve)
				return false;
			if (due)
				village[good]--;
			return true;
		}

		/// <summary>Takes down whatever stands on a new building's plot.</summary>
		public static void Clear(VillageState village, Building site)
		{
			Rectangle area = site.Area;
			for (int x = area.Left - site.Apron; x < area.Right + site.Apron; x++) {
				for (int y = area.Top - 4; y < area.Bottom + 3; y++) {
					if (village.IsPlayerPlaced(x, y))
						continue;
					if (Main.tile[x, y].HasTile && IsOurs(Main.tile[x, y]))
						Construction.Dig(village, x, y);
					if (Main.tile[x, y].WallType == WallID.WoodenFence) {
						Main.tile[x, y].WallType = WallID.None;
						WorldGen.SquareWallFrame(x, y);
						Construction.Sync(x, y);
					}
				}
			}
		}
	}
}
