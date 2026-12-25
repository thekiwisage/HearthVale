using System;
using System.Linq;
using HearthVale.Common.Quests;
using Terraria;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>Remembers what the player builds, notices when they damage the village, and keeps vanilla townsfolk out of its houses.</summary>
	public class VillageProtection : ModSystem
	{
		private const int TrackingRange = 900;
		private const int VandalismPenalty = 2;

		private static uint lastPenalty;

		public override void Load()
		{
			// Village buildings have chairs, tables, lights and doors, so the game would otherwise
			// count them as empty homes and move the Guide in.
			On_WorldGen.StartRoomCheck += RejectVillageRooms;
		}

		private static bool RejectVillageRooms(On_WorldGen.orig_StartRoomCheck orig, int x, int y)
		{
			if (VillageSystem.Village?.BuildingAt(x, y) != null) {
				WorldGen.canSpawn = false;
				return false;
			}
			return orig(x, y);
		}

		public static void OnPlayerPlaced(int x, int y)
		{
			VillageState village = VillageSystem.Village;
			if (village != null && Math.Abs(x - village.Hall.Area.Center.X) < TrackingRange)
				village.PlayerPlaced.Add(VillageState.Pack(x, y));
		}

		public static void OnRemoved(int x, int y, bool belongsToVillage)
		{
			VillageState village = VillageSystem.Village;
			if (village == null || WorldGen.gen || Construction.Working)
				return;

			if (village.PlayerPlaced.Remove(VillageState.Pack(x, y))) {
				Obstructions.OnCleared(village, x, y);
				return;
			}
			if (!belongsToVillage)
				return;

			// Furniture reports each of its tiles, so count one offence per tick at most.
			if (lastPenalty == Main.GameUpdateCount || !IsPlayerDigging(x, y))
				return;
			lastPenalty = Main.GameUpdateCount;
			Reputation.Change(village, -VandalismPenalty);
			VillageSystem.Announce("Village.Vandalism");
		}

		private static bool IsPlayerDigging(int x, int y)
		{
			foreach (Player player in Main.ActivePlayers) {
				Item tool = player.HeldItem;
				bool digging = player.itemAnimation > 0 && (tool.pick > 0 || tool.axe > 0 || tool.hammer > 0);
				if (digging && Math.Abs(player.Center.X / 16 - x) < 20 && Math.Abs(player.Center.Y / 16 - y) < 20)
					return true;
			}
			return false;
		}

		/// <summary>The blueprint cell at this world position, or false if no building covers it.</summary>
		public static bool TryGetCell(int x, int y, out Building building, out int column, out int row)
		{
			building = VillageSystem.Village?.BuildingAt(x, y);
			column = building == null ? 0 : x - building.Position.X;
			row = building == null ? 0 : y - building.Position.Y;
			return building != null;
		}
	}

	public class VillageTiles : GlobalTile
	{
		public override void PlaceInWorld(int i, int j, int type, Item item) => VillageProtection.OnPlayerPlaced(i, j);

		public override void KillTile(int i, int j, int type, ref bool fail, ref bool effectOnly, ref bool noItem)
		{
			if (fail || effectOnly || VillageSystem.Village == null)
				return;
			bool theirs = VillageProtection.TryGetCell(i, j, out Building b, out int x, out int y)
				&& (b.Blueprint.TileAt(x, y) == type || b.Blueprint.Furnishings.Any(f => f.Tile == type));
			VillageProtection.OnRemoved(i, j, theirs);
		}
	}

	public class VillageWalls : GlobalWall
	{
		public override void PlaceInWorld(int i, int j, int type, Item item) => VillageProtection.OnPlayerPlaced(i, j);

		public override void KillWall(int i, int j, int type, ref bool fail)
		{
			if (fail || VillageSystem.Village == null)
				return;
			bool theirs = VillageProtection.TryGetCell(i, j, out Building b, out int x, out int y) && b.Blueprint.WallAt(x, y) == type;
			VillageProtection.OnRemoved(i, j, theirs);
		}
	}
}
