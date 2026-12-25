using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Common.Quests
{
	/// <summary>A boss the village will go up against, in the order they are meant to be met. Wording is in the localization file under Bosses.Key.</summary>
	public class Boss
	{
		public string Key { get; init; }
		public int[] Types { get; init; }
		public Func<bool> Downed { get; init; }

		/// <summary>How well equipped the adventurers must be, and how many of them there must be.</summary>
		public int Gear { get; init; }
		public int Fighters { get; init; } = 1;

		/// <summary>Not needed to move on to the bosses after it.</summary>
		public bool IsOptional { get; init; }

		/// <summary>False for a boss that this world does not have. Null means always there.</summary>
		public Func<bool> Exists { get; init; }

		/// <summary>Anything else that must be done first.</summary>
		public Func<VillageState, bool> Prepared { get; init; }

		/// <summary>Where and when the boss would come by itself.</summary>
		public Func<Player, bool> Conditions { get; init; }

		/// <summary>Brings it on. Null for the usual way, close to the player.</summary>
		public Action<Player> Summon { get; init; }

		/// <summary>Only ever appears in its own place, so there is no sense in bringing it on anywhere else.</summary>
		public bool IsRooted { get; init; }

		public string Name => VillageSystem.Text($"Bosses.{Key}.Name");
		public string When => VillageSystem.Text($"Bosses.{Key}.When");

		public void Start(Player player)
		{
			if (Summon != null) {
				Summon(player);
				return;
			}
			foreach (int type in Types)
				NPC.SpawnOnPlayer(player.whoAmI, type);
		}
	}

	/// <summary>Decides which bosses the village is ready for, says so, and starts the fight when the player calls for it.</summary>
	public static class BossHunt
	{
		private const int VictoryStanding = 5;
		private const int RematchStanding = 1;
		/// <summary>Days before the village will go out again.</summary>
		private const int RestAfterVictory = 2;
		private const int RestAfterDefeat = 3;
		private const int GateRange = 60;
		private const int AltarRange = 20;

		public static readonly IReadOnlyList<Boss> All = new Boss[] {
			new() { Key = "KingSlime", Types = new int[] { NPCID.KingSlime }, Downed = () => NPC.downedSlimeKing, IsOptional = true,
				Conditions = p => Main.dayTime && p.ZoneOverworldHeight && IsNearEdge(p) },
			new() { Key = "Eye", Types = new int[] { NPCID.EyeofCthulhu }, Downed = () => NPC.downedBoss1, Gear = 1,
				Conditions = p => IsNightOutside(p) && p.statLifeMax2 >= 200 && (int)p.statDefense >= 10 },
			new() { Key = "Eater", Types = new int[] { NPCID.EaterofWorldsHead, NPCID.EaterofWorldsBody, NPCID.EaterofWorldsTail }, Downed = () => NPC.downedBoss2, Gear = 2,
				Exists = () => !WorldGen.crimson, Conditions = p => p.ZoneCorrupt, Summon = p => NPC.SpawnOnPlayer(p.whoAmI, NPCID.EaterofWorldsHead) },
			new() { Key = "Brain", Types = new int[] { NPCID.BrainofCthulhu }, Downed = () => NPC.downedBoss2, Gear = 2,
				Exists = () => WorldGen.crimson, Conditions = p => p.ZoneCrimson },
			new() { Key = "QueenBee", Types = new int[] { NPCID.QueenBee }, Downed = () => NPC.downedQueenBee, Gear = 2, IsOptional = true,
				Conditions = p => p.ZoneJungle && p.Center.Y > Main.worldSurface * 16 && WallBehind(p) == WallID.HiveUnsafe },
			new() { Key = "Skeletron", Types = new int[] { NPCID.SkeletronHead }, Downed = () => NPC.downedBoss3, Gear = 3, Fighters = 2,
				Conditions = p => !Main.dayTime && p.Distance(new Vector2(Main.dungeonX, Main.dungeonY) * 16) < GateRange * 16, Summon = SummonSkeletron },
			new() { Key = "Deerclops", Types = new int[] { NPCID.Deerclops }, Downed = () => NPC.downedDeerclops, Gear = 3, Fighters = 2, IsOptional = true,
				Conditions = p => IsNightOutside(p) && p.ZoneSnow },
			new() { Key = "WallOfFlesh", Types = new int[] { NPCID.WallofFlesh, NPCID.WallofFleshEye }, Downed = () => Main.hardMode, Gear = 3, Fighters = 2,
				Prepared = HasFooting, Conditions = p => p.ZoneUnderworldHeight, Summon = p => NPC.SpawnWOF(p.Center) },
			new() { Key = "Destroyer", Types = new int[] { NPCID.TheDestroyer }, Downed = () => NPC.downedMechBoss1, Gear = 4, Fighters = 3, Conditions = IsNightOutside },
			new() { Key = "Twins", Types = new int[] { NPCID.Retinazer, NPCID.Spazmatism }, Downed = () => NPC.downedMechBoss2, Gear = 4, Fighters = 3, Conditions = IsNightOutside },
			new() { Key = "SkeletronPrime", Types = new int[] { NPCID.SkeletronPrime }, Downed = () => NPC.downedMechBoss3, Gear = 4, Fighters = 3, Conditions = IsNightOutside },
			new() { Key = "Plantera", Types = new int[] { NPCID.Plantera }, Downed = () => NPC.downedPlantBoss, Gear = 4, Fighters = 3,
				Conditions = p => p.ZoneJungle && p.Center.Y > Main.rockLayer * 16 && !p.ZoneUnderworldHeight },
			new() { Key = "Golem", Types = new int[] { NPCID.Golem }, Downed = () => NPC.downedGolemBoss, Gear = 4, Fighters = 3,
				Conditions = p => p.ZoneLihzhardTemple && IsByAltar(p), IsRooted = true }
		};

		private static readonly HashSet<int> Types = All.SelectMany(b => b.Types).ToHashSet();

		/// <summary>The game does not count every part of every boss as one.</summary>
		public static bool IsBoss(NPC npc) => npc.boss || Types.Contains(npc.type);

		// The game looks for the same corner of the altar, over the same area, to decide where Golem stands.
		private static bool IsByAltar(Player p)
		{
			Point at = p.Center.ToTileCoordinates();
			for (int x = at.X - AltarRange; x < at.X + AltarRange; x++) {
				for (int y = at.Y - AltarRange; y < at.Y + AltarRange; y++) {
					if (WorldGen.InWorld(x, y) && Main.tile[x, y] is { HasTile: true, TileType: TileID.LihzahrdAltar, TileFrameX: 18, TileFrameY: 0 })
						return true;
				}
			}
			return false;
		}

		/// <summary>The fight the player called for, while it lasts.</summary>
		public static Boss Current { get; private set; }

		private static bool isRematch;
		// Set when the last part of it dies, rather than going away.
		private static bool isWon;

		public static void Reset()
		{
			Current = null;
			isWon = false;
		}

		/// <summary>Call when any NPC is killed, as opposed to leaving.</summary>
		public static void OnKilled(NPC npc)
		{
			if (Current?.Types.Contains(npc.type) != true)
				return;
			isWon = true;
			foreach (NPC other in Main.ActiveNPCs) {
				// Parts that share its life go with it.
				if (other.whoAmI != npc.whoAmI && Current.Types.Contains(other.type) && other.realLife != npc.whoAmI)
					isWon = false;
			}
		}

		/// <summary>The causeway comes first, unless this village has nowhere to dig its way down.</summary>
		private static bool HasFooting(VillageState village) =>
			village.Causeway != null ? village.CausewayOpened : village.Quarries.All(q => q.Exhausted || q.Arrived);

		private static bool IsNightOutside(Player p) => !Main.dayTime && p.ZoneOverworldHeight;

		private static bool IsNearEdge(Player p) => p.Center.X / 16 < Main.maxTilesX / 6 || p.Center.X / 16 > Main.maxTilesX * 5 / 6;

		private static int WallBehind(Player p)
		{
			Point at = p.Center.ToTileCoordinates();
			return Main.tile[at.X, at.Y].WallType;
		}

		private static void SummonSkeletron(Player player)
		{
			// The old man turns into him, if he is there.
			if (NPC.AnyNPCs(NPCID.OldMan))
				NPC.SpawnSkeletron(player.whoAmI);
			if (!NPC.AnyNPCs(NPCID.SkeletronHead))
				NPC.SpawnOnPlayer(player.whoAmI, NPCID.SkeletronHead);
		}

		/// <summary>Bosses not yet beaten that come next: the first one that must be beaten, and any optional ones before it.</summary>
		private static IEnumerable<Boss> Upcoming()
		{
			foreach (Boss boss in All) {
				if (boss.Downed() || boss.Exists?.Invoke() == false)
					continue;
				yield return boss;
				if (!boss.IsOptional)
					yield break;
			}
		}

		private static int Fighters(VillageState village) => village.Villagers.Count(v => v.Alive && v.Profession == Profession.Adventurer);

		private static bool IsReadyFor(VillageState village, Boss boss) =>
			village.Standing >= 0 && village.Gear >= boss.Gear && Fighters(village) >= boss.Fighters && boss.Prepared?.Invoke(village) != false;

		/// <summary>Everything the village would take on right now.</summary>
		public static List<Boss> Ready(VillageState village) => Upcoming().Where(b => IsReadyFor(village, b)).ToList();

		/// <summary>Bosses beaten before that the village would face again, starting with the one fought longest ago.</summary>
		private static IEnumerable<Boss> Rematches(VillageState village) =>
			All.Where(b => b.Downed() && b.Exists?.Invoke() != false && IsReadyFor(village, b)).OrderBy(b => village.Fought.IndexOf(b.Key));

		/// <summary>Everything the village can be called to fight once it is rested, new challenges first.</summary>
		public static List<Boss> Willing(VillageState village) => Ready(village).Concat(Rematches(village)).ToList();

		/// <summary>Call about once a second. Announces new challenges and the outcome of the current one.</summary>
		public static void Update(VillageState village)
		{
			if (Current is Boss boss && !IsAlive(boss)) {
				Current = null;
				if (isWon) {
					village.Weary = false;
					village.RestedOn = village.Day + RestAfterVictory;
					Reputation.Change(village, isRematch ? RematchStanding : VictoryStanding);
					VillageSystem.Announce("Village.BossBeaten", boss.Name);
				}
				else {
					VillageSystem.Announce("Village.BossEscaped", boss.Name, RestAfterDefeat);
				}
			}

			if (village.IsRecovering)
				return;
			if (village.RestedOn > 0 && Current == null) {
				village.RestedOn = 0;
				village.Weary = false;
				if (Willing(village).Count > 0)
					VillageSystem.Announce("Village.Rested");
			}

			foreach (Boss next in Ready(village).Where(b => !village.Heralded.Contains(b.Key))) {
				village.Heralded.Add(next.Key);
				VillageSystem.Announce("Village.Prepared", next.Name, next.When);
			}
		}

		private static bool IsAlive(Boss boss)
		{
			foreach (NPC npc in Main.ActiveNPCs) {
				if (boss.Types.Contains(npc.type))
					return true;
			}
			return false;
		}

		/// <summary>Starts a fight if the village is ready for a boss that would appear here and now. Returns what to tell the player either way.</summary>
		/// <param name="mayStart">False to only ask about it.</param>
		public static string Challenge(VillageState village, Player player, bool mayStart = true)
		{
			foreach (NPC npc in Main.ActiveNPCs) {
				if (IsBoss(npc))
					return VillageSystem.Text("Village.AlreadyFighting");
			}

			if (Current != null)
				return VillageSystem.Text("Village.AlreadyFighting");
			if (village.IsRecovering)
				return VillageSystem.Text(village.Weary ? "Village.Weary" : "Village.Recovering", village.RestedOn - village.Day);

			List<Boss> ready = Ready(village), willing = Willing(village);
			if (mayStart && !player.dead && willing.Find(b => b.Conditions(player)) is Boss boss) {
				Current = boss;
				village.Fought.Remove(boss.Key);
				village.Fought.Add(boss.Key);
				isRematch = !ready.Contains(boss);
				isWon = false;
				// Counts as lost until it is won, so leaving the world is no way out.
				village.Weary = true;
				village.RestedOn = village.Day + RestAfterDefeat;
				boss.Start(player);
				// The game gives up if it finds no room for one just out of sight.
				if (!IsAlive(boss) && !boss.IsRooted)
					NPC.SpawnBoss((int)player.Center.X + 800, (int)player.Center.Y - 500, boss.Types[0], player.whoAmI);
				return VillageSystem.Text("Village.ChallengeBegins", boss.Name);
			}
			string answer = ready.Count > 0 ? string.Join("\n", ready.Select(b => VillageSystem.Text("Village.ChallengeWhen", b.Name, b.When)))
				: Upcoming().LastOrDefault() is Boss next ? Shortfall(village, next)
				: VillageSystem.Text("Village.NoBosses");
			string again = string.Join(", ", willing.Except(ready).Select(b => b.Name));
			return again == "" ? answer : answer + "\n" + VillageSystem.Text("Village.WouldRematch", again);
		}

		private static string Shortfall(VillageState village, Boss boss)
		{
			string key = village.Standing < 0 ? "Standing" : village.Gear < boss.Gear ? "Gear" : Fighters(village) < boss.Fighters ? "Fighters" : "Causeway";
			return VillageSystem.Text($"Village.NotReady{key}", boss.Name, boss.Gear + 1, village.Gear + 1, boss.Fighters, Fighters(village), Outfitting.Need(village, Outfit.Adventurers));
		}
	}
}
