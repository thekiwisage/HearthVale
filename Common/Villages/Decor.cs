using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Dresses the roads once they are sound: paving by the buildings, lamp posts, fences and sunflowers.
	/// What goes where depends only on the column, so the pattern stays put as the village grows.
	/// </summary>
	public static class Decor
	{
		/// <summary>Lamp posts stand this far apart, with a stretch of fence or flowers between.</summary>
		private const int Spacing = 16;
		private const int PostHeight = 4;
		private const int PavedReach = 14;
		private const int DoorClearance = 4;
		private const int TreeClearance = 4;
		private const int ShortestFence = 4;

		// Kept back for building.
		private const int Reserve = 20;

		/// <summary>True for the kinds of thing put up here and on bridges, which may be cleared for a new building.</summary>
		public static bool IsOurs(Tile tile) => tile.TileType is TileID.Platforms or TileID.Torches || Blueprint.IsBeam(tile.TileType);

		private static bool IsPost(Tile tile) => tile.HasTile && Blueprint.IsBeam(tile.TileType);

		/// <summary>Adds one piece, or takes one away that is no longer wanted. Returns false if there is nothing to do, or nothing to spare.</summary>
		public static bool Step(VillageState village)
		{
			Roads.Route route = Roads.Plan(village);
			for (int i = 1; i < route.Path.Length - 1; i++) {
				Construction.TookHold = false;
				if (IsReady(village, route, i) && Dress(village, route, i) && !Construction.TookHold)
					return true;
			}
			return false;
		}

		private static bool Dress(VillageState village, Roads.Route route, int i)
		{
			int x = route.Left + i, y = route.Path[i], near = DistanceToNearest(village, x), place = x % Spacing;
			bool bridge = route.IsBridge(i);

			if (ClearHanging(village, x, y))
				return true;
			if (!bridge && near <= PavedReach && (Pave(village, x, y) || PaveBelow(village, route, i)))
				return true;
			if (IsLampPlace(village, route, i))
				return Lamp(village, x, y);
			if (place == 0 && RemoveLamp(village, x, y))
				return true;
			// On stairs the rail is two high, so that each length meets the next.
			int height = !IsFenced(village, route, i) ? 0 : route.IsFlat(i) ? 1 : 2;
			for (int up = 1; up <= 2; up++) {
				if (up <= height ? Fence(village, x, y - up) : RemoveFence(village, x, y - up))
					return true;
			}
			if (!bridge && !IsFenceBlock(x) && place == Spacing / 2 && near > PavedReach && route.IsFlat(i) && route.IsFlat(i + 1) && !IsByGreatTree(x, y) && Flower(village, x, y))
				return true;
			return false;
		}

		/// <summary>Takes down torches and fences left in the air after the road was lowered.</summary>
		private static bool ClearHanging(VillageState village, int x, int ground)
		{
			for (int y = ground - PostHeight - 1; y > ground - PostHeight - 8; y--) {
				Tile tile = Main.tile[x, y];
				if (Terrain.IsGround(tile) || village.BuildingAt(x, y) != null)
					return false;
				if (RemoveFence(village, x, y))
					return true;
				if (tile.HasTile && tile.TileType == TileID.Torches && !village.IsPlayerPlaced(x, y) && !IsPost(Main.tile[x - 1, y]) && !IsPost(Main.tile[x + 1, y])) {
					Construction.Dig(village, x, y);
					return true;
				}
			}
			return false;
		}

		public static int DistanceToNearest(VillageState village, int x) =>
			village.Buildings.Select(b => b.Area).Concat(village.Quarries.Select(q => q.Opening)).Min(a => Math.Max(a.Left - x, x - a.Right + 1));

		/// <summary>Whether the road is really there to be dressed. It is not yet beside a building still going up.</summary>
		private static bool IsReady(VillageState village, Roads.Route route, int i)
		{
			if (i < 1 || i >= route.Path.Length - 1 || route.Columns[i].Fixed || !route.Columns[i].Ours)
				return false;
			int x = route.Left + i;
			if (village.Site is Building site && x >= site.Area.Left - PavedReach && x < site.Area.Right + PavedReach)
				return false;
			Tile surface = Main.tile[x, route.Path[i]];
			return Terrain.IsGround(surface) || surface.HasTile && surface.TileType == TileID.Platforms;
		}

		private static bool IsFenceBlock(int x) => x / Spacing % 2 == 0;

		/// <summary>Lamps stand on the level only. On stairs there would be a gap under the post.</summary>
		private static bool IsLampPlace(VillageState village, Roads.Route route, int i)
		{
			int x = route.Left + i;
			return x % Spacing == 0 && route.IsFlat(i) && DistanceToNearest(village, x) >= DoorClearance && !IsByGreatTree(x, route.Path[i]);
		}

		/// <summary>Whether a column belongs to a stretch of fence long enough to look like one.</summary>
		public static bool IsFenced(VillageState village, Roads.Route route, int i)
		{
			if (!CanFence(village, route, i))
				return false;
			int length = 1;
			for (int j = i - 1; CanFence(village, route, j); j--)
				length++;
			for (int j = i + 1; CanFence(village, route, j); j++)
				length++;
			return length >= ShortestFence;
		}

		private static bool CanFence(VillageState village, Roads.Route route, int i)
		{
			int x = route.Left + i;
			bool bridge = route.IsBridge(i);
			// On land, every other gap between lamps is left for a flower.
			if (!bridge && x % (Spacing / 2) == 0 || !IsReady(village, route, i) || IsLampPlace(village, route, i) || DistanceToNearest(village, x) < DoorClearance)
				return false;
			if (!bridge && (!IsFenceBlock(x) || !route.IsFlat(i)) || IsByGreatTree(x, route.Path[i]))
				return false;
			// It goes up behind whatever is growing there.
			Tile tile = Main.tile[x, route.Path[i] - 1];
			return (tile.WallType == WallID.None || Blueprint.IsFence(tile.WallType)) && tile.LiquidAmount == 0 && !Terrain.IsGround(tile) && !village.IsPlayerPlaced(x, route.Path[i] - 1);
		}

		/// <summary>The trunk of a giant hollow tree is enough to look at by itself.</summary>
		public static bool IsByGreatTree(int x, int ground)
		{
			for (int dx = -TreeClearance; dx <= TreeClearance; dx++) {
				for (int y = ground - 8; y <= ground; y++) {
					Tile tile = Main.tile[x + dx, y];
					if (tile.HasTile && tile.TileType == TileID.LivingWood || tile.WallType is WallID.LivingWood or WallID.LivingWoodUnsafe)
						return true;
				}
			}
			return false;
		}

		private static bool IsOpen(VillageState village, int x, int y) =>
			(!Main.tile[x, y].HasTile || Main.tileCut[Main.tile[x, y].TileType]) && Main.tile[x, y].LiquidAmount == 0 && !village.IsPlayerPlaced(x, y);

		private static bool Pave(VillageState village, int x, int y)
		{
			Tile tile = Main.tile[x, y];
			if (!Terrain.IsGround(tile) || !Terrain.IsNatural(tile) || tile.TileType == TileID.StoneSlab || village.IsPlayerPlaced(x, y) || village.IsPlayerPlaced(x, y - 1))
				return false;
			Tile above = Main.tile[x, y - 1];
			// An adventurer's rope can hang down to a paved road as well as to grass.
			bool isLamp = above.HasTile && (IsOurs(above) || above.TileType == TileID.Rope);
			if (above.LiquidAmount > 0 || above.HasTile && !isLamp && above.TileType != TileID.Stalactite && (Terrain.IsGround(above) || !Terrain.IsNatural(above)))
				return false;
			if (Construction.IsHeld(x, y))
				return true;
			// One stone makes three slabs.
			if (!Pay(village, Good.Stone, x % 3 == 0))
				return false;
			// Trees and saplings give way to a street, or it would be left in patches.
			if (above.HasTile && !isLamp)
				Construction.Dig(village, x, y - 1);
			tile.TileType = TileID.StoneSlab;
			Construction.SetSlope(x, y, tile.Slope);
			return true;
		}

		/// <summary>Where the paving slopes, the block beneath shows at its foot, so that has to be stone too.</summary>
		private static bool PaveBelow(VillageState village, Roads.Route route, int i)
		{
			int x = route.Left + i, y = route.Path[i] + 1;
			Tile tile = Main.tile[x, y];
			if (village.IsPlayerPlaced(x, y))
				return false;
			bool isGap = !tile.HasTile || Main.tileCut[tile.TileType];
			if (isGap && route.Slope(i) != SlopeType.Solid && Main.tile[x, y - 1].HasTile && Main.tile[x, y - 1].TileType == TileID.StoneSlab) {
				if (Construction.IsHeld(x, y))
					return true;
				if (!Pay(village, Good.Stone, x % 3 == 0))
					return false;
				if (tile.HasTile)
					Construction.Dig(village, x, y);
				Causeway.Seal(x, y, TileID.StoneSlab);
				return Main.tile[x, y].HasTile;
			}
			if (!Terrain.IsGround(tile) || !Terrain.IsNatural(tile))
				return false;
			// Natural slopes would leave holes under the road.
			Construction.Square(x, y);
			if (route.Slope(i) == SlopeType.Solid || tile.TileType == TileID.StoneSlab || Main.tile[x, y - 1].TileType != TileID.StoneSlab)
				return false;
			if (Construction.IsHeld(x, y))
				return true;
			if (!Pay(village, Good.Stone, x % 3 == 0))
				return false;
			tile.TileType = TileID.StoneSlab;
			Construction.SetSlope(x, y, SlopeType.Solid);
			return true;
		}

		private static bool Lamp(VillageState village, int x, int ground)
		{
			for (int y = ground - PostHeight; y < ground; y++) {
				if (!IsPost(Main.tile[x, y]) && !IsOpen(village, x, y))
					return false;
			}
			for (int y = ground - 1; y >= ground - PostHeight; y--) {
				if (!IsPost(Main.tile[x, y]))
					return Construction.IsHeld(x, y) || Pay(village, Good.Wood, y == ground - 1) && Construction.PlaceFitting(x, y, Blueprint.BeamOf(village.Age));
			}
			if (Modernise(village, x, ground))
				return true;
			foreach (int side in new[] { -1, 1 }) {
				int y = ground - PostHeight;
				if (Main.tile[x + side, y].HasTile || !IsOpen(village, x + side, y) || !Construction.PlaceFitting(x + side, y, TileID.Torches))
					continue;
				Blueprint.RestyleTorch(x + side, y, village.Age);
				Construction.Sync(x + side, y);
				return true;
			}
			return false;
		}

		/// <summary>Gives a lamp the look of the present age where it stands, all at once so that its torches always have a post to hang from. Returns whether there was anything to change.</summary>
		private static bool Modernise(VillageState village, int x, int ground)
		{
			int top = ground - PostHeight;
			ushort beam = Blueprint.BeamOf(village.Age);
			int[] posts = Enumerable.Range(top, PostHeight).Where(y => Main.tile[x, y].TileType != beam && !village.IsPlayerPlaced(x, y)).ToArray();
			int[] torches = new[] { x - 1, x + 1 }.Where(at => Main.tile[at, top].HasTile && Main.tile[at, top].TileType == TileID.Torches
				&& Blueprint.StyleNow(Main.tile[at, top]) != Blueprint.TorchOf(village.Age) && !village.IsPlayerPlaced(at, top)).ToArray();
			if (posts.Length + torches.Length == 0)
				return false;
			if (Construction.IsHeld(x, ground - 1))
				return true;
			foreach (int y in posts)
				Main.tile[x, y].TileType = beam;
			foreach (int y in posts)
				WorldGen.SquareTileFrame(x, y);
			foreach (int at in torches)
				Blueprint.RestyleTorch(at, top, village.Age);
			Construction.Sync(x, top + 1);
			return true;
		}

		public static bool RemoveLamp(VillageState village, int x, int ground)
		{
			for (int y = ground - PostHeight; y < ground; y++) {
				if (!IsPost(Main.tile[x, y]) || village.IsPlayerPlaced(x, y) || Terrain.HoldsFitting(village, x, y))
					continue;
				foreach (int side in new[] { -1, 1 }) {
					if (Main.tile[x + side, y].HasTile && Main.tile[x + side, y].TileType == TileID.Torches && !village.IsPlayerPlaced(x + side, y))
						Construction.Dig(village, x + side, y);
				}
				Construction.Dig(village, x, y);
				return true;
			}
			return false;
		}

		public static bool RemoveFence(VillageState village, int x, int y)
		{
			if (!Blueprint.IsFence(Main.tile[x, y].WallType) || village.IsPlayerPlaced(x, y))
				return false;
			if (Construction.IsHeld(x, y))
				return true;
			Main.tile[x, y].WallType = WallID.None;
			WorldGen.SquareWallFrame(x, y);
			Construction.Sync(x, y);
			return true;
		}

		private static bool Fence(VillageState village, int x, int y)
		{
			ushort fence = Blueprint.FenceOf(village.Age);
			Tile tile = Main.tile[x, y];
			bool isOlder = tile.WallType != fence && Blueprint.IsFence(tile.WallType);
			if (tile.WallType != WallID.None && !isOlder || village.IsPlayerPlaced(x, y))
				return false;
			if (Construction.IsHeld(x, y))
				return true;
			if (isOlder) {
				// The game will not place a wall over another. Like the reworking of the buildings, this was paid for with the age.
				tile.WallType = fence;
				WorldGen.SquareWallFrame(x, y);
				Construction.Sync(x, y);
				return true;
			}
			if (!Pay(village, Good.Wood, x % 4 == 0))
				return false;
			WorldGen.PlaceWall(x, y, fence, mute: true);
			Construction.Sync(x, y);
			return tile.WallType == fence;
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
			if (Construction.IsHeld(x, ground))
				return true;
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
					RemoveFence(village, x, y);
				}
			}
		}
	}
}
