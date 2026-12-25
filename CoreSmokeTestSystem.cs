using HearthVale.Common.Villages;
using Terraria.ModLoader;
#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;
using Terraria;
using Terraria.ID;
#endif

namespace HearthVale
{
	/// <summary>Checks the mod's own data as it loads, so mistakes show up at once and not hours into a world.</summary>
	public class CoreSmokeTestSystem : ModSystem
	{
		public override void PostSetupContent()
		{
			Blueprint.Hall.Validate();
			Mod.Logger.Info("Smoke test passed.");
		}

#if DEBUG
		// Automated check for a throwaway server: if HEARTHVALE_SELFTEST names a file, write a
		// report about the loaded world there and quit. Does nothing otherwise.
		public override void PostWorldLoad()
		{
			string path = Environment.GetEnvironmentVariable("HEARTHVALE_SELFTEST");
			if (string.IsNullOrEmpty(path) || !Main.dedServ)
				return;

			var report = new StringBuilder();
			try {
				Report(report);
			}
			catch (Exception e) {
				report.AppendLine("FAILED: " + e);
			}
			File.WriteAllText(path, report.ToString());
			Environment.Exit(0);
		}

		private static void Report(StringBuilder report)
		{
			VillageState village = VillageSystem.Village;
			if (village == null) {
				report.AppendLine("NO VILLAGE");
				return;
			}

			report.AppendLine($"spawn=({Main.spawnTileX},{Main.spawnTileY}) hall={village.Hall} land={village.Left}..{village.Right}");
			foreach (Furnishing f in Blueprint.Hall.Furnishings) {
				Tile tile = Main.tile[village.Hall.X + f.X, village.Hall.Y + f.Y];
				if (!tile.HasTile || tile.TileType != f.Tile)
					report.AppendLine($"MISSING tile {f.Tile} at {f.X},{f.Y} (found {(tile.HasTile ? tile.TileType : -1)})");
			}
			DrawMap(report, village);

			report.AppendLine($"names unique={village.Villagers.Select(v => v.Name).Distinct().Count() == village.Villagers.Count}");
			VillageSystem.SpawnMissingVillagers();
			foreach (VillagerRecord v in village.Villagers) {
				foreach (bool day in new[] { true, false }) {
					NPC npc = VillageSystem.FindNpc(v.Id);
					if (npc == null) {
						report.AppendLine($"{v.Name} ({v.Profession}) NOT SPAWNED");
						continue;
					}
					Main.dayTime = day;
					float min = float.MaxValue, max = float.MinValue;
					for (int i = 0; i < 18000 && npc.active; i++) {
						npc.UpdateNPC(npc.whoAmI);
						min = Math.Min(min, npc.Center.X / 16);
						max = Math.Max(max, npc.Center.X / 16);
					}
					report.AppendLine($"{v.Name} ({v.Profession}) day={day} active={npc.active} x={min:0}..{max:0} end=({npc.Center.X / 16:0},{npc.Bottom.Y / 16:0})");
				}
			}
			foreach (Furnishing f in Blueprint.Hall.Furnishings) {
				if (f.Tile == TileID.ClosedDoor)
					report.AppendLine($"door {f.X} shut at end={Main.tile[village.Hall.X + f.X, village.Hall.Y + f.Y].TileType == TileID.ClosedDoor}");
			}
			CheckRescueAndReplacement(report, village);
		}

		private static void CheckRescueAndReplacement(StringBuilder report, VillageState village)
		{
			NPC npc = VillageSystem.FindNpc(0);
			npc.position.X = (village.Right + 50) * 16;
			npc.UpdateNPC(npc.whoAmI);
			report.AppendLine($"rescued={Math.Abs(npc.Center.X / 16 - village.Hall.Center.X) < 5}");

			npc.StrikeInstantKill();
			bool died = !village.Find(0).Alive && VillageSystem.FindNpc(0) == null;
			VillageSystem system = ModContent.GetInstance<VillageSystem>();
			Main.dayTime = false;
			system.PostUpdateWorld();
			bool stayedDead = !village.Find(0).Alive;
			Main.dayTime = true;
			system.PostUpdateWorld();
			VillageSystem.SpawnMissingVillagers();
			report.AppendLine($"died={died} stayedDeadOvernight={stayedDead} replacedAtDawn={VillageSystem.FindNpc(0) != null}");
		}

		private static void DrawMap(StringBuilder report, VillageState village)
		{
			for (int y = village.Hall.Top - 6; y < village.Hall.Bottom + 8; y++) {
				for (int x = village.Hall.Left - 25; x < village.Hall.Right + 25; x++) {
					Tile t = Main.tile[x, y];
					char c = !t.HasTile ? (t.LiquidAmount > 0 ? '~' : t.WallType != WallID.None ? ':' : ' ')
						: t.TileType == TileID.ClosedDoor ? 'D'
						: t.TileType == TileID.Trees ? 'T'
						: Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType] ? '#' : 'f';
					report.Append(c);
				}
				report.AppendLine();
			}
		}
#endif
	}
}