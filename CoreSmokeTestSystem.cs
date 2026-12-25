using HearthVale.Common.Villages;
using Terraria.ModLoader;
#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;
using HearthVale.Common.Quests;
using HearthVale.Content.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader.IO;
#endif

namespace HearthVale
{
	/// <summary>Checks the mod's own data as it loads, so mistakes show up at once and not hours into a world.</summary>
	public class CoreSmokeTestSystem : ModSystem
	{
		public override void PostSetupContent()
		{
			foreach (Blueprint plan in Blueprint.All.Values)
				plan.Validate();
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
				if (VillageSystem.Village is VillageState village)
					Report(report, village);
				else
					report.AppendLine("FAIL no village");
			}
			catch (Exception e) {
				report.AppendLine("FAIL " + e);
			}
			File.WriteAllText(path, report.ToString());
			Environment.Exit(0);
		}

		private static void Report(StringBuilder report, VillageState village)
		{
			void Check(string name, bool passed) => report.AppendLine($"{(passed ? "ok  " : "FAIL")} {name}");

			report.AppendLine($"INFO spawn=({Main.spawnTileX},{Main.spawnTileY}) hall={village.Hall.Area}");
			Check("vanilla housing refused", !WorldGen.StartRoomCheck(village.Hall.Area.Center.X, village.Hall.GroundY - 2));

			// A block the player placed where the village would like to build must survive.
			int keepX = village.Hall.Area.Right + 8;
			int keepY = Terrain.FindSurface(keepX, village.Hall.GroundY - 60) - 1;
			if (keepY > 0) {
				WorldGen.KillTile(keepX, keepY, noItem: true);
				WorldGen.PlaceTile(keepX, keepY, TileID.Dirt, mute: true, forced: true);
				VillageProtection.OnPlayerPlaced(keepX, keepY);
			}

			GrowVillage(report, village);
			Check("everything built", village.NextPlan == null && village.Site == null);
			if (keepY > 0)
				Check("player's block untouched", Main.tile[keepX, keepY].HasTile && Main.tile[keepX, keepY].TileType == TileID.Dirt);

			foreach (Building b in village.Buildings) {
				var missing = b.Blueprint.Furnishings.Where(f => !Blueprint.IsFurnished(b, f)).Select(f => $"{f.Tile}@{f.X},{f.Y}");
				Check($"{b.Plan} complete {string.Join(" ", missing)}", !missing.Any() && MissingBlocks(report, b) == 0);
			}
			DrawMap(report, village);

			CheckVillagers(report, village, Check);
			CheckRepair(village, Check);
			CheckQuestsAndTrade(village, Check);

			var copy = VillageState.Load(village.Save());
			Check("save round trip", Bytes(copy).SequenceEqual(Bytes(village)));
		}

		private static byte[] Bytes(VillageState village)
		{
			using var stream = new MemoryStream();
			TagIO.ToStream(village.Save(), stream, compress: false);
			return stream.ToArray();
		}

		private static int MissingBlocks(StringBuilder report, Building b)
		{
			int missing = 0;
			for (int y = 0; y < b.Blueprint.Height; y++) {
				for (int x = 0; x < b.Blueprint.Width; x++) {
					Tile tile = Main.tile[b.Position.X + x, b.Position.Y + y];
					int type = b.Blueprint.TileAt(x, y);
					if (type >= 0 && (!tile.HasTile || tile.TileType != type) || b.Blueprint.WallAt(x, y) != WallID.None && tile.WallType == WallID.None)
					{
						missing++;
						report.AppendLine($"INFO {b.Plan} wants block {type} wall {b.Blueprint.WallAt(x, y)} at {x},{y}, found {(tile.HasTile ? tile.TileType : -1)} wall {tile.WallType}, player {VillageSystem.Village.IsPlayerPlaced(b.Position.X + x, b.Position.Y + y)}");
					}
				}
			}
			return missing;
		}

		/// <summary>Plays out days at high speed until the village is finished.</summary>
		private static void GrowVillage(StringBuilder report, VillageState village)
		{
			var system = ModContent.GetInstance<VillageSystem>();
			Main.dayRate = 20;
			int built = village.Buildings.Count(b => b.Complete);
			for (int day = 0; day < 40 && (village.NextPlan != null || village.Site != null); day++) {
				Main.dayTime = true;
				for (int i = 0; i < Main.dayLength / 20; i++) {
					system.PostUpdateWorld();
					int now = village.Buildings.Count(b => b.Complete);
					if (now > built) {
						built = now;
						report.AppendLine($"INFO day {village.Day}: {village.Buildings[now - 1].Plan} done; stock {string.Join("/", village.Stock)}; people {village.Population}");
					}
				}
				Main.dayTime = false;
				system.PostUpdateWorld();
			}
			Main.dayRate = 1;
			report.AppendLine($"INFO stopped on day {village.Day}, noRoom={village.NoRoom}, land={village.Left}..{village.Right}, site={village.Site?.Plan ?? "none"}");
		}

