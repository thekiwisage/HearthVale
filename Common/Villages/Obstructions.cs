using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Villagers never touch what the player has built, so when that holds something up they say so in chat:
	/// at most once a day for each thing held up.
	/// </summary>
	public static class Obstructions
	{
		private record Notice(Point Spot, int Day, string Text);

		private static readonly Dictionary<string, Notice> notices = new();
		/// <summary>The last day each thing was mentioned, even if it has sorted itself out since.</summary>
		private static readonly Dictionary<string, int> announced = new();

		/// <summary>What is being held up at the moment, as far as anyone has noticed.</summary>
		public static IEnumerable<string> Kinds => notices.Keys;

		public static IEnumerable<string> Texts => notices.Values.Where(n => VillageSystem.Village?.IsPlayerPlaced(n.Spot.X, n.Spot.Y) == true).Select(n => n.Text);

		public static void Reset()
		{
			notices.Clear();
			announced.Clear();
		}

		/// <summary>Tells the player if one of their blocks is in an area where something has got stuck. Does nothing if none is.</summary>
		/// <param name="kind">Build, Road, Travel, Quarry or Causeway. Its wording is in the localization file under Village.Blocked.</param>
		/// <param name="target">What is held up, as it should appear in the message.</param>
		/// <param name="solidOnly">Only count what people cannot walk through, and what holds the ground in place.</param>
		public static void Report(VillageState village, string kind, string target, Rectangle area, bool solidOnly = false)
		{
			if (Find(village, area, solidOnly) is not Point spot)
				return;
			string key = $"{kind} {target}";
			if (notices.TryGetValue(key, out Notice last) && last.Day == village.Day)
				return;
			string text = VillageSystem.Text($"Village.Blocked{kind}", target, Whereabouts(village, spot));
			notices[key] = new Notice(spot, village.Day, text);
			if (announced.GetValueOrDefault(key, -1) == village.Day)
				return;
			announced[key] = village.Day;
			VillageSystem.Announce($"Village.Blocked{kind}", target, Whereabouts(village, spot));
		}

		private static Point? Find(VillageState village, Rectangle area, bool solidOnly)
		{
			for (int y = area.Bottom - 1; y >= area.Top; y--) {
				for (int x = area.Left; x < area.Right; x++) {
					if (!WorldGen.InWorld(x, y) || !village.IsPlayerPlaced(x, y))
						continue;
					Tile tile = Main.tile[x, y];
					bool isSolid = Terrain.IsGround(tile) && tile.TileType != TileID.ClosedDoor || tile.TileType is not (TileID.ClosedDoor or TileID.OpenDoor) && Terrain.ObjectAt(x, y) != null;
					if (tile.HasTile && (!solidOnly || isSolid) || !solidOnly && area is { Width: 1, Height: 1 } && tile.WallType != WallID.None)
						return new Point(x, y);
				}
			}
			return null;
		}

		private static string Whereabouts(VillageState village, Point spot)
		{
			int across = spot.X - village.Hall.Area.Center.X, up = village.Hall.GroundY - spot.Y;
			string side = VillageSystem.Text(across < 0 ? "Village.LeftOfHall" : "Village.RightOfHall", Math.Abs(across));
			return up == 0 ? side : $"{side}, {VillageSystem.Text(up > 0 ? "Village.Up" : "Village.Down", Math.Abs(up))}";
		}

		/// <summary>Called when the player takes away something they had placed. Whatever it held up is tried again.</summary>
		public static void OnCleared(VillageState village, Rectangle area)
		{
			List<string> answered = notices.Where(n => area.Contains(n.Value.Spot)).Select(n => n.Key).ToList();
			foreach (string key in answered) {
				notices.Remove(key);
				announced.Remove(key);
			}
			if (answered.Count > 0)
				Construction.LookAgain();
			else if (area.Right > village.Left && area.Left < village.Right && area.Top < Main.worldSurface)
				Construction.LookAgainSoon();
			foreach (Building building in village.Buildings)
				building.CannotGrow = false;
			foreach (Quarry quarry in village.Quarries.Where(q => q.IsOpening(area.X) || q.IsOpening(area.Right - 1)).Where(q => area.Bottom > q.Mouth.Y - 10))
				quarry.Exhausted = false;
		}

		/// <summary>Checks that every building and quarry can be walked to, once the road is as good as it can be made.</summary>
		public static void CheckRoad(VillageState village)
		{
			var walk = new Roads.Walk(village);
			var cutOff = new HashSet<string>();
			foreach (int side in new[] { -1, 1 }) {
				int end = side < 0 ? walk.Left : walk.Right;
				bool IsBeyond(Rectangle place) => side < 0 ? place.Left < end : place.Right - 1 > end;
				string target = village.Buildings.Where(b => IsBeyond(b.Area)).OrderBy(b => Math.Abs(b.Area.Center.X - end)).Select(b => VillageSystem.BuildingName(b.Plan)).FirstOrDefault()
					?? (village.Quarries.Any(q => IsBeyond(q.Opening)) ? VillageSystem.Text("Village.TheQuarry") : null);
				if (target == null)
					continue;
				cutOff.Add($"Road {target}");
				if (walk.RowAt(end) is int row)
					Report(village, "Road", target, new Rectangle(side < 0 ? end - 2 : end, row - 6, 3, 10), solidOnly: true);
			}
			// The road may have found another way since.
			foreach (string key in notices.Keys.Where(k => k.StartsWith("Road ") && !cutOff.Contains(k)).ToList())
				notices.Remove(key);
		}
	}
}
