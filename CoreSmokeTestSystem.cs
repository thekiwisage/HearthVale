using HearthVale.Common.Villages;
using Terraria.ModLoader;
#if DEBUG
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HearthVale.Common.Quests;
using HearthVale.Content.Items;
using HearthVale.Content.NPCs;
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

			// A block the player placed where the village would like to build must survive. On a hillside it would block the only road, so leave it out.
			int keepX = village.Hall.Area.Right + 8;
			int keepY = Terrain.FindSurface(keepX, village.Hall.GroundY - 60) - 1;
			if (Math.Abs(keepY + 1 - village.Hall.GroundY) > 3)
				keepY = 0;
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
				Check($"{b.Plan} blocks complete", MissingBlocks(report, b) == 0);
				// People stand still while time is sped up, and may be in the way of a door. It must be put right during the normal day below.
				if (missing.Any())
					report.AppendLine($"INFO {b.Plan} still lacks {string.Join(" ", missing)}");
			}
			DrawMap(report, village);
			int width = village.Buildings.Max(b => b.Area.Right) - village.Buildings.Min(b => b.Area.Left);
			report.AppendLine($"INFO village {width} wide, {village.Population} people, levels {string.Join(" ", village.Buildings.Select(b => b.Plan + b.Level))}");
			Check("some have upper floors and some cellars", village.Buildings.Count(b => b.Blueprint.Floor < b.Blueprint.Height - 1) >= 3 && village.Buildings.Count(b => b.Level > 1) >= 6);

			CheckWorkday(report, village, Check);
			DrawMap(report, village);
			CheckVillagers(report, village, Check);
			CheckPosts(report, village, Check);
			CheckStorehouse(village, Check);
			CheckRepair(village, Check);
			CheckQuestsAndTrade(village, Check);
			CheckUnderworld(report, village, Check);
			CheckBosses(report, village, Check);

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
			report.AppendLine($"INFO stopped on day {village.Day}, noRoom={village.NoRoom}, missing {village.NextPlan?.Key ?? "nothing"}, land={village.Left}..{village.Right}, site={village.Site?.Plan ?? "none"}");
		}

		/// <summary>Runs one whole day at normal speed and watches what everyone does with it.</summary>
		private static void CheckWorkday(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			var system = ModContent.GetInstance<VillageSystem>();
			VillageSystem.SpawnMissingVillagers();
			var time = village.Villagers.ToDictionary(v => v.Id, _ => new Dictionary<Activity, int>());
			for (int i = 0; i < 3; i++)
				village.Stock[i] = 100;
			int trees = CountTrees(village), mostCarried = 0;
			Main.dayTime = true;
			const int ticks = (int)Main.dayLength;
			for (int i = 0; i < ticks; i++) {
				system.PostUpdateWorld();
				foreach (NPC npc in Main.ActiveNPCs) {
					npc.UpdateNPC(npc.whoAmI);
					if (npc.ModNPC is Villager v && v.VillagerId >= 0)
						time[v.VillagerId][v.Activity] = time[v.VillagerId].GetValueOrDefault(v.Activity) + 1;
					if (npc.ModNPC is Villager w)
						mostCarried = Math.Max(mostCarried, w.Burden);
				}
				for (int j = 0; j < Main.maxItems; j++) {
					if (Main.item[j].active)
						Main.item[j].UpdateItem(j);
				}
			}
			foreach (VillagerRecord v in village.Villagers) {
				report.AppendLine($"INFO {v.Profession} day: " + string.Join(", ", time[v.Id].OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value * 100 / ticks}%")));
				check($"{v.Profession} works", new[] { Activity.Working, Activity.Collecting, Activity.Hauling, Activity.Exploring, Activity.Returning }.Sum(a => time[v.Id].GetValueOrDefault(a)) > ticks / 10);
			}
			report.AppendLine($"INFO stock after a day {string.Join("/", village.Stock)}, trees {trees} -> {CountTrees(village)}");
			report.AppendLine($"INFO reach {Roads.Reach(village)} of {village.Left}..{village.Right}, buildings {village.Buildings.Min(b => b.Area.Left)}..{village.Buildings.Max(b => b.Area.Right)}");
			foreach (Quarry q in village.Quarries)
				report.AppendLine($"INFO quarry at {q.Mouth} depth {q.Depth}, digger {q.Digger}, exhausted {q.Exhausted}");
			report.AppendLine($"INFO explored {string.Join(" ", village.Explored.Select(p => $"{p.X},{p.Y}"))}; ore {village.Ore}, gear {village.Gear}; ropes {CountTiles(TileID.Rope)}, lamp posts {CountTiles(TileID.WoodenBeam)}, slabs {CountTiles(TileID.StoneSlab)}, sunflowers {CountTiles(TileID.Sunflower)}");
			int shafts = 0;
			for (int x = village.Left - 100; x < village.Right + 100; x++) {
				for (int y = 100; y < Main.maxTilesY - 300; y++) {
					if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.Rope && !(Main.tile[x, y - 1].HasTile && Main.tile[x, y - 1].TileType == TileID.Rope))
						shafts++;
				}
			}
			report.AppendLine($"INFO rope lines {shafts}");
			report.AppendLine($"INFO most carried {mostCarried}");
			check("adventurers explored", time.Values.Any(t => t.GetValueOrDefault(Activity.Exploring) > 0));
			check("arms hold plenty", mostCarried >= 30);
			(int reachLeft, int reachRight) = Roads.Reach(village);
			foreach (int edge in new[] { reachLeft, reachRight }) {
				if (edge > village.Buildings.Min(b => b.Area.Left) && edge < village.Buildings.Max(b => b.Area.Right)) {
					int middle = (new Roads.Walk(village).RowAt(edge) ?? 0) + 2;
					report.AppendLine($"INFO road ends at {edge}, floor {middle - 2}, planned " + string.Join(" ", Enumerable.Range(edge - 4, 9).Select(x => Roads.Plan(village).Path[x - Roads.Plan(village).Left])));
					for (int y = Math.Max(60, middle - 12); y < middle + 14; y++)
						report.AppendLine($"ROAD {y} " + string.Join(" ", Enumerable.Range(edge - 6, 13).Select(x => Main.tile[x, y].HasTile ? $"{Main.tile[x, y].TileType,3}{(village.IsPlayerPlaced(x, y) ? "p" : Main.tile[x, y].Slope == SlopeType.Solid ? " " : "s")}" : Main.tile[x, y].LiquidAmount > 0 ? "  ~ " : "  . ")));
				}
			}
			check("every building reachable", village.Buildings.All(b => b.Area.Left >= reachLeft && b.Area.Right - 1 <= reachRight));
			check("woodcutter brings wood", village[Good.Wood] > 140);
			check("quarrier brings stone", village[Good.Stone] > 125);
			check("farmers bring food", village[Good.Food] > 125);
			check("quarry dug", village.Quarries.Any(q => q.Depth > 5));
			foreach (Building b in village.Buildings) {
				var missing = b.Blueprint.Furnishings.Where(f => !Blueprint.IsFurnished(b, f)).Select(f => $"{f.Tile}@{f.X},{f.Y}");
				check($"{b.Plan} complete after a day {string.Join(" ", missing)}", !missing.Any() && MissingBlocks(report, b) == 0);
			}
		}

		private static int CountTiles(int type)
		{
			int count = 0;
			for (int x = VillageSystem.Village.Left - 100; x < VillageSystem.Village.Right + 100; x++) {
				for (int y = 100; y < Main.maxTilesY - 300; y++) {
					if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == type)
						count++;
				}
			}
			return count;
		}

		private static int CountTrees(VillageState village)
		{
			int trees = 0;
			for (int x = village.Left - 15; x <= village.Right + 15; x++) {
				int y = Terrain.FindSurface(x, village.Hall.GroundY - 60) - 5;
				if (y > 0 && Main.tile[x, y].HasTile && TileID.Sets.IsATreeTrunk[Main.tile[x, y].TileType])
					trees++;
			}
			return trees;
		}

		/// <summary>Grows saplings where posts should stand, some wild and some the player's, and has the road put right.</summary>
		private static void CheckPosts(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			void Explain(string when)
			{
				foreach (var p in Posts().Where(p => !IsWhole(p)))
					report.AppendLine($"INFO post {when} at {p.X}, {p.Path} to {p.Land}: " + string.Join(" ", Enumerable.Range(p.Path, p.Land - p.Path + 1).Select(y => !Main.tile[p.X, y].HasTile ? (Main.tile[p.X, y].LiquidAmount > 0 ? "~" : ".") : TileID.Search.GetName(Main.tile[p.X, y].TileType) + (village.IsPlayerPlaced(p.X, y) ? "(player)" : ""))));
			}
			void Finish()
			{
				for (int i = 0; i < 20000 && Roads.Grade(village); i++) { }
			}
			List<(int X, int Path, int Land)> Posts()
			{
				Roads.Route route = Roads.Plan(village);
				return Enumerable.Range(0, route.Path.Length).Where(i => route.IsBridge(i) && route.Columns[i].Land - route.Path[i] is > 4 and <= 45)
					.Select(i => (X: route.Left + i, Path: route.Path[i], route.Columns[i].Land))
					.Where(p => Enumerable.Range(p.Path + 1, p.Land - p.Path - 1).Any(y => Main.tile[p.X, y].HasTile && Main.tile[p.X, y].TileType == TileID.WoodenBeam)).ToList();
			}
			// A post may run through an adventurer's platform on its way down.
			bool IsWhole((int X, int Path, int Land) p) =>
				Enumerable.Range(p.Path + 1, p.Land - p.Path - 1).All(y => Main.tile[p.X, y].HasTile && Main.tile[p.X, y].TileType is TileID.WoodenBeam or TileID.Platforms);
			// The post that gave way should stand close by instead, on ground of any depth.
			bool HasMoved(Point sapling)
			{
				Roads.Route route = Roads.Plan(village);
				return Enumerable.Range(sapling.X - 6, 13).Any(x => x != sapling.X && x >= route.Left && x < route.Left + route.Path.Length && route.IsBridge(x - route.Left)
					&& Main.tile[x, route.Path[x - route.Left] + 1].TileType == TileID.WoodenBeam && IsWhole((x, route.Path[x - route.Left], route.Columns[x - route.Left].Land)));
			}

			Finish();
			var posts = Posts();
			Explain("before");
			check($"posts reach the ground ({posts.Count(IsWhole)} of {posts.Count})", posts.All(IsWhole));

			var wild = new List<int>();
			var planted = new List<Point>();
			foreach (var post in posts) {
				// Saplings need soil, and die in water.
				if (Main.tile[post.X, post.Land - 1].LiquidAmount > 0 || Main.tile[post.X, post.Land - 2].LiquidAmount > 0)
					continue;
				Main.tile[post.X, post.Land].TileType = TileID.Grass;
				Construction.Square(post.X, post.Land);
				bool isPlayers = (wild.Count + planted.Count) % 2 == 1;
				for (int y = post.Land - 2; y < post.Land; y++) {
					Tile tile = Main.tile[post.X, y];
					tile.TileType = TileID.Saplings;
					tile.TileFrameX = 0;
					tile.TileFrameY = (short)((y - post.Land + 2) * 18);
				}
				if (isPlayers) {
					village.PlayerPlaced.Add(VillageState.Pack(post.X, post.Land - 1));
					planted.Add(new Point(post.X, post.Land - 1));
				}
				else {
					wild.Add(post.X);
				}
			}
			Finish();
			var after = Posts();
			Explain("after");
			report.AppendLine($"INFO wild {string.Join(",", wild)} planted {string.Join(",", planted.Select(p => p.X))} posts {string.Join(",", posts.Select(p => p.X))} -> {string.Join(",", after.Select(p => p.X))}");
			check($"posts still whole among saplings ({wild.Count} wild, {planted.Count} planted, {after.Count(IsWhole)} of {after.Count} posts whole)",
				planted.All(HasMoved) && after.All(IsWhole) && wild.All(x => after.Any(p => p.X == x)));
			check("player's saplings left alone", planted.All(p => Main.tile[p.X, p.Y].HasTile && Main.tile[p.X, p.Y].TileType == TileID.Saplings));
			check("road settles", !Roads.Grade(village));
			foreach (Point p in planted)
				village.PlayerPlaced.Remove(VillageState.Pack(p.X, p.Y));
			Finish();
		}

		private static void CheckStorehouse(VillageState village, Action<string, bool> check)
		{
			for (int i = 0; i < 3; i++)
				village.Stock[i] = 100;
			Storehouse.Update(village);
			Building building = Storehouse.Find(village);
			Chest[] chests = Main.chest.Where(c => c != null && building.Whole.Contains(c.x, c.y)).ToArray();
			Item Shelf(int type) => chests.SelectMany(c => c.item).FirstOrDefault(i => i.type == type && !i.IsAir);
			check("chests show the stock", chests.Length == 8 && Shelf(ItemID.Wood)?.stack == 100 && Shelf(ItemID.StoneBlock)?.stack == 100 && Shelf(ItemID.Apple)?.stack == 20);

			int standing = village.Standing;
			Shelf(ItemID.Wood).stack -= 30;
			Storehouse.Update(village);
			check("theft noticed", village[Good.Wood] == 70 && village.Standing == standing - 3);

			int ore = Shelf(ItemID.IronOre)?.stack ?? 0;
			Storehouse.Add(village, ItemID.IronOre, 5);
			Storehouse.Update(village);
			check("finds stored without complaint", Shelf(ItemID.IronOre)?.stack == ore + 5 && village.Standing == standing - 3);

			// What the player stores is theirs to take back, whatever kind of wood it is.
			Item free = chests.SelectMany(c => c.item).First(i => i.IsAir);
			free.SetDefaults(ItemID.Ebonwood);
			free.stack = 80;
			Storehouse.Update(village);
			check("gift noticed", village[Good.Wood] == 150 && village.Standing == standing - 1 && Shelf(ItemID.Ebonwood)?.stack == 80);
			for (int i = 0; i < 3; i++) {
				Shelf(ItemID.Ebonwood).stack = 1;
				Storehouse.Update(village);
				Shelf(ItemID.Ebonwood).stack = 80;
				Storehouse.Update(village);
			}
			Shelf(ItemID.Ebonwood).TurnToAir();
			Storehouse.Update(village);
			check($"own goods taken back freely ({village[Good.Wood]}, {village.Standing - standing})", village[Good.Wood] == 70 && village.Standing == standing - 1);
			Shelf(ItemID.Wood).stack -= 20;
			Storehouse.Update(village);
			check("taking more is still theft", village.Standing == standing - 3);

			// Quests look in the storehouse as well as in the pack.
			Item bars = chests.SelectMany(c => c.item).First(i => i.IsAir);
			bars.SetDefaults(ItemID.IronBar);
			bars.stack = 7;
			Storehouse.Update(village);
			var player = new Player();
			player.inventory[0].SetDefaults(ItemID.LeadBar);
			player.inventory[0].stack = 5;
			Quest forge = Quest.Story.First(q => q.Key == "Forge");
			check("stored items count for quests", forge.Progress(village, player, 0, 0) == 10);
			forge.Collect(village, player);
			Storehouse.Update(village);
			check("quest takes stored items first", Shelf(ItemID.IronBar) == null && player.inventory[0].stack == 2 && village.Standing == standing - 3);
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
							report.AppendLine($"INFO {npc.TypeName} was stuck at {bx},{by}, walking {npc.direction}, {(npc.ModNPC as Villager)?.Activity}, tick {i}, now at {npc.Center / 16}");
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
			QuestLog log = village.Quests = new QuestLog();
			int standing = village.Standing;
			log.Talk(village, player, ref offered);
			check("story offered", offered == Quest.Story[0]);
			log.Talk(village, player, ref offered);
			check("story accepted", log.StoryAccepted && offered == null);
			log.Talk(village, player, ref offered);
			check("story handed in and paid", log.StoryStage == 1 && village.Standing == standing + 10 && Deniers() == 10);
			Quest first = Quest.Story[0];
			var bare = new VillageState { Buildings = { village.Hall } };
			check("first quest counts what is given", first.Progress(bare, player, 0, 12) == 12 && first.Progress(bare, player, 0, 99) == first.Required && first.Progress(village, player, 0, 0) == first.Required);

			// Whatever is in the storehouse would be used first.
			foreach (Item item in Main.chest.Where(c => c != null).SelectMany(c => c.item).Where(i => i.type == ItemID.Gel))
				item.TurnToAir();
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
			var old = QuestLog.Load(new TagCompound { ["storyStage"] = 1, ["storyAccepted"] = true });
			check("old seal quest replaced by a gentler one", old.Story?.Key == "Stores" && !old.StoryAccepted);
			var texts = Enum.GetNames<Profession>().SelectMany(p => new[] { $"Activities.Working.{p}", $"Activities.Traveling.{p}" })
				.Concat(Enum.GetNames<Activity>().Where(a => a is not ("Working" or "Traveling")).Select(a => $"Activities.{a}"))
				.Concat(new[] { "Village.Theft", "Village.FinishedEmpty", "Village.Enlarging", "Village.Excavating", "Village.Returned", "Village.BetterGear", "Village.Rally", "Village.Joined", "Village.Dismissed", "Village.WillNotJoin", "Village.Prepared", "Village.ChallengeBegins", "Village.ChallengeWhen", "Village.AlreadyFighting", "Village.BossBeaten", "Village.BossEscaped", "Village.NoBosses", "Village.NotReadyStanding", "Village.NotReadyGear", "Village.NotReadyFighters", "Village.NotReadyCauseway", "Village.HornGiven", "Village.HornUnheard", "Village.ReachedUnderworld", "Village.CausewayDone", "Buttons.Challenge", "Buttons.Join", "Buttons.Dismiss" }).Concat(Blueprint.All.Keys.Select(k => $"Buildings.{k}"));
			check("activity text present", texts.All(k => !VillageSystem.Text(k, "x", "x", "x", "x", "x").Contains("Mods.HearthVale")));
			check("quest text present", keys.All(k => !k.Contains("Mods.HearthVale")));
		}

		/// <summary>Follows one shaft all the way down, through lava, and sees the causeway laid.</summary>
		private static void CheckUnderworld(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			Quarry quarry = village.Quarries.Find(q => !q.Exhausted && q.Depth > 0);
			if (quarry == null) {
				report.AppendLine("INFO no quarry to follow down; " + Quarry.Explain(village));
				return;
			}
			int right = quarry.Mouth.X + Quarry.Width, lake = quarry.Mouth.Y + quarry.Depth + 25;
			for (int x = quarry.Mouth.X - 6; x < right + 6; x++) {
				for (int y = lake; y < lake + 12; y++) {
					Tile tile = Main.tile[x, y];
					tile.ClearEverything();
					tile.LiquidAmount = 255;
					tile.LiquidType = LiquidID.Lava;
				}
			}

			// A cave beside the shaft, with something in it to find.
			int cave = quarry.Mouth.Y + 24;
			int blocks = Descend(village, quarry, () => quarry.Depth > 60);
			for (int x = right; x < right + 25; x++) {
				for (int y = cave - 3; y <= cave; y++)
					Main.tile[x, y].ClearEverything();
				WorldGen.PlaceTile(x, cave + 1, TileID.Stone, mute: true, forced: true);
				WorldGen.PlaceTile(x, cave - 4, x > right + 18 ? TileID.Gold : TileID.Stone, mute: true, forced: true);
			}
			WorldGen.PlaceTile(right + 25, cave, TileID.Stone, mute: true, forced: true);
			CheckCaveInShaft(report, village, quarry, cave, check);

			blocks += Descend(village, quarry, () => quarry.Arrived);
			check($"shaft reaches the underworld (depth {quarry.Depth}, {blocks} blocks, exhausted {quarry.Exhausted})", quarry.Arrived && village.Causeway != null);
			if (!quarry.Arrived) {
				int row = quarry.Mouth.Y + 1 + quarry.Depth;
				report.AppendLine("INFO stopped by " + string.Join(" ", Enumerable.Range(quarry.Mouth.X - 1, Quarry.Width + 2).Select(x => $"{Main.tile[x, row].TileType}/{Main.tile[x, row].WallType}/{Main.tile[x, row].LiquidAmount}")));
				return;
			}

			Causeway way = village.Causeway;
			int Wet() => Enumerable.Range(quarry.Mouth.X, Quarry.Width).Sum(x => Enumerable.Range(quarry.Mouth.Y + 1, quarry.Depth).Count(y => Main.tile[x, y].LiquidAmount > 0));
			int Unlaid() => Enumerable.Range(way.Left, way.Right - way.Left + 1).Count(x => way.Work(village, x, apply: false));
			for (int i = 0; i < 2000; i++)
				Liquid.UpdateLiquid();
			check($"shaft stays dry ({Wet()} wet)", Wet() == 0);

			// The quarrier climbs down there and gets to work.
			int before = Unlaid();
			NPC digger = VillageSystem.FindNpc(quarry.Digger);
			Main.dayTime = true;
			Main.time = 0;
			var system = ModContent.GetInstance<VillageSystem>();
			int lowest = 0;
			for (int i = 0; i < 30000 && digger != null; i++) {
				digger.UpdateNPC(digger.whoAmI);
				lowest = Math.Max(lowest, (int)(digger.Bottom.Y / 16));
			}
			check($"quarrier lays the causeway ({before} -> {Unlaid()}, got to row {lowest}, {(digger?.ModNPC as Villager)?.Activity})", Unlaid() < before - 20);

			for (int pass = 0; pass < 20 && way.NextColumn(village) != null; pass++) {
				for (int x = way.Left; x <= way.Right; x++)
					way.Work(village, x, apply: true);
				for (int i = 0; i < 300; i++)
					Liquid.UpdateLiquid();
			}
			check($"causeway finished ({Unlaid()} left)", way.IsWalkable(village));
			village.CausewayOpened = way.IsWalkable(village);
			var houses = Causeway.FindHouses(way.Left + 1, way.Right - 1);
			int met = houses.Count(h => way.RowAt(h.Sill.X) == h.Sill.Y);
			check($"causeway meets doors ({met} of {houses.Count}: {string.Join(" ", houses.Select(h => $"{h.Sill.X},{h.Sill.Y}/{way.RowAt(h.Sill.X)}"))})", houses.Count == 0 || met > 0);
			int blocked = Enumerable.Range(way.Left, way.Right - way.Left + 1).Count(x => Enumerable.Range(1, 3).Any(up => Terrain.IsGround(Main.tile[x, way.RowAt(x) - up]) && Main.tile[x, way.RowAt(x) - up].TileType != TileID.ClosedDoor && !Main.tileContainer[Main.tile[x, way.RowAt(x) - up - 1].TileType]));
			foreach (int x in Enumerable.Range(way.Left, way.Right - way.Left + 1)) {
				foreach (int up in Enumerable.Range(1, 3)) {
					Tile t = Main.tile[x, way.RowAt(x) - up];
					if (Terrain.IsGround(t) && t.TileType != TileID.ClosedDoor)
						report.AppendLine($"INFO causeway blocked at {x} by {TileID.Search.GetName(t.TileType)}, {up} up, under {Main.tile[x, way.RowAt(x) - up - 1].TileType}");
				}
			}
			check($"causeway is clear to run along ({blocked} blocked)", blocked == 0);
			int top = Enumerable.Range(way.Left, way.Right - way.Left + 1).Min(way.RowAt) - 12;
			for (int y = top; y < top + 60; y++) {
				report.Append($"HELL {y} ");
				for (int x = way.Left; x <= way.Right; x += 2) {
					Tile t = Main.tile[x, y];
					report.Append(way.RowAt(x) == y ? (t.HasTile ? '=' : '!') : !t.HasTile ? (t.LiquidAmount > 0 ? '~' : t.WallType != WallID.None ? ':' : ' ') : t.TileType is TileID.ClosedDoor or TileID.OpenDoor ? 'D' : Causeway.IsRuin(t) ? 'B' : Terrain.IsGround(t) ? '#' : 'f');
				}
				report.AppendLine();
			}
		}

		/// <summary>Digs without waiting for anyone to walk there.</summary>
		private static int Descend(VillageState village, Quarry quarry, Func<bool> done)
		{
			int blocks = 0;
			while (!done() && quarry.NextBlock(village) is Point block) {
				Construction.Dig(village, block.X, block.Y);
				quarry.Cover(block);
				blocks++;
			}
			return blocks;
		}

		private static void CheckCaveInShaft(StringBuilder report, VillageState village, Quarry quarry, int cave, Action<string, bool> check)
		{
			var explored = village.Explored.ToList();
			var middle = new Point(quarry.Mouth.X + Quarry.Width + 12, cave);
			village.Explored.RemoveAll(p => Math.Abs(p.X - middle.X) + Math.Abs(p.Y - middle.Y) < 60);
			var start = new Point(quarry.Mouth.X - 2, Terrain.FindSurface(quarry.Mouth.X - 2, village.Hall.GroundY - 60) - 1);
			List<Point> route = null;
			for (int i = 0; i < 60; i++) {
				route = CavePaths.Find(village, start, 400, mayDig: false);
				if (route == null || Math.Abs(route[^1].Y - cave) < 3 && route[^1].X >= quarry.Mouth.X + Quarry.Width && route[^1].X < quarry.Mouth.X + Quarry.Width + 25)
					break;
				if (Math.Abs(route[^1].X - middle.X) + Math.Abs(route[^1].Y - middle.Y) > 60)
					village.Explored.Add(route[^1]);
			}
			village.Explored = explored;
			if (route == null) {
				int gap = Enumerable.Range(quarry.Mouth.Y + 1, 30).FirstOrDefault(y => Enumerable.Range(quarry.Mouth.X, Quarry.Width).Any(x => Terrain.IsGround(Main.tile[x, y]) || Main.tile[x, y].LiquidAmount > 0));
				report.AppendLine($"INFO shaft mouth {quarry.Mouth}, obstructed at row {gap}, underground {CavePaths.IsUnderground(new Point(quarry.Mouth.X + Quarry.Width + 10, cave))}, explored {explored.Count}");
				for (int y = quarry.Mouth.Y - 5; y < cave + 3; y++) {
					report.Append($"NEAR {y} ");
					for (int x = quarry.Mouth.X - 8; x < quarry.Mouth.X + Quarry.Width + 27; x++) {
						Tile t = Main.tile[x, y];
						report.Append(!t.HasTile ? (t.LiquidAmount > 0 ? '~' : ' ') : t.TileType == TileID.Platforms ? (t.Slope == SlopeType.Solid ? '=' : t.Slope == SlopeType.SlopeDownLeft ? '\\' : '/') : Terrain.IsGround(t) ? '#' : 'f');
					}
					report.AppendLine();
				}
			}
			check($"way from the shaft into a cave ({route?.Count ?? 0} steps from {start})", route != null);
			if (route != null) {
				check("the way goes down the shaft", route.Count(p => CavePaths.IsInShaft(village, p)) > 15);
				int leap = Enumerable.Range(1, route.Count - 1).Max(i => Math.Abs(route[i].X - route[i - 1].X) + Math.Abs(route[i].Y - route[i - 1].Y));
				check($"the way has no gaps ({leap})", leap <= 2);
			}
		}

		/// <summary>Calls for a boss at home and one far away, and sees who turns up.</summary>
		private static void CheckBosses(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			foreach (Boss b in BossHunt.All)
				check($"{b.Key} has a name and conditions", !(b.Name + b.When).Contains("Mods."));
			Player player = Main.player[0];
			player.active = true;
			player.dead = false;
			player.statLife = player.statLifeMax = player.statLifeMax2 = 400;
			player.statDefense = Player.DefenseStat.Default + 20;
			player.Bottom = new Vector2(village.Hall.Area.Center.X * 16, village.Hall.GroundY * 16);
			player.ZoneOverworldHeight = true;
			village.Standing = 10;
			int ore = village.Ore;

			village.Ore = 0;
			check("not ready for the Eye without weapons", BossHunt.Ready(village).All(b => b.Key != "Eye"));
			village.Ore = 1000;
			BossHunt.Update(village);
			check("readiness announced once", village.Heralded.Contains("Eye") && village.Heralded.Distinct().Count() == village.Heralded.Count);
			Main.dayTime = true;
			BossHunt.Challenge(village, player);
			check("no Eye by day", BossHunt.Current == null);

			Main.dayTime = false;
			Main.time = 0;
			report.AppendLine("INFO night challenge: " + BossHunt.Challenge(village, player));
			check("Eye comes at night", BossHunt.Current?.Key == "Eye" && NPC.AnyNPCs(NPCID.EyeofCthulhu));
			BossHunt.Update(village);
			(int lost, HashSet<Profession> joined) = Fight(report, village, player, NPCID.EyeofCthulhu, 2400);
			check($"villagers hurt the Eye ({lost})", lost > 200);
			check("adventurers and guards both came", joined.Contains(Profession.Adventurer) && joined.Contains(Profession.Guard));
			EndFight(village, player);
			check("everyone went home", Main.npc.All(n => !n.active || n.ModNPC is not Villager { IsFollowing: true }));

			if (village.Causeway is Causeway way) {
				(bool eye, bool evil, bool bones) = (NPC.downedBoss1, NPC.downedBoss2, NPC.downedBoss3);
				NPC.downedBoss1 = NPC.downedBoss2 = NPC.downedBoss3 = true;
				player.ZoneOverworldHeight = false;
				player.ZoneUnderworldHeight = true;
				player.Bottom = new Vector2(way.Start * 16, way.RowAt(way.Start) * 16);
				string answer = BossHunt.Challenge(village, player);
				check($"Wall of Flesh answers in the underworld ({answer})", BossHunt.Current?.Key == "WallOfFlesh" && NPC.AnyNPCs(NPCID.WallofFlesh));
				(lost, joined) = Fight(report, village, player, NPCID.WallofFlesh, 1500);
				check($"villagers hurt the Wall ({lost})", lost > 0);
				check("only adventurers came", joined.SetEquals(new[] { Profession.Adventurer }));
				EndFight(village, player);
				(NPC.downedBoss1, NPC.downedBoss2, NPC.downedBoss3) = (eye, evil, bones);
				player.ZoneUnderworldHeight = false;
			}
			player.active = false;
			village.Ore = ore;
			Main.dayTime = true;
		}

		private static (int Lost, HashSet<Profession> Joined) Fight(StringBuilder report, VillageState village, Player player, int type, int ticks)
		{
			var joined = new HashSet<Profession>();
			int lost = 0, deaths = village.Villagers.Count(v => !v.Alive), farthest = 0;
			int i = 0;
			for (; i < ticks; i++) {
				NPC boss = Main.npc.FirstOrDefault(n => n.active && n.type == type);
				if (boss == null)
					break;
				// Run ahead of the Wall, as anyone would.
				if (type == NPCID.WallofFlesh) {
					Causeway way = village.Causeway;
					int x = Math.Clamp((int)(boss.Center.X / 16) + boss.direction * 30, way.Left, way.Right);
					player.Bottom = new Vector2(x * 16 + 8, way.RowAt(x) * 16);
				}
				lost = Math.Max(lost, boss.lifeMax - boss.life);
				foreach (NPC npc in Main.ActiveNPCs) {
					npc.UpdateNPC(npc.whoAmI);
					if (npc.active && npc.ModNPC is Villager { IsFollowing: true } v) {
						joined.Add(village.Find(v.VillagerId).Profession);
						if (i > 120)
							farthest = Math.Max(farthest, (int)(npc.Distance(player.Center) / 16));
					}
				}
				foreach (Projectile p in Main.ActiveProjectiles)
					p.Update(p.whoAmI);
			}
			report.AppendLine($"INFO fight with {type}: {i} ticks, boss lost {lost}, joined {string.Join(" ", joined)}, deaths {village.Villagers.Count(v => !v.Alive) - deaths}, farthest {farthest}");
			return (lost, joined);
		}

		private static void EndFight(VillageState village, Player player)
		{
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.ModNPC is not Villager)
					npc.active = false;
			}
			foreach (Projectile p in Main.ActiveProjectiles)
				p.active = false;
			BossHunt.Update(village);
			foreach (VillagerRecord v in village.Villagers)
				v.Alive = true;
			VillageSystem.SpawnMissingVillagers();
			for (int i = 0; i < 5; i++) {
				foreach (NPC npc in Main.ActiveNPCs)
					npc.UpdateNPC(npc.whoAmI);
			}
		}

		private static void DrawMap(StringBuilder report, VillageState village)
		{
			int left = village.Buildings.Min(b => b.Area.Left) - 12, right = village.Buildings.Max(b => b.Area.Right) + 12;
			int top = village.Buildings.Min(b => b.Area.Top) - 3, bottom = village.Buildings.Max(b => b.Area.Bottom) + 24;
			for (int y = top; y < bottom; y++) {
				report.Append($"MAP {left},{y} ");
				for (int x = left; x < right; x++) {
					Tile t = Main.tile[x, y];
					report.Append(!t.HasTile ? (t.LiquidAmount > 0 ? '~' : t.WallType != WallID.None ? ':' : ' ')
						: t.TileType == TileID.ClosedDoor ? 'D'
						: t.TileType == TileID.Trees ? 'T'
						: t.TileType == TileID.Platforms ? (t.Slope == SlopeType.SlopeDownLeft ? '\\' : t.Slope != 0 ? '/' : '=') : t.TileType == TileID.WoodenBeam ? '|' : t.TileType == TileID.StoneSlab ? '_' : t.TileType == TileID.Torches ? 'i' : t.TileType == TileID.Sunflower ? 'Y'
							: Terrain.IsGround(t) ? (Terrain.IsNatural(t) ? '#' : 'B') : Terrain.IsNatural(t) ? ',' : 'f');
				}
				report.AppendLine();
			}
		}
#endif
	}
}
