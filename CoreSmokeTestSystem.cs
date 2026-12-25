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
			report.AppendLine($"START day {village.Day}, land {village.Left}..{village.Right}, reach {Roads.Reach(village)}, stock {string.Join("/", village.Stock)}, next {village.NextPlan?.Key}, site {village.Site?.Plan}, noRoom {village.NoRoom}");
			report.AppendLine("START buildings " + string.Join(" ", village.Buildings.Select(b => $"{b.Plan}{b.Level}@{b.Area.Left}-{b.Area.Right - 1},{b.GroundY}")));
			report.AppendLine("START quarries " + string.Join(" ", village.Quarries.Select(q => $"{q.Mouth.X},{q.Mouth.Y} depth {q.Depth} digger {q.Digger} exhausted {q.Exhausted}")));
			report.AppendLine("START sites: " + Quarry.Explain(village));
			for (int x = village.Left - 60; x < village.Right + 60; x += 4)
				report.AppendLine($"LAND {x} {Terrain.FindSurface(x, village.Hall.GroundY - 60)}");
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
			CheckObstructions(report, village, Check);
			CheckStorehouse(village, Check);
			CheckRepair(village, Check);
			CheckQuestsAndTrade(village, Check);
			CheckOutfits(report, village, Check);
			CheckTreasure(report, village, Check);
			CheckIslands(report, village, Check);
			CheckUnderworld(report, village, Check);
			CheckBosses(report, village, Check);

			// Map layers and textures exist only where there is a screen, so a server can only check that the picture was packed.
			Check("adventurer map icon packed", ModContent.GetInstance<HearthVale>().FileExists("Content/NPCs/AdventurerMapIcon.rawimg") || ModContent.GetInstance<HearthVale>().FileExists("Content/NPCs/AdventurerMapIcon.png"));
			report.AppendLine($"INFO map layer loaded here: {ModContent.GetInstance<AdventurerMapLayer>() != null}, has asset {ModContent.HasAsset("HearthVale/Content/NPCs/AdventurerMapIcon")}");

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
			if (village.NextPlan != null)
				report.AppendLine($"INFO unbuilt {string.Join(" ", village.UnbuiltPlans.Select(p => p.Key))}; quarries {string.Join(" ", village.Quarries.Select(q => q.Mouth.X))}; buildings {string.Join(" ", village.Buildings.Select(b => $"{b.Plan}@{b.Area.Left},{b.GroundY}"))}");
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
				report.AppendLine($"INFO quarry at {q.Mouth} depth {q.Depth}, digger {q.Digger}, exhausted {q.Exhausted} {q.ClosedBy}");
			report.AppendLine($"INFO explored {string.Join(" ", village.Explored.Select(p => $"{p.X},{p.Y}"))}; ore {village.Ore}, gear {village.Gear}, guards {village.GuardGear}, pick {village.PickTier}, next {Outfitting.FirstNeed(village)}, wanted {string.Join(" ", Outfitting.Wanted(village).Select(Lang.GetItemNameValue))}; ropes {CountTiles(TileID.Rope)}, lamp posts {CountTiles(TileID.WoodenBeam)}, slabs {CountTiles(TileID.StoneSlab)}, sunflowers {CountTiles(TileID.Sunflower)}");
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
					&& Enumerable.Range(route.Path[x - route.Left] + 1, 2).Any(y => Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.WoodenBeam) && IsWhole((x, route.Path[x - route.Left], route.Columns[x - route.Left].Land)));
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

		/// <summary>Puts the player's blocks in the way of a road, a villager, a building and a quarry in turn.</summary>
		private static void CheckObstructions(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			bool Told(string kind) => Obstructions.Kinds.Any(k => k.StartsWith(kind));
			void Put(int x, int y)
			{
				Main.tile[x, y].ClearTile();
				WorldGen.PlaceTile(x, y, TileID.StoneSlab, mute: true, forced: true);
				VillageProtection.OnPlayerPlaced(x, y);
			}
			void Take(int x, int y)
			{
				VillageProtection.OnRemoved(x, y, false);
				Main.tile[x, y].ClearTile();
				WorldGen.SquareTileFrame(x, y);
			}
			void Mend()
			{
				for (int i = 0; i < 20000 && Roads.Grade(village); i++) { }
				Obstructions.CheckRoad(village);
			}

			Mend();
			check($"no complaints without cause ({string.Join(" / ", Obstructions.Texts)})", !Obstructions.Kinds.Any());

			// A wall across the road, somewhere open with a home beyond it.
			var walk = new Roads.Walk(village);
			int hallRight = village.Hall.Area.Right;
			bool IsOpen(int x) => village.Buildings.All(b => x < b.Area.Left - 4 || x > b.Area.Right + 3) && village.Quarries.All(q => !q.Undermines(x, x));
			VillagerRecord sleeper = village.Villagers.Where(v => v.Profession is not (Profession.Guard or Profession.Adventurer or Profession.Quarrier) && VillageSystem.FindNpc(v.Id) != null)
				.FirstOrDefault(v => Wall(v) != null);
			int? Wall(VillagerRecord v)
			{
				int home = VillageSystem.HomeOf(v).Area.Center.X, hall = village.Hall.Area.Center.X;
				for (int x = Math.Min(home, hall); x < Math.Max(home, hall); x++) {
					if (IsOpen(x) && walk.RowAt(x) is int row && walk.RowAt(x - 1) == row && walk.RowAt(x + 1) == row && Terrain.IsGround(Main.tile[x, row]))
						return x;
				}
				return null;
			}
			if (sleeper != null && Wall(sleeper) is int at && walk.RowAt(at) is int road) {
				for (int y = road - 8; y < road; y++)
					Put(at, y);
				Mend();
				var blocked = new Roads.Walk(village);
				int side = Math.Sign(VillageSystem.HomeOf(sleeper).Area.Center.X - at), end = side > 0 ? blocked.Right : blocked.Left;
				// Sometimes the road can be ramped up over the wall, and then there is nothing to complain about.
				bool isCutOff = (at - end) * side >= 0;
				report.AppendLine($"INFO wall at {at}, road {road}, walk ends at {end}, cut off {isCutOff}");
				check($"blocked road noticed only if cut off ({Obstructions.Texts.FirstOrDefault()})", Told("Road") == isCutOff);
				Obstructions.CheckRoad(village);
				check("told only once a day", Obstructions.Kinds.Count(k => k.StartsWith("Road")) <= 1);

				NPC npc = VillageSystem.FindNpc(sleeper.Id);
				int from = isCutOff ? end - side : at - side * 12;
				npc.Bottom = new Vector2(from * 16 + 8, (blocked.RowAt(from) ?? road) * 16);
				npc.velocity = Vector2.Zero;
				Main.dayTime = false;
				for (int i = 0; i < 800; i++)
					npc.UpdateNPC(npc.whoAmI);
				Main.dayTime = true;
				report.AppendLine($"INFO {sleeper.Profession} went from {from} to {npc.Center.X / 16:0.0},{npc.Bottom.Y / 16:0.0}, wall {at}, home {VillageSystem.HomeOf(sleeper).Area}, {(npc.ModNPC as Villager)?.Activity}");
				check($"blocked villager speaks up ({Obstructions.Texts.LastOrDefault()})", Told("Travel") || !isCutOff || Math.Abs(npc.Center.X / 16 - at) > 5);

				check("the wall is left standing", Enumerable.Range(road - 8, 8).All(y => Main.tile[at, y].HasTile));
				for (int y = road - 8; y < road; y++)
					Take(at, y);
				Mend();
				walk = new Roads.Walk(village);
				report.AppendLine($"INFO afterwards {walk.Left}..{walk.Right}, {Obstructions.Texts.FirstOrDefault()}");
				if (Told("Road"))
					DrawMap(report, village);
				check("road notice withdrawn", !Told("Road"));
			}
			else {
				report.AppendLine("INFO no open road to block");
			}
			Obstructions.Reset();

			// One block where a wall should go up.
			Building tower = village.Buildings.Find(b => b.Plan == "Watchtower");
			var gap = Enumerable.Range(0, tower.Blueprint.Floor).SelectMany(y => Enumerable.Range(0, tower.Blueprint.Width).Select(x => new Point(x, y))).First(p => tower.Blueprint.TileAt(p.X, p.Y) == TileID.GrayBrick);
			(int gapX, int gapY) = (tower.Position.X + gap.X, tower.Position.Y + gap.Y);
			int people = village.Villagers.Count;
			tower.Complete = false;
			Put(gapX, gapY);
			for (int i = 0; i < 40000 && !tower.Complete; i++)
				Construction.Update(village, 1);
			check($"blocked build noticed ({Obstructions.Texts.FirstOrDefault()})", Told("Build") && Main.tile[gapX, gapY].TileType == TileID.StoneSlab);
			village.Villagers.RemoveRange(people, village.Villagers.Count - people);
			tower.Complete = true;
			Take(gapX, gapY);
			village[Good.Stone] = 100;
			for (int i = 0; i < 20000 && !Main.tile[gapX, gapY].HasTile; i++)
				Construction.Update(village, 1);
			check("build put right once the block is gone", !Told("Build") && Main.tile[gapX, gapY].TileType == TileID.GrayBrick);

			if (village.Quarries.Find(q => !q.Exhausted && !q.Arrived && q.Depth > 0) is Quarry quarry) {
				int below = quarry.Mouth.Y + 1 + quarry.Depth;
				Put(quarry.Mouth.X, below);
				for (int i = 0; i < 20 && !quarry.Exhausted && quarry.NextBlock(village) is Point p; i++)
					Construction.Dig(village, p.X, p.Y);
				check($"blocked quarry noticed ({Obstructions.Texts.LastOrDefault()})", Told("Quarry") && quarry.Exhausted);
				Take(quarry.Mouth.X, below);
				check("quarry opens again", !quarry.Exhausted && !Told("Quarry"));
			}
			Obstructions.Reset();
		}

		private static void CheckStorehouse(VillageState village, Action<string, bool> check)
		{
			for (int i = 0; i < 3; i++)
				village.Stock[i] = 100;
			Storehouse.Update(village);
			// In a world someone has played, they may have stored things of their own already.
			village.Credit.Clear();
			village.Thanked.Clear();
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
			int ownBars = chests.SelectMany(c => c.item).Where(i => !i.IsAir && i.type is ItemID.IronBar or ItemID.LeadBar).Sum(i => i.stack);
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
			int leftBars = chests.SelectMany(c => c.item).Where(i => !i.IsAir && i.type is ItemID.IronBar or ItemID.LeadBar).Sum(i => i.stack);
			check($"quest takes stored items first (had {ownBars}, now {leftBars}, pack {player.inventory[0].stack}, standing {village.Standing - standing})", leftBars == ownBars && player.inventory[0].stack == 2 && village.Standing == standing - 3);
		}

		/// <summary>Runs a quarry into rock that iron cannot break, and works up to a pickaxe that can.</summary>
		private static void CheckOutfits(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			(int gear, int guards, int pick) = (village.Gear, village.GuardGear, village.PickTier);
			(village.Gear, village.GuardGear, village.PickTier) = (0, 0, 0);
			var ores = new[] { ItemID.SilverOre, ItemID.TungstenOre, ItemID.GoldOre, ItemID.PlatinumOre, ItemID.DemoniteOre, ItemID.CrimtaneOre, ItemID.Hellstone };
			Storehouse.Update(village);
			foreach (int ore in ores)
				Storehouse.Spend(village, ore, 9999);
			int Here(int a, int b) => Outfitting.Wanted(village) is { Count: > 0 } w && (w[0] == a || w[0] == b) ? w[0] : 0;

			Quarry quarry = village.Quarries.Find(q => !q.Exhausted && !q.Arrived && q.Depth > 0);
			if (quarry?.NextBlock(village) is Point block) {
				Tile tile = Main.tile[block.X, block.Y];
				ushort was = tile.TileType;
				tile.TileType = TileID.Ebonstone;
				check("iron stops at ebonstone", Outfitting.IsStopped(village, quarry, block));
				report.AppendLine("INFO " + VillageSystem.Text("Village.NeedsPickaxe", "Ebonstone Block", Lang.GetItemNameValue(Outfitting.Pickaxe(village)), Outfitting.Need(village, Outfit.Pickaxe)));

				// The player's own ore is not theirs to use.
				int silver = Here(ItemID.SilverOre, ItemID.TungstenOre);
				check($"looks for silver or tungsten first ({Lang.GetItemNameValue(silver)})", silver != 0);
				Storehouse.Add(village, silver, 60);
				village.Credit[silver] = 60;
				Outfitting.Update(village);
				check("player's ore left alone", village.PickTier == 0 && village.GuardGear == 0);
				village.Credit.Remove(silver);
				Outfitting.Update(village);
				check("pickaxe comes before weapons", village.PickTier == 1 && village.GuardGear == 0);
				Outfitting.Update(village);
				check("then the guards", village.GuardGear == 1 && Storehouse.CountOwn(village, silver) == 20);
				check("still stopped", Outfitting.IsStopped(village, quarry, block));

				int gold = Here(ItemID.GoldOre, ItemID.PlatinumOre);
				check($"then gold or platinum ({Lang.GetItemNameValue(gold)})", gold != 0);
				Storehouse.Add(village, gold, 25);
				Outfitting.Update(village);
				int evil = Here(ItemID.DemoniteOre, ItemID.CrimtaneOre);
				check($"then demonite or crimtane ({Lang.GetItemNameValue(evil)})", village.PickTier == 2 && evil != 0);
				Storehouse.Add(village, evil, 25);
				Outfitting.Update(village);
				check($"digging goes on ({Lang.GetItemNameValue(Outfitting.Pickaxe(village))})", village.PickTier == 3 && !Outfitting.IsStopped(village, quarry, block) && quarry.HardRock == 0);
				check("no theft in any of this", !Storehouse.IsInUse(village) && Storehouse.CountOwn(village, evil) == 0);
				int standing = village.Standing;
				Storehouse.Update(village);
				check("smithing is not theft", village.Standing == standing);
				tile.TileType = was;
			}

			// Hunting for an ore should lead to it whenever some lies in reach of a cave.
			village.PickTier = 3;
			var start = new Point(village.Hall.Area.Center.X, village.Hall.GroundY - 1);
			var explored = village.Explored;
			village.Explored = new List<Point>();
			foreach (int item in new[] { ItemID.SilverOre, ItemID.TungstenOre, ItemID.GoldOre, ItemID.PlatinumOre }) {
				List<Point> route = CavePaths.Find(village, start, 200, mayDig: false, new[] { item });
				int near = route == null ? 0 : CavePaths.OresNear(village, route[^1]).Count(o => Ores.ItemFor(Main.tile[o.X, o.Y].TileType) == item);
				report.AppendLine($"INFO hunt for {Lang.GetItemNameValue(item)}: {(route == null ? "no way" : $"{route.Count} steps to {route[^1]}, {near} there")}");
			}
			village.Explored = explored;
			foreach (int ore in ores)
				Storehouse.Spend(village, ore, 9999);
			(village.Gear, village.GuardGear, village.PickTier) = (gear, guards, pick);
		}

		/// <summary>Sends an adventurer to a cave with a chest in it.</summary>
		private static void CheckTreasure(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			VillagerRecord record = village.Villagers.First(v => v.Profession == Profession.Adventurer);
			(int gear, int blade, int bow, List<int> worn) = (village.Gear, record.Blade, record.Bow, record.Worn.ToList());
			village.Gear = 0;
			(record.Blade, record.Bow) = (0, 0);
			record.Worn.Clear();

			// Better things are kept, worse ones handed back, and nothing goes missing.
			List<int> spare = Finds.Outfit(record, 0, new int[] { ItemID.HermesBoots, ItemID.Starfury, ItemID.WoodenSword, ItemID.FlareGun, ItemID.CloudinaBottle, ItemID.Shackle, ItemID.FlurryBoots, ItemID.GoldBow });
			report.AppendLine($"INFO keeps {string.Join(" ", new[] { record.Blade, record.Bow }.Concat(record.Worn).Select(Lang.GetItemNameValue))}; hands in {string.Join(" ", spare.Select(Lang.GetItemNameValue))}");
			check("takes the better sword, bow, boots and shackle", record.Blade == ItemID.Starfury && record.Bow == ItemID.GoldBow && record.Worn.Count == 2 && record.Worn.Contains(ItemID.Shackle) && spare.Count == 4);
			VillagerRecord copy = VillagerRecord.Load(record.Save());
			check("kit is saved", copy.Blade == record.Blade && copy.Bow == record.Bow && copy.Worn.SequenceEqual(record.Worn));
			spare = Finds.Outfit(record, Outfitting.BestGear, Array.Empty<int>());
			check("outgrown weapons are handed in", record.Bow == 0 && spare.Contains(ItemID.GoldBow));

			(record.Blade, record.Bow) = (0, 0);
			record.Worn.Clear();
			report.AppendLine($"INFO free chests in the world: {Treasure.All(village).Count}");
			var start = new Point(village.Hall.Area.Center.X, village.Hall.GroundY - 1);
			var explored = village.Explored;
			village.Explored = new List<Point>();
			List<Point> route = CavePaths.Find(village, start, 70, mayDig: false);
			if (route == null || VillageSystem.FindNpc(record.Id) is not NPC npc) {
				report.AppendLine("INFO no cave to hide a chest in");
			}
			else {
				Point end = route[^1];
				report.AppendLine($"INFO chest cave {route.Count} steps away");
				for (int x = end.X; x <= end.X + 1; x++) {
					for (int y = end.Y - 1; y <= end.Y + 1; y++) {
						Main.tile[x, y].ClearEverything();
						if (y == end.Y + 1)
							WorldGen.PlaceTile(x, y, TileID.Stone, mute: true, forced: true);
					}
				}
				int index = WorldGen.PlaceChest(end.X, end.Y);
				check("chest placed for the test", index >= 0);
				if (index >= 0) {
					Chest chest = Main.chest[index];
					void Fill()
					{
						chest.item[0].SetDefaults(ItemID.HermesBoots);
						chest.item[1].SetDefaults(ItemID.Starfury);
						chest.item[2].SetDefaults(ItemID.CloudinaBottle);
						chest.item[3].SetDefaults(ItemID.GoldBar);
						chest.item[3].stack = 9;
					}
					Fill();
					check("chest seen as treasure", Treasure.All(village).Contains(chest));
					int spot = VillageState.Pack(chest.x, chest.y);
					village.PlayerPlaced.Add(spot);
					check("player's chest left alone", !Treasure.All(village).Contains(chest) && Treasure.Take(village, chest).Count == 0 && !chest.item[0].IsAir);
					village.PlayerPlaced.Remove(spot);

					int bars = Storehouse.CountOwn(village, ItemID.GoldBar), bottles = Storehouse.CountOwn(village, ItemID.CloudinaBottle);
					// Leave only this one, so that they are sure to pick it.
					int[] others = Treasure.All(village).Where(c => c != chest).Select(c => VillageState.Pack(c.x, c.y)).ToArray();
					village.PlayerPlaced.UnionWith(others);
					string last = "";
					npc.life = npc.lifeMax;
					npc.Bottom = new Vector2(village.Hall.Area.Center.X * 16 + 8, village.Hall.GroundY * 16);
					var adventurer = (Adventurer)npc.ModNPC;
					adventurer.SetOutForTest(village);
					var system = ModContent.GetInstance<VillageSystem>();
					int i = 0;
					for (; i < 60000 && (Storehouse.CountOwn(village, ItemID.GoldBar) < bars + 9); i++) {
						Main.dayTime = true;
						Main.time = 10000;
						npc.UpdateNPC(npc.whoAmI);
						if (i % 60 == 0)
							Storehouse.Update(village);
						string state = $"{adventurer.Activity} {string.Join(" ", village.Explored.Select(p => $"{p.X},{p.Y}"))}";
						if (state != last)
							report.AppendLine($"TRIP {i} at {npc.Bottom.X / 16:0},{npc.Bottom.Y / 16:0} life {npc.life}: {last = state}");
					}
					village.PlayerPlaced.ExceptWith(others);
					report.AppendLine($"INFO trip took {i} ticks, looted {adventurer.LootedChest}, now {adventurer.Activity}, wears {string.Join(" ", record.Worn.Select(Lang.GetItemNameValue))}, wields {Lang.GetItemNameValue(record.Blade)}; chest at {chest.x},{chest.y}");
					check("chest looted and broken", !Main.tile[end.X, end.Y].HasTile || !TileID.Sets.BasicChest[Main.tile[end.X, end.Y].TileType]);
					check("boots and sword kept", record.Worn.Contains(ItemID.HermesBoots) && record.Blade == ItemID.Starfury);
					check("the rest is in the storehouse", Storehouse.CountOwn(village, ItemID.GoldBar) == bars + 9 && Storehouse.CountOwn(village, ItemID.CloudinaBottle) == bottles + 1);
				}
			}
			village.Explored = explored;
			village.Gear = gear;
			(record.Blade, record.Bow, record.Worn) = (blade, bow, worn);
		}

		/// <summary>Sends an adventurer up to a floating island, if this world has one that can be walked to.</summary>
		private static void CheckIslands(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			List<Chest> sky = Treasure.InSky(village);
			var start = new Point(village.Hall.Area.Center.X, village.Hall.GroundY - 1);
			var explored = village.Explored;
			village.Explored = new List<Point>();
			List<Point> route = CavePaths.FindIsland(village, start, 400, out int needed);
			report.AppendLine($"INFO islands {string.Join(" ", sky.Select(c => $"{c.x},{c.y}"))}; hall {start}; {(route == null ? "none in reach" : $"{route.Count} steps, {needed} rope, chest by {route[^1]}")}");
			VillagerRecord record = village.Villagers.First(v => v.Profession == Profession.Adventurer);
			if (route != null && VillageSystem.FindNpc(record.Id) is NPC npc) {
				var adventurer = (Adventurer)npc.ModNPC;
				(int blade, int bow, List<int> worn) = (record.Blade, record.Bow, record.Worn.ToList());
				Storehouse.Update(village);
				Storehouse.Spend(village, ItemID.Rope, 9999);
				void GoHome()
				{
					npc.life = npc.lifeMax;
					npc.Bottom = new Vector2(village.Hall.Area.Center.X * 16 + 8, village.Hall.GroundY * 16);
				}
				check("no climb without enough rope", CavePaths.FindIsland(village, start, needed - 1, out _) == null);
				Storehouse.Add(village, ItemID.Rope, needed + 40);
				// Half of it is the player's, stored for the purpose.
				village.Credit[ItemID.Rope] = needed / 2;
				int standing = village.Standing;
				int before = sky.Count;
				GoHome();
				adventurer.SetOutForTest(village);
				Storehouse.Update(village);
				check($"island comes first, using the player's rope too ({Storehouse.CountAll(village, ItemID.Rope)} left)", Storehouse.CountAll(village, ItemID.Rope) == 40 && village.Standing == standing);
				int i = 0;
				float highest = npc.Bottom.Y;
				for (; i < 60000 && !(adventurer.LootedChest && adventurer.Activity is Activity.Hauling or Activity.Resting); i++) {
					Main.dayTime = true;
					Main.time = 10000;
					npc.UpdateNPC(npc.whoAmI);
					highest = Math.Min(highest, npc.Bottom.Y);
				}
				int foot = route.FindIndex(p => p.Y == route[^1].Y || p.Y < start.Y - 60);
				report.AppendLine($"INFO climb took {i} ticks to height {highest / 16:0}, looted {adventurer.LootedChest}, rope hung {CountRope(route)}, kit {string.Join(" ", new[] { record.Blade, record.Bow }.Concat(record.Worn).Where(t => t != 0).Select(Lang.GetItemNameValue))}");
				check("island chest looted and broken", adventurer.LootedChest && Treasure.InSky(village).Count == before - 1);
				check("rope left hanging all the way", CountRope(route) >= needed - 2);
				(record.Blade, record.Bow, record.Worn) = (blade, bow, worn);
			}
			village.Explored = explored;
		}

		private static int CountRope(List<Point> route) => route.Distinct().Count(p => Main.tile[p.X, p.Y].HasTile && Main.tile[p.X, p.Y].TileType == TileID.Rope);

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
				.Concat(new[] { "Village.Theft", "Village.FinishedEmpty", "Village.Enlarging", "Village.Excavating", "Village.Returned", "Village.Equipped", "Village.IslandTrip", "Activities.Climbing", "Village.Kit", "Village.Rally", "Village.Joined", "Village.Dismissed", "Village.WillNotJoin", "Village.Prepared", "Village.ChallengeBegins", "Village.ChallengeWhen", "Village.AlreadyFighting", "Village.BossBeaten", "Village.BossEscaped", "Village.NoBosses", "Village.NotReadyStanding", "Village.NotReadyGear", "Village.NotReadyFighters", "Village.NotReadyCauseway", "Village.HornGiven", "Village.HornUnheard", "Village.ReachedUnderworld", "Village.CausewayDone", "Village.BlockedBuild", "Village.BlockedRoad", "Village.BlockedTravel", "Village.BlockedQuarry", "Village.ForgedPickaxe", "Village.ForgedGuards", "Village.ForgedAdventurers", "Village.NeedsPickaxe", "Village.HardRock", "Village.Need", "Village.SmithNeeds", "Activities.NeedsPickaxe", "Activities.Seeking", "Village.BlockedQuarrySite", "Village.Weary", "Village.Recovering", "Village.Rested", "Village.WouldRematch", "Village.BlockedCauseway", "Village.TheQuarry", "Village.TheCauseway", "Village.LeftOfHall", "Village.RightOfHall", "Village.Up", "Village.Down", "Buttons.Challenge", "Buttons.Join", "Buttons.Dismiss" }).Concat(Blueprint.All.Keys.Select(k => $"Buildings.{k}"));
			check("activity text present", texts.All(k => !VillageSystem.Text(k, "x", "x", "x", "x", "x", "x").Contains("Mods.HearthVale")));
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
				report.AppendLine($"INFO stopped by {quarry.ClosedBy}: " + string.Join(" ", Enumerable.Range(quarry.Mouth.X - 1, Quarry.Width + 2).Select(x => $"{Main.tile[x, row].TileType}/{Main.tile[x, row].WallType}/{Main.tile[x, row].LiquidAmount}")));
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
			int gear = village.Gear, guardGear = village.GuardGear;

			village.Gear = 0;
			check("not ready for the Eye without weapons", BossHunt.Ready(village).All(b => b.Key != "Eye"));
			village.Gear = village.GuardGear = Outfitting.BestGear;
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
			CheckRest(village, player, check);
			check("everyone went home", Main.npc.All(n => !n.active || n.ModNPC is not Villager { IsFollowing: true }));

			if (village.Causeway is Causeway way) {
				(bool eye, bool evil, bool bones) = (NPC.downedBoss1, NPC.downedBoss2, NPC.downedBoss3);
				NPC.downedBoss1 = NPC.downedBoss2 = NPC.downedBoss3 = true;
				village.RestedOn = 0;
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
			(village.Gear, village.GuardGear) = (gear, guardGear);
			Main.dayTime = true;
		}

		/// <summary>Follows on from a lost fight with the Eye: rest, win, rest again, and a rematch.</summary>
		private static void CheckRest(VillageState village, Player player, Action<string, bool> check)
		{
			bool downed = NPC.downedBoss1;
			int day = village.Day, standing = village.Standing;
			NPC.downedBoss1 = false;
			village.RestedOn = 0;
			Main.dayTime = false;
			BossHunt.Challenge(village, player);
			EndFight(village, player);
			check($"weary after a loss ({village.RestedOn - village.Day} days)", village.Weary && village.RestedOn == village.Day + 3);
			string answer = BossHunt.Challenge(village, player);
			check($"no challenge while weary ({answer})", BossHunt.Current == null && !NPC.AnyNPCs(NPCID.EyeofCthulhu));
			var copy = VillageState.Load(village.Save());
			check("rest is saved", copy.Weary && copy.RestedOn == village.RestedOn);

			void Win(string name)
			{
				village.Day = Math.Max(village.Day, village.RestedOn);
				BossHunt.Update(village);
				Main.dayTime = false;
				BossHunt.Challenge(village, player);
				check($"{name} begins", BossHunt.Current?.Key == "Eye");
				foreach (NPC npc in Main.ActiveNPCs) {
					if (npc.type == NPCID.EyeofCthulhu)
						npc.StrikeInstantKill();
				}
				village.Standing = 10;
				BossHunt.Update(village);
			}
			Win("second try");
			check($"victory counted ({village.Standing - 10}, rest {village.RestedOn - village.Day})", NPC.downedBoss1 && village.Standing == 15 && !village.Weary && village.RestedOn == village.Day + 2);
			Win("rematch");
			check($"rematch counted ({village.Standing - 10})", village.Standing == 11);

			EndFight(village, player);
			NPC.downedBoss1 = downed;
			(village.Day, village.Standing, village.RestedOn, village.Weary) = (day, standing, 0, false);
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