		private static void CheckVillagers(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			VillageSystem.SpawnMissingVillagers();
			check("everyone spawned", village.Villagers.All(v => VillageSystem.FindNpc(v.Id) != null));

			foreach (bool day in new[] { true, false }) {
				Main.dayTime = day;
				int jumps = 0;
				for (int i = 0; i < 12000; i++) {
					foreach (NPC npc in Main.ActiveNPCs) {
						Vector2 before = npc.position;
						npc.UpdateNPC(npc.whoAmI);
						if (npc.Distance(before + npc.Size / 2) > 64) {
							jumps++;
							int bx = (int)((before.X + 9) / 16), by = (int)((before.Y + 40) / 16);
							report.AppendLine($"INFO {npc.TypeName} was stuck at {bx},{by}, walking {npc.direction}");
							for (int y = by - 6; y <= by + 2; y++) {
								report.Append("NEAR ");
								for (int x = bx - 10; x <= bx + 10; x++) {
									Tile t = Main.tile[x, y];
									report.Append(x == bx && y == by - 1 ? '@' : !t.HasTile ? '.' : t.TileType == TileID.ClosedDoor ? 'D' : t.TileType == TileID.OpenDoor ? 'O' : Terrain.IsGround(t) ? '#' : 'f');
								}
								report.AppendLine();
							}
						}
					}
				}
				report.AppendLine($"INFO moved by rescue (day={day}): {jumps}");
				foreach (VillagerRecord v in village.Villagers) {
					NPC npc = VillageSystem.FindNpc(v.Id);
					if (npc == null)
						check($"{v.Profession} still present (day={day})", false);
					else if (!day && v.Profession == Profession.Guard)
						check($"Guard on watch outside (at {npc.Center.X / 16:0.0}, home {VillageSystem.HomeOf(v).Area})", Math.Abs(npc.Center.X / 16 - VillageSystem.HomeOf(v).Area.Center.X) < VillageSystem.HomeOf(v).Area.Width / 2 + 5);
					else if (!day)
						check($"{v.Profession} home at night (at {npc.Center.X / 16:0.0},{npc.Bottom.Y / 16:0.0} facing {npc.direction}, home {VillageSystem.HomeOf(v).Area})", VillageSystem.HomeOf(v).Area.Contains(npc.Center.ToTileCoordinates()));
				}
			}

			NPC reeve = VillageSystem.FindNpc(0);
			reeve.position.X = (village.Right + 50) * 16;
			reeve.UpdateNPC(reeve.whoAmI);
			check("strays rescued", Math.Abs(reeve.Center.X / 16 - village.Hall.Area.Center.X) < 5);

			reeve.StrikeInstantKill();
			bool died = !village.Find(0).Alive;
			var system = ModContent.GetInstance<VillageSystem>();
			Main.dayTime = false;
			system.PostUpdateWorld();
			Main.dayTime = true;
			system.PostUpdateWorld();
			check("dead replaced at dawn", died && village.Find(0).Alive);

			// Everyone should win a one-on-one with a zombie that fights back, at night when zombies stay.
			Main.dayTime = false;
			VillageSystem.SpawnMissingVillagers();
			foreach (VillagerRecord v in village.Villagers) {
				NPC npc = VillageSystem.FindNpc(v.Id);
				if (npc == null) {
					check($"{v.Profession} present to fight", false);
					continue;
				}
				npc.life = npc.lifeMax;
				check($"{v.Profession} beats a zombie", Duel(report, v, npc, 40));
			}
			VillagerRecord guard = village.Villagers.Find(v => v.Profession == Profession.Guard);
			NPC guardNpc = VillageSystem.FindNpc(guard.Id);
			check("guard shoots at range", Duel(report, guard, guardNpc, 240));
			Main.dayTime = true;
		}

		/// <summary>Pits one villager against a zombie, with everyone else out of it.</summary>
		private static bool Duel(StringBuilder report, VillagerRecord record, NPC villager, int distance)
		{
			// Open ground above the hall, so walls do not decide the matter.
			int x = VillageSystem.Village.Hall.Area.Center.X, floor = VillageSystem.Village.Hall.Area.Top - 12;
			for (int i = x - 30; i <= x + 30; i++) {
				Main.tile[i, floor].ClearEverything();
				WorldGen.PlaceTile(i, floor, TileID.Stone, mute: true, forced: true);
			}
			villager.Bottom = new Vector2(x * 16, floor * 16);
			villager.velocity = Vector2.Zero;
			// Monsters vanish at once when nobody is playing, so stand someone in, on the far side of the villager.
			Player bystander = Main.player[0];
			bystander.active = true;
			bystander.dead = false;
			bystander.Bottom = new Vector2(x * 16 - 320, floor * 16);
			NPC zombie = NPC.NewNPCDirect(villager.GetSource_FromAI(), new Vector2(x * 16 + distance, floor * 16), NPCID.Zombie);
			int arrows = 0, ticks = 0;
			for (; ticks < 1800 && zombie.active && villager.active; ticks++) {
				villager.UpdateNPC(villager.whoAmI);
				zombie.UpdateNPC(zombie.whoAmI);
				foreach (Projectile p in Main.ActiveProjectiles) {
					if (p.type == ProjectileID.WoodenArrowFriendly) {
						arrows = Math.Max(arrows, 1);
						p.Update(p.whoAmI);
					}
				}
			}
			report.AppendLine($"INFO {record.Profession} vs zombie: {ticks} ticks, zombie {zombie.life} at {zombie.Center / 16}, villager at {villager.Center / 16} with {villager.life}/{villager.lifeMax}, arrows {arrows}");
			bool won = zombie.life <= 0 && villager.active && (distance < 100 || arrows > 0);
			zombie.active = false;
			bystander.active = false;
			for (int i = x - 30; i <= x + 30; i++)
				WorldGen.KillTile(i, floor, noItem: true);
			return won;
		}

		private static void CheckRepair(VillageState village, Action<string, bool> check)
		{
			village[Good.Wood] = village[Good.Stone] = 100;
			Building hall = village.Hall;
			int x = hall.Position.X + 2, y = hall.Position.Y + 7;
			WorldGen.KillTile(x, y, noItem: true);
			bool broken = !Main.tile[x, y].HasTile;
			var system = ModContent.GetInstance<VillageSystem>();
			for (int i = 0; i < 3000; i++)
				system.PostUpdateWorld();
			check("damage repaired", broken && Main.tile[x, y].HasTile);
		}

		private static void CheckQuestsAndTrade(VillageState village, Action<string, bool> check)
		{
			var player = new Player();
			int Deniers() => player.CountItem(ModContent.ItemType<Denier>()) + Main.item.Where(i => i.active && i.type == ModContent.ItemType<Denier>()).Sum(i => i.stack);

			Quest offered = null;
			QuestLog log = village.Quests;
			int standing = village.Standing;
			log.Talk(village, player, ref offered);
			check("story offered", offered == Quest.Story[0]);
			log.Talk(village, player, ref offered);
			check("story accepted", log.StoryAccepted && offered == null);
			log.Talk(village, player, ref offered);
			check("story handed in and paid", log.StoryStage == 1 && village.Standing == standing + 10 && Deniers() == 10);

			log.StoryAccepted = true;
			log.Errand = Quest.Errands.First(q => q.Key == "Gel");
			log.ErrandAccepted = true;
			player.inventory[0].SetDefaults(ItemID.Gel);
			player.inventory[0].stack = 25;
			log.Talk(village, player, ref offered);
			check("errand takes only what it asks", player.inventory[0].stack == 5 && log.Errand == null);

			village[Good.Wood] = 90;
			player.inventory[0].SetDefaults(ItemID.Wood);
			player.inventory[0].stack = 50;
			player.inventory[1].SetDefaults(ItemID.Wood);
			player.inventory[1].stack = 50;
			player.inventory[1].favorited = true;
			Economy.BuyFrom(player, village);
			check("village buys only what it needs", village[Good.Wood] == 100 && player.inventory[0].stack == 40 && player.inventory[1].stack == 50);

			check("shops registered", new[] { "Merchant", "Blacksmith" }.All(n => NPCShopDatabase.TryGetNPCShop($"HearthVale/{n}/Shop", out _)));
			string[] keys = Quest.Story.Concat(Quest.Errands).SelectMany(q => new[] { q.Title, q.Offer, q.Thanks }).ToArray();
			check("quest text present", keys.All(k => !k.Contains("Mods.HearthVale")));
		}

		private static void DrawMap(StringBuilder report, VillageState village)
		{
			int left = village.Buildings.Min(b => b.Area.Left) - 12, right = village.Buildings.Max(b => b.Area.Right) + 12;
			int top = village.Buildings.Min(b => b.Area.Top) - 3, bottom = village.Buildings.Max(b => b.Area.Bottom) + 4;
			for (int y = top; y < bottom; y++) {
				report.Append($"MAP {left},{y} ");
				for (int x = left; x < right; x++) {
					Tile t = Main.tile[x, y];
					report.Append(!t.HasTile ? (t.LiquidAmount > 0 ? '~' : t.WallType != WallID.None ? ':' : ' ')
						: t.TileType == TileID.ClosedDoor ? 'D'
						: t.TileType == TileID.Trees ? 'T'
						: Terrain.IsGround(t) ? (Terrain.IsNatural(t) ? '#' : 'B') : Terrain.IsNatural(t) ? ',' : 'f');
				}
				report.AppendLine();
			}
		}
#endif
	}
}
