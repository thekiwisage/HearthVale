using System;
using System.Linq;
using HearthVale.Common.Quests;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>Remembers what the player builds, notices when they damage the village, and keeps vanilla townsfolk out of its houses.</summary>
	public class VillageProtection : ModSystem
	{
		private const int TrackingRange = 900;
		private const int VandalismPenalty = 2;
		private const int AimMargin = 4;

		private static uint lastPenalty;

		public override void Load()
		{
			// Village buildings have chairs, tables, lights and doors, so the game would otherwise
			// count them as empty homes and move the Guide in.
			On_WorldGen.StartRoomCheck += RejectVillageRooms;
			On_WorldGen.MoveTownNPC += Guests.AllowMove;
			On_WorldGen.moveRoom += Guests.AllowRoom;
			On_WorldGen.QuickFindHome += Guests.CheckHome;
			On_WorldGen.kickOut += Guests.NoteEviction;
			On_Projectile.ExplodeTiles += NoteBlast;
			// The player may still sleep in the villagers' beds.
			On_Player.CheckSpawn += (orig, x, y) => {
				isBedCheck = true;
				try {
					return orig(x, y);
				}
				finally {
					isBedCheck = false;
				}
			};
			// The Axe of Regrowth plants a new tree by itself.
			On_Player.TryReplantingTree += (orig, player, x, y) => {
				orig(player, x, y);
				if (Main.tile[x, y].HasTile && TileID.Sets.TreeSapling[Main.tile[x, y].TileType])
					OnPlayerPlaced(x, y);
			};
		}

		private static bool isBedCheck;

		// Set while something the player threw or fired is blowing up.
		private static bool isBlasting;

		private static void NoteBlast(On_Projectile.orig_ExplodeTiles orig, Projectile self, Vector2 spot, int radius, int left, int right, int top, int bottom, bool breaksWalls)
		{
			isBlasting = self.friendly && !self.hostile && !self.npcProj && !self.trap;
			try {
				orig(self, spot, radius, left, right, top, bottom, breaksWalls);
			}
			finally {
				isBlasting = false;
			}
		}

		/// <summary>Forgets blocks that are no longer where the player put them, such as sand that has fallen.</summary>
		public static void ForgetMissing(VillageState village)
		{
			static Point At(int packed) => new(packed % Main.maxTilesX, packed / Main.maxTilesX);
			var gone = village.PlayerPlaced.Where(p => !Main.tile[At(p).X, At(p).Y].HasTile).ToList();
			var bare = village.PlayerWalls.Where(p => Main.tile[At(p).X, At(p).Y].WallType == WallID.None).ToList();
			village.PlayerPlaced.ExceptWith(gone);
			village.PlayerWalls.ExceptWith(bare);
			foreach (int packed in gone.Union(bare))
				Obstructions.OnCleared(village, new Rectangle(At(packed).X, At(packed).Y, 1, 1));
		}

		private static bool RejectVillageRooms(On_WorldGen.orig_StartRoomCheck orig, int x, int y)
		{
			if (!isBedCheck && VillageSystem.Village?.BuildingAt(x, y) is Building building && !Guests.IsOpenTo(building, x, y)) {
				WorldGen.roomCheckFailureReason = default;
				WorldGen.canSpawn = false;
				return false;
			}
			return orig(x, y);
		}

		private static bool IsTracked(VillageState village, int x) => Math.Abs(x - village.Hall.Area.Center.X) < TrackingRange;

		public static void OnPlayerPlaced(int x, int y)
		{
			if (VillageSystem.Village is VillageState village && IsTracked(village, x))
				village.PlayerPlaced.Add(VillageState.Pack(x, y));
		}

		public static void OnWallPlaced(int x, int y)
		{
			if (VillageSystem.Village is VillageState village && IsTracked(village, x))
				village.PlayerWalls.Add(VillageState.Pack(x, y));
		}

		// Breaking furniture reports each of its tiles, and by then there is no telling whose the rest of it was.
		private static Rectangle removed;
		private static uint removedOn;

		/// <summary>Call just before a block goes.</summary>
		public static void OnRemoved(int x, int y, bool belongsToVillage)
		{
			VillageState village = VillageSystem.Village;
			if (village == null || WorldGen.gen)
				return;

			if (village.IsPlayersTile(x, y)) {
				removed = Terrain.ObjectAt(x, y) ?? new Rectangle(x, y, 1, 1);
				removedOn = Main.GameUpdateCount;
				for (int column = removed.Left; column < removed.Right; column++) {
					for (int row = removed.Top; row < removed.Bottom; row++) {
						village.PlayerPlaced.Remove(VillageState.Pack(column, row));
						if (Main.tile[column, row].WallType == WallID.None)
							village.PlayerWalls.Remove(VillageState.Pack(column, row));
					}
				}
				Obstructions.OnCleared(village, removed);
				return;
			}
			if (removedOn == Main.GameUpdateCount && removed.Contains(x, y) || Construction.Working)
				return;
			if (belongsToVillage && (isBlasting || IsPlayerDigging(x, y)))
				Punish(village);
		}

		/// <summary>Call just before a background wall goes.</summary>
		public static void OnWallRemoved(int x, int y, bool belongsToVillage)
		{
			VillageState village = VillageSystem.Village;
			if (village == null || WorldGen.gen)
				return;
			if (village.PlayerWalls.Remove(VillageState.Pack(x, y))) {
				if (!Main.tile[x, y].HasTile)
					village.PlayerPlaced.Remove(VillageState.Pack(x, y));
				Obstructions.OnCleared(village, new Rectangle(x, y, 1, 1));
			}
			else if (belongsToVillage && !Construction.Working && (isBlasting || IsPlayerDigging(x, y))) {
				Punish(village);
			}
		}

		/// <summary>Holding a block over another swaps them, which the game does not count as breaking or placing anything.</summary>
		public static void OnSwapped(int x, int y, bool belongsToVillage)
		{
			VillageState village = VillageSystem.Village;
			if (village == null || WorldGen.gen || Construction.Working)
				return;
			if (belongsToVillage)
				Punish(village);
		}

		// Furniture reports each of its tiles, so count one offence per tick at most.
		private static void Punish(VillageState village)
		{
			if (lastPenalty == Main.GameUpdateCount)
				return;
			lastPenalty = Main.GameUpdateCount;
			Reputation.Change(village, -VandalismPenalty);
			VillageSystem.Announce("Village.Vandalism");
		}

		private static bool IsPlayerDigging(int x, int y)
		{
			// Only this computer knows what its own player is aiming at.
			if (Main.netMode == NetmodeID.SinglePlayer && (Math.Abs(Player.tileTargetX - x) > AimMargin || Math.Abs(Player.tileTargetY - y) > AimMargin))
				return false;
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

		private static bool IsTheirs(int i, int j, int type)
		{
			if (!VillageProtection.TryGetCell(i, j, out Building b, out int x, out int y))
				return false;
			// An open door swings out over the tile beside it.
			if (type == TileID.OpenDoor)
				return b.Blueprint.Furnishings.Any(f => f.Tile == TileID.ClosedDoor && Math.Abs(f.X - x) <= 1 && y <= f.Y && y > f.Y - 3);
			return b.Blueprint.TileAt(x, y) == type || b.Blueprint.Furnishings.Any(f => f.Tile == type && Blueprint.Covers(f, x, y));
		}

		public override void KillTile(int i, int j, int type, ref bool fail, ref bool effectOnly, ref bool noItem)
		{
			if (!fail && !effectOnly && VillageSystem.Village != null)
				VillageProtection.OnRemoved(i, j, IsTheirs(i, j, type));
		}

		public override void ReplaceTile(int i, int j, int type, int targetType, int targetStyle)
		{
			if (VillageSystem.Village is not VillageState village)
				return;
			if (!village.IsPlayersTile(i, j))
				VillageProtection.OnSwapped(i, j, IsTheirs(i, j, type));
			VillageProtection.OnPlayerPlaced(i, j);
		}
	}

	public class VillageWalls : GlobalWall
	{
		public override void PlaceInWorld(int i, int j, int type, Item item) => VillageProtection.OnWallPlaced(i, j);

		private static bool IsTheirs(int i, int j, int type) =>
			VillageProtection.TryGetCell(i, j, out Building b, out int x, out int y) && b.Blueprint.WallAt(x, y) == type;

		public override void KillWall(int i, int j, int type, ref bool fail)
		{
			if (!fail && VillageSystem.Village != null)
				VillageProtection.OnWallRemoved(i, j, IsTheirs(i, j, type));
		}

		// Unlike blocks, walls have no hook of their own for this.
		public override void Load() => On_WorldGen.ReplaceWall += (orig, x, y, target) => {
			int before = Main.tile[x, y].WallType;
			bool swapped = orig(x, y, target);
			if (swapped && VillageSystem.Village is VillageState village) {
				if (!village.IsPlayersWall(x, y))
					VillageProtection.OnSwapped(x, y, IsTheirs(x, y, before));
				VillageProtection.OnWallPlaced(x, y);
			}
			return swapped;
		};
	}
}