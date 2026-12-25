#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HearthVale.Common.Villages;
using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale
{
	/// <summary>Sends a guard up the watchtower in raids with one raider who never moves, and puts whatever could go wrong in the way.</summary>
	internal static class WatchtowerTests
	{
		// The row of the tower's roof, and how far anyone may move in one tick.
		private const int Roof = 1;
		private const float LongestStep = 24;

		public static void Run(StringBuilder report, VillageState village, Action<string, bool> check)
		{
			check("the lookout has something to say", !VillageSystem.Text("Activities.OnTower").Contains("Mods."));
			VillageSystem.SpawnMissingVillagers();
			if (village.Buildings.Find(b => b.Plan == "Watchtower" && b.Complete) is not Building tower || Guards().Count < 2) {
				report.AppendLine("INFO no watchtower to man, or nobody to spare for it");
				return;
			}

			(bool day, double time, bool blood, int invasion) = (Main.dayTime, Main.time, Main.bloodMoon, Main.invasionType);
			(int next, int fought, int side, bool tonight, bool bandits, bool warned) = (village.NextRaid, village.RaidsFought, village.RaidSide, village.IsRaidTonight, village.IsBanditRaid, village.HasWarned);
			(int victory, int defeat, int death, bool repair) = (village.LastVictory, village.LastDefeat, village.LastDeath, village.NeedsRepair);
			var places = Guards().ToDictionary(g => ((Villager)g.ModNPC).VillagerId, g => (g.Bottom, g.life));
			Player player = Main.player[0];
			(bool isPlaying, bool isDead, Vector2 stand, int standing) = (player.active, player.dead, player.position, village.Standing);
			player.active = false;
			(Main.dayTime, Main.time, Main.bloodMoon, Main.invasionType) = (false, 6000, false, 0);
			try {
				Play(report, village, tower, check);
			}
			finally {
				Clear();
				foreach (NPC guard in Guards()) {
					var villager = (Villager)guard.ModNPC;
					villager.LeaveCourseForTest();
					villager.ForgetPlansForTest();
					guard.velocity = Vector2.Zero;
					if (places.TryGetValue(villager.VillagerId, out var was))
						(guard.Bottom, guard.life) = (was.Bottom, was.life);
				}
				Obstructions.Reset();
				(player.active, player.dead, player.position, village.Standing) = (isPlaying, isDead, stand, standing);
				(Main.dayTime, Main.time, Main.bloodMoon, Main.invasionType) = (day, time, blood, invasion);
				(village.NextRaid, village.RaidsFought, village.RaidSide, village.IsRaidTonight, village.IsBanditRaid, village.HasWarned) = (next, fought, side, tonight, bandits, warned);
				(village.LastVictory, village.LastDefeat, village.LastDeath, village.NeedsRepair) = (victory, defeat, death, repair);
			}
		}

		private static void Play(StringBuilder report, VillageState village, Building tower, Action<string, bool> check)
		{
			Rectangle area = tower.Area;
			Player player = Main.player[0];
			int damage = Raids.DamageTo(tower);
			var leaps = new Dictionary<int, float>();
			village.RaidSide = -1;

			void Begin()
			{
				Raids.Reset();
				village.IsRaidTonight = true;
				Raids.Update(village);
			}
			// Nobody else moves, and no more raiders come, because Raids.Update is not called again.
			int Watch(int ticks, IReadOnlyList<NPC> who, Func<bool> done)
			{
				for (int i = 0; i < ticks; i++) {
					if (done())
						return i;
					foreach (NPC npc in who.Where(n => n.active)) {
						Vector2 before = npc.position;
						npc.UpdateNPC(npc.whoAmI);
						leaps[npc.whoAmI] = Math.Max(leaps.GetValueOrDefault(npc.whoAmI), Vector2.Distance(before, npc.position));
					}
					foreach (Projectile p in Main.ActiveProjectiles)
						p.Update(p.whoAmI);
				}
				return ticks;
			}
			// Shoots at the raider until one arrow hits. Says where the arrows ended up if none does.
			int Shoot(NPC lookout, NPC at)
			{
				var ends = new Dictionary<int, Vector2>();
				int life = at.life;
				// Whoever else hit it gave it a push, and it is never updated, so it would seem to be on the move for ever.
				at.velocity = Vector2.Zero;
				int took = Watch(900, new[] { lookout }, () => {
					foreach (Projectile p in Main.ActiveProjectiles)
						ends[p.identity] = p.Center / 16;
					return at.life < life;
				});
				if (at.life == life) {
					report.AppendLine($"INFO missed: {string.Join(" ", ends.Values.Select(e => $"{e.X:0.0},{e.Y:0.0}"))}; others about {string.Join(" ", Main.npc.Where(n => n.active && n != at && n.CanBeChasedBy() && n.Distance(lookout.Center) < 65 * 16).Select(n => $"{n.TypeName}@{n.Center.X / 16:0},{n.Center.Y / 16:0}"))}");
					Point mark = at.Center.ToTileCoordinates(), eyes = lookout.Center.ToTileCoordinates();
					for (int y = Math.Min(mark.Y, eyes.Y) - 6; y <= Math.Max(mark.Y, eyes.Y) + 4; y++)
						report.AppendLine($"SHOT {y} " + string.Concat(Enumerable.Range(Math.Min(mark.X, eyes.X) - 4, Math.Abs(mark.X - eyes.X) + 9).Select(x => x == mark.X && y == mark.Y ? '@' : !Main.tile[x, y].HasTile ? ' ' : Terrain.IsGround(Main.tile[x, y]) ? '#' : '-')));
				}
				return took;
			}
			// Everyone back on the ground beside the tower with no raid on, so that whoever has had a turn may go again.
			void Ready()
			{
				Clear();
				List<NPC> guards = Guards();
				void Rest(NPC guard)
				{
					((Villager)guard.ModNPC).LeaveCourseForTest();
					((Villager)guard.ModNPC).ForgetPlansForTest();
					guard.velocity = Vector2.Zero;
					guard.life = guard.lifeMax;
				}
				guards.ForEach(Rest);
				Watch(3, guards, () => false);
				guards.ForEach(Rest);
				for (int i = 0; i < guards.Count; i++)
					guards[i].Bottom = new Vector2((i == 0 ? area.Left - 2 : area.Right + i) * 16 + 8, tower.GroundY * 16);
				leaps.Clear();
			}
			NPC Lookout() => Guards().Find(IsUp);
			Vector2 Eyes(int side) => new(side < 0 ? area.Left * 16 - 8 : area.Right * 16 + 8, (tower.Position.Y + Roof) * 16 - 24);

			// Somewhere on the ground that can be hit from the top. Hills or other buildings may hide all of it.
			Point? InView(int side)
			{
				Vector2 eyes = Eyes(side);
				var walk = new Roads.Walk(village);
				for (int gap = 18; gap < 36; gap++) {
					int x = side < 0 ? area.Left - gap : area.Right - 1 + gap;
					if (walk.RowAt(x) is not int row)
						continue;
					var corner = new Vector2(x * 16 - 1, row * 16 - 40);
					// Down in a valley they may be too far off to be noticed.
					if (Vector2.Distance(Eyes(-side), corner) > 47 * 16)
						continue;
					if (!Collision.SolidCollision(corner, 18, 38) && Collision.CanHitLine(eyes - new Vector2(5), 10, 10, corner, 18, 40))
						return new Point(x, row);
				}
				return null;
			}
			void Break(int row)
			{
				for (int column = 0; column < area.Width; column++) {
					if (tower.Blueprint.TileAt(column, row) == TileID.Platforms)
						Construction.Wreck(area.X + column, area.Y + row);
				}
			}
			void Mend(int row)
			{
				for (int column = 0; column < area.Width; column++) {
					if (tower.Blueprint.TileAt(column, row) == TileID.Platforms && !Main.tile[area.X + column, area.Y + row].HasTile)
						WorldGen.PlaceTile(area.X + column, area.Y + row, TileID.Platforms, mute: true, forced: true);
				}
			}

			// Near enough to go up for, and in view if anywhere is.
			Point? left = InView(-1), right = InView(1);
			Point near = left ?? right ?? new Point(area.Left - 30, tower.GroundY);
			NPC raider = null;
			NPC GoUp(int ticks = 1500)
			{
				raider = Put(near);
				Begin();
				Watch(ticks, Guards(), () => Lookout() != null);
				return Lookout();
			}

			// Up, shooting to both sides, and down again.
			Ready();
			int first = near.X < area.Center.X ? area.X + 1 : area.Right - 2;
			Dictionary<int, int> mirrored = Guards().ToDictionary(g => g.whoAmI, g => Mirrored(g));
			NPC lookout = GoUp();
			check($"a guard goes up the watchtower in a raid ({string.Join(" ", Guards().Select(g => $"{g.Center.X / 16:0},{g.Bottom.Y / 16:0}"))}, tower {area})", lookout != null);
			if (lookout == null)
				return;
			check("the lookout stands on the roof", Math.Abs(lookout.Bottom.Y - (tower.Position.Y + Roof) * 16) < 1 && Math.Abs(lookout.Center.X - first * 16 - 8) < 1);
			int most = 1;
			Watch(200, Guards(), () => {
				most = Math.Max(most, Guards().Count(g => IsUp(g) || g.Bottom.Y < (area.Top + 5) * 16 && area.Contains(g.Center.ToTileCoordinates())));
				return false;
			});
			check("only one guard goes up", most == 1);
			if (left != null) {
				Clear(raiders: false);
				int life = raider.life;
				int took = Shoot(lookout, raider);
				report.AppendLine($"INFO lookout hits a raider at {raider.Center / 16} after {took} ticks, from {lookout.Center / 16}");
				check("arrows from the watchtower reach the ground", raider.life < life);
			}
			else {
				report.AppendLine("INFO nowhere to the left of the watchtower can be seen from the top");
			}
			raider.active = false;
			if (right is Point there) {
				Clear(raiders: false);
				raider = Put(there);
				int life = raider.life;
				// One high up on a hill can be in view from the near side as well, and then there is no need to cross.
				bool isInViewAlready = Collision.CanHitLine(Eyes(-1) - new Vector2(5), 10, 10, raider.position, raider.width, raider.height);
				int took = Shoot(lookout, raider);
				bool isAcross = Math.Abs(lookout.Center.X - (area.Right - 2) * 16 - 8) < 1;
				report.AppendLine($"INFO lookout {(isAcross ? "crosses over and hits" : "aims for")} a raider at {raider.Center / 16} after {took} ticks, from {lookout.Center / 16}, in view already {isInViewAlready}");
				check("the lookout changes sides where that is needed", raider.life < life && IsUp(lookout) && (isAcross || isInViewAlready));
			}
			else {
				report.AppendLine("INFO nowhere to the right of the watchtower can be seen from the top");
			}
			Clear();
			Watch(900, new[] { lookout }, () => IsDown(lookout));
			check($"the lookout comes down after the raid (at {lookout.Center.X / 16:0.0},{lookout.Bottom.Y / 16:0.0}, tower {area})", lookout.active && IsDown(lookout) && Math.Abs(lookout.Bottom.Y - tower.GroundY * 16) < 2
				&& area.Contains(lookout.Center.ToTileCoordinates()) && !Collision.SolidCollision(lookout.position + new Vector2(4, 4), lookout.width - 8, lookout.height - 16));
			check($"up and down on foot ({leaps.GetValueOrDefault(lookout.whoAmI):0} pixels at most)", leaps.GetValueOrDefault(lookout.whoAmI) <= LongestStep && Mirrored(lookout) == mirrored[lookout.whoAmI]);

			// Someone has to meet them on the ground.
			Ready();
			Put(near);
			NPC alone = Guards()[0];
			var others = Main.npc.Where(n => n.active && n != alone && n.ModNPC is Guard or Adventurer).ToList();
			others.ForEach(n => n.active = false);
			try {
				Begin();
				Watch(900, new[] { alone }, () => IsUp(alone));
				check("a lone guard stays on the ground", !IsUp(alone));
			}
			finally {
				others.ForEach(n => n.active = true);
			}

			// Unfinished, damaged, or with something of the player's in the way.
			Ready();
			tower.Complete = false;
			try {
				check("nobody goes up an unfinished tower", GoUp(500) == null);
			}
			finally {
				tower.Complete = true;
			}

			Ready();
			int[] floors = Enumerable.Range(Roof + 1, tower.Blueprint.Floor - Roof - 1).Where(row => tower.Blueprint.TileAt(area.Width / 2, row) == TileID.Platforms).ToArray();
			Construction.Wreck(area.X + 6, area.Y + floors[^1]);
			check("nobody goes up with a floor missing", GoUp(700) == null);
			Mend(floors[^1]);

			Ready();
			Obstructions.Reset();
			Point stone = new(area.X + 5, area.Y + Roof + 2);
			WorldGen.PlaceTile(stone.X, stone.Y, TileID.Stone, mute: true, forced: true);
			VillageProtection.OnPlayerPlaced(stone.X, stone.Y);
			check("nobody goes up past a block of the player's", GoUp(700) == null);
			check($"the player is told about it ({Obstructions.Texts.FirstOrDefault()})", Obstructions.Kinds.Any(k => k.StartsWith("Travel")) && Obstructions.Texts.Any());
			check("the player's block is left alone", Main.tile[stone.X, stone.Y].HasTile && Main.tile[stone.X, stone.Y].TileType == TileID.Stone);
			VillageProtection.OnRemoved(stone.X, stone.Y, false);
			Main.tile[stone.X, stone.Y].ClearTile();
			WorldGen.SquareTileFrame(stone.X, stone.Y);

			// Broken while someone is on top.
			Ready();
			lookout = GoUp();
			check("a guard goes up once the way is clear again", lookout != null);
			if (lookout != null) {
				int before = Mirrored(lookout);
				Break(floors[0]);
				Raids.Reset();
				Watch(900, new[] { lookout }, () => IsDown(lookout) && lookout.velocity.Y == 0 && lookout.Bottom.Y > (area.Top + 6) * 16);
				check($"with the floors broken the lookout jumps down (at {lookout.Center.X / 16:0.0},{lookout.Bottom.Y / 16:0.0}, {leaps.GetValueOrDefault(lookout.whoAmI):0} pixels at most)", lookout.active && IsDown(lookout) && lookout.Bottom.Y > (area.Top + 6) * 16
					&& Mirrored(lookout) == before && leaps.GetValueOrDefault(lookout.whoAmI) <= LongestStep);
				Mend(floors[0]);
			}

			// Someone who ends up on the roof of the very house they are going to, on the way to bed.
			Ready();
			Raids.Reset();
			lookout = Guards()[0];
			Building house = village.Hall;
			int ridge = Enumerable.Range(house.Area.Top, house.Area.Height).First(y => Terrain.IsGround(Main.tile[house.Area.Center.X, y])), mirroredBefore = Mirrored(lookout);
			int gotDown = 0;
			// Every start is a little off the last, since a pixel can decide whether they are still on the edge.
			foreach (float start in new[] { 8, -20, -20.4f, -20.8f, -21.2f, 28 }) {
				lookout.Bottom = new Vector2(house.Area.Center.X * 16 + start, ridge * 16);
				lookout.velocity = Vector2.Zero;
				((Villager)lookout.ModNPC).PlaceForTest = new Rectangle(house.Area.Center.X - 1, house.Area.Y, 3, house.Area.Height);
				gotDown = Math.Max(gotDown, Watch(900, new[] { lookout }, () => lookout.velocity.Y == 0 && lookout.Bottom.Y > (house.GroundY - 1) * 16));
				((Villager)lookout.ModNPC).PlaceForTest = null;
			}
			check($"someone on a roof gets down by themselves ({gotDown} ticks, at {lookout.Center.X / 16:0.0},{lookout.Bottom.Y / 16:0.0}, hall {house.Area})", gotDown < 900 && Mirrored(lookout) == mirroredBefore);

			// A boss is more pressing, but only one that the guards would go to.
			Ready();
			lookout = GoUp();
			check("a guard goes up before a boss comes", lookout != null);
			if (lookout != null) {
				raider.active = false;
				village.Standing = 10;
				NPC.NewNPC(new EntitySource_WorldEvent(), Inside(area.Center.X + 100) * 16, Math.Max(area.Top - 60, 60) * 16, NPCID.EyeofCthulhu);
				Watch(400, Guards(), () => !IsUp(lookout));
				check("a boss with nobody to fight it here leaves the lookout where they are", IsUp(lookout));
				(player.active, player.dead) = (true, false);
				player.velocity = Vector2.Zero;
				player.Bottom = new Vector2(village.Hall.Area.Center.X * 16, village.Hall.GroundY * 16);
				bool cameDown = Watch(900, Guards(), () => IsDown(lookout)) < 900;
				Watch(500, Guards(), () => Lookout() != null);
				check("the lookout comes down for a boss on village land, and stays down", cameDown && Lookout() == null);
				player.active = false;
			}

			// Whoever is by the tower goes up at the call to arms, and waits for the raiders however long they take.
			Ready();
			Begin();
			Watch(900, Guards(), () => Lookout() != null);
			lookout = Lookout();
			check("a guard by the tower goes up before the raiders come", lookout != null);
			if (lookout != null) {
				int waited = Watch(900, Guards(), () => !IsUp(lookout));
				check($"the lookout waits for the raiders ({waited} ticks)", waited == 900);
			}

			// Raiders held up far away, who then come after all.
			var far = new Point(Inside(area.Center.X + (area.Center.X > Main.maxTilesX / 2 ? -200 : 200)), tower.GroundY);
			Ready();
			Put(far);
			Begin();
			Watch(900, Guards(), () => Lookout() != null);
			check("nobody goes up for raiders far from the tower", Lookout() == null);
			Ready();
			lookout = GoUp();
			check("a guard goes up for raiders close by", lookout != null);
			if (lookout != null) {
				raider.active = false;
				raider = Put(far);
				int stayed = Watch(900, Guards(), () => !IsUp(lookout));
				bool cameDown = Watch(900, Guards(), () => IsDown(lookout)) < 900;
				check($"the lookout comes down when the raiders are held up far away ({stayed} ticks)", stayed is > 250 and < 400 && cameDown);
				raider.active = false;
				Put(near);
				Watch(1500, Guards(), () => Lookout() != null);
				check("someone goes up again once the raiders come near", Lookout() != null);
			}

			// Raiders close by whom nobody can see from the top.
			Ready();
			lookout = GoUp();
			check("a guard goes up for raiders who then hide", lookout != null);
			if (lookout != null) {
				raider.active = false;
				raider = Put(new Point(Inside(area.Center.X + 30), tower.GroundY + 60));
				int stayed = Watch(900, Guards(), () => !IsUp(lookout));
				bool cameDown = Watch(900, Guards(), () => IsDown(lookout)) < 900;
				Watch(700, Guards(), () => Lookout() != null);
				check($"with nobody to shoot at the lookout gives up after {stayed} ticks, and nobody takes over", stayed is > 250 and < 400 && cameDown && Lookout() == null);
			}

			// Saving and loading, as far as the villagers are concerned: they are gone, and come back at home.
			Ready();
			lookout = GoUp();
			check("a guard goes up before a reload", lookout != null);
			if (lookout != null) {
				VillagerRecord record = village.Find(((Villager)lookout.ModNPC).VillagerId);
				record.Carried = ((Villager)lookout.ModNPC).Stow();
				lookout.active = false;
				Raids.Reset();
				VillageSystem.SpawnMissingVillagers();
				NPC again = VillageSystem.FindNpc(record.Id);
				check("a lookout is back at home after a reload", again != null && !IsUp(again) && VillageSystem.HomeOf(record).Area.Contains(again.Center.ToTileCoordinates()));
			}
			check($"the watchtower is as it was ({Raids.DamageTo(tower)} missing, {damage} before)", Raids.DamageTo(tower) == damage);
		}

		private static List<NPC> Guards() => Main.npc.Where(n => n.active && n.ModNPC is Guard { VillagerId: >= 0 }).ToList();

		private static bool IsUp(NPC npc) => npc.ModNPC is Villager { IsOnTower: true };

		private static bool IsDown(NPC npc) => npc.ModNPC is Villager { IsOnTower: false, IsOnCourseForTest: false };

		private static int Mirrored(NPC npc) => ((Villager)npc.ModNPC).TimesMirrored;

		private static int Inside(int x) => Math.Clamp(x, 100, Main.maxTilesX - 100);

		/// <summary>Someone who takes any number of arrows, and is never updated, so stands still.</summary>
		private static NPC Put(Point at)
		{
			NPC npc = Main.npc[NPC.NewNPC(new EntitySource_WorldEvent(), at.X * 16 + 8, at.Y * 16, ModContent.NPCType<GoblinRaider>())];
			npc.lifeMax = npc.life = 1000000;
			return npc;
		}

		/// <summary>Ends any raid without a result, and takes away monsters and arrows.</summary>
		private static void Clear(bool raiders = true)
		{
			foreach (Projectile p in Main.ActiveProjectiles)
				p.active = false;
			if (!raiders)
				return;
			Raids.Reset();
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.ModNPC is Raider || npc.boss || npc.CanBeChasedBy())
					npc.active = false;
			}
		}
	}
}
#endif
