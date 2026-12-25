using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Personalities;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// Puts up Terraria's own townsfolk in guest houses. Neighbours are chosen by the game's own likes and dislikes, so the
	/// village alone decides who is offered a room. The player can still move people in or out from the housing menu.
	/// </summary>
	public static class Guests
	{
		public const string Plan = "Guesthouse";

		/// <summary>The game counts anyone within 25 tiles as a neighbour. The rest is for where exactly in a room they turn out to live.</summary>
		private const int NeighbourDistance = 25 + 10;
		/// <summary>Any more people than this close by and the game calls it crowded.</summary>
		private const int MostNeighbours = 3;
		private const int MostHouses = 8;
		/// <summary>Counting those lost to corruption.</summary>
		private const int MostEver = 12;
		private const int DaysBetweenHouses = 3;
		private const int SettleInterval = 60;
		private const int HousesFrom = 4;

		// The game looks a little less far than this, and gives up on a room at 50.
		private const int BlightWidth = 95;
		private const int BlightHeight = 75;
		private const int MostBlight = 30;
		private static readonly Dictionary<Point, bool> blighted = new();

		private static readonly FieldInfo Database = typeof(ShopHelper).GetField("_database", BindingFlags.NonPublic | BindingFlags.Instance);

		private static int settleTimer;

		/// <summary>True while a room is being looked at for someone who has been offered it.</summary>
		private static bool isOffering;

		/// <summary>One of a guest house's two rooms.</summary>
		public readonly record struct Room(Building House, bool Upstairs)
		{
			private int Floor => House.Position.Y + (Upstairs ? House.Blueprint.UpperFloor : House.Blueprint.Floor);
			public Point Middle => new(House.Area.Center.X, Floor - 2);

			// The game stores the tile that people stand on.
			public bool IsHomeOf(NPC npc) => IsTownsperson(npc) && !npc.homeless && House.Area.Contains(npc.homeTileX, npc.homeTileY)
				&& npc.homeTileY <= House.Position.Y + House.Blueprint.UpperFloor == Upstairs;

			public NPC Resident
			{
				get {
					foreach (NPC npc in Main.ActiveNPCs) {
						if (IsHomeOf(npc))
							return npc;
					}
					return null;
				}
			}
		}

		public static IEnumerable<Room> Rooms(VillageState village) =>
			village.Buildings.Where(b => b.Plan == Plan && b.Complete).SelectMany(b => new[] { new Room(b, false), new Room(b, true) });

		public static bool IsGuest(NPC npc) => VillageSystem.Village is VillageState village && Rooms(village).Any(r => r.IsHomeOf(npc));

		private static bool IsTownsperson(NPC npc) => npc.active && npc.townNPC && CanLodge(npc.type);

		/// <summary>Everyone whom the others have an opinion of. The truffle counts, though they would never lodge here.</summary>
		private static bool IsNeighbour(NPC npc) => npc.active && npc.townNPC && !NPCID.Sets.NoTownNPCHappiness[npc.type] && !NPCID.Sets.IsTownPet[npc.type] && !NPCID.Sets.IsTownSlime[npc.type];

		/// <summary>Leaves out pets, those who never settle, and the truffle, who only lives among mushrooms.</summary>
		private static bool CanLodge(int type) => !NPCID.Sets.IsTownPet[type] && !NPCID.Sets.IsTownSlime[type]
			&& type is not (NPCID.OldMan or NPCID.TravellingMerchant or NPCID.SkeletonMerchant or NPCID.SantaClaus or NPCID.Truffle);

		/// <summary>What one kind of person thinks of another: from 2 for love to -2 for hate, and 0 for no opinion.</summary>
		public static int Opinion(int of, int about)
		{
			// Everyone likes the princess, and she likes everyone.
			if (of == NPCID.Princess || about == NPCID.Princess)
				return 1;
			if (Database?.GetValue(Main.ShopHelper) is not PersonalityDatabase database || !database.TryGetProfileByNPCID(of, out PersonalityProfile profile))
				return 0;
			foreach (NPCPreferenceTrait trait in profile.ShopModifiers.OfType<NPCPreferenceTrait>()) {
				if (trait.NpcId == about) {
					return trait.Level switch {
						AffectionLevel.Love => 2,
						AffectionLevel.Like => 1,
						AffectionLevel.Dislike => -1,
						AffectionLevel.Hate => -2,
						_ => 0
					};
				}
			}
			return 0;
		}

		/// <summary>How well someone would get on with whoever lives around a spot, or null if either side would mind or it is crowded.</summary>
		public static int? Suits(int type, Point home)
		{
			int neighbours = 0, total = 0;
			foreach (NPC npc in Main.ActiveNPCs) {
				if (!IsNeighbour(npc) || npc.homeless || npc.type == type || Vector2.Distance(new Vector2(npc.homeTileX, npc.homeTileY), home.ToVector2()) > NeighbourDistance)
					continue;
				int theirs = Opinion(npc.type, type), ours = Opinion(type, npc.type);
				if (theirs < 0 || ours < 0 || ++neighbours > MostNeighbours || CountNeighbours(npc, type) >= MostNeighbours)
					return null;
				total += theirs + ours;
			}
			return total;
		}

		/// <summary>How many people live near someone, leaving out whoever is looking for a room.</summary>
		private static int CountNeighbours(NPC resident, int seeker)
		{
			int count = 0;
			foreach (NPC npc in Main.ActiveNPCs) {
				if (IsNeighbour(npc) && !npc.homeless && npc.type != seeker && npc.whoAmI != resident.whoAmI
					&& Vector2.Distance(new Vector2(npc.homeTileX, npc.homeTileY), new Vector2(resident.homeTileX, resident.homeTileY)) <= NeighbourDistance)
					count++;
			}
			return count;
		}

		/// <summary>Everyone without a home, and then those ready to move to this world.</summary>
		private static List<int> Seeking()
		{
			var seeking = new List<int>();
			foreach (NPC npc in Main.ActiveNPCs) {
				if (IsTownsperson(npc) && npc.homeless)
					seeking.Add(npc.type);
			}
			bool isSafe = !Main.eclipse && Main.invasionType == 0;
			for (int type = 0; isSafe && type < Main.townNPCCanSpawn.Length; type++) {
				if (Main.townNPCCanSpawn[type] && CanLodge(type) && !NPC.AnyNPCs(type) && !HasOwnRoom(type))
					seeking.Add(type);
			}
			return seeking;
		}

		/// <summary>Whether the player has already set a room aside for someone, away from the guest houses.</summary>
		private static bool HasOwnRoom(int type)
		{
			if (!WorldGen.TownManager.HasRoom(type, out Point room) || VillageSystem.Village?.BuildingAt(room.X, room.Y - 1) != null)
				return false;
			try {
				if (!WorldGen.StartRoomCheck(room.X, room.Y - 2) || !WorldGen.RoomNeeds(type))
					return false;
				WorldGen.ScoreRoom(-1, type);
				return WorldGen.hiScore > 0;
			}
			finally {
				WorldGen.canSpawn = false;
			}
		}

		/// <summary>Whether there is so much corruption or crimson about that the game would let nobody live here.</summary>
		private static bool IsBlighted(Point home)
		{
			// Neighbouring plots see much the same land.
			home = new Point(home.X / 8 * 8, home.Y / 8 * 8);
			if (blighted.TryGetValue(home, out bool known))
				return known;
			return blighted[home] = CountBlight(home) >= MostBlight;
		}

		private static int CountBlight(Point home)
		{
			int count = 0;
			for (int x = Math.Max(10, home.X - BlightWidth); x <= Math.Min(Main.maxTilesX - 10, home.X + BlightWidth); x++) {
				for (int y = Math.Max(10, home.Y - BlightHeight); y <= Math.Min(Main.maxTilesY - 10, home.Y + BlightHeight); y++) {
					Tile tile = Main.tile[x, y];
					if (tile.HasTile && (TileID.Sets.Corrupt[tile.TileType] || TileID.Sets.Crimson[tile.TileType]) && ++count >= MostBlight)
						return count;
				}
			}
			return count;
		}

		/// <summary>Those who should have a house built for them, being suited to none of the empty rooms.</summary>
		public static List<int> WantHouses(VillageState village)
		{
			int houses = village.Buildings.Count(b => b.Plan == Plan);
			if (village.Day < village.NextGuesthouse || village.Buildings.Count(b => b.Plan != Plan) < HousesFrom || houses >= MostEver)
				return new();
			List<int> seeking = Seeking();
			List<Room> empty = Rooms(village).Where(r => r.Resident == null).ToList();
			if (seeking.Count == 0)
				return seeking;
			List<Room> usable = empty.Where(r => !IsSpoiled(village, r, seeking[0])).ToList();
			// A house that nobody can live in any more does not count.
			int spoiled = village.Buildings.Count(b => b.Plan == Plan && empty.Except(usable).Count(r => r.House == b) == 2);
			return houses - spoiled >= MostHouses ? new() : seeking.Where(t => !usable.Any(r => Suits(t, r.Middle) != null)).ToList();
		}

		// The day each empty room was first found unfit.
		private static readonly Dictionary<Room, int> unfit = new();

		/// <summary>True for a room the game has refused for a day or more, as when corruption has spread to it. A missing wall is soon mended.</summary>
		private static bool IsSpoiled(VillageState village, Room room, int type)
		{
			if (HomeIn(room, type) != null) {
				unfit.Remove(room);
				return false;
			}
			return unfit.TryAdd(room, village.Day) ? false : village.Day > unfit[room];
		}

		/// <summary>Picks a plot for the first of these it can: near people they get on with if possible, and never near anyone they do not.</summary>
		public static Building FindPlot(VillageState village, List<int> types)
		{
			village.NextGuesthouse = village.Day + 1;
			blighted.Clear();
			Blueprint plan = Blueprint.Of(Plan, 1);
			Building site = PlotFinder.TryFind(village, plan, home => types.Any(t => Suits(t, home) > 0) && !IsBlighted(home)) ?? PlotFinder.TryFind(village, plan, home => types.Any(t => Suits(t, home) != null) && !IsBlighted(home));
			if (site != null && !LeavesRoom(village, site))
				return null;
			if (site != null)
				village.NextGuesthouse = village.Day + DaysBetweenHouses;
			else if (!village.UnbuiltPlans.Any())
				Construction.GrowClaim(village);
			return site;
		}

		/// <summary>Whether everything the village still wants for itself would fit with a guest house here.</summary>
		private static bool LeavesRoom(VillageState village, Building site)
		{
			// Some may not fit anywhere as it is, which is no reason to turn guests away.
			List<string> possible = Fitting(village, null);
			return possible.Count == 0 || !possible.Except(Fitting(village, site)).Any();
		}

		private static List<string> Fitting(VillageState village, Building site)
		{
			int before = village.Buildings.Count;
			var fitting = new List<string>();
			List<Blueprint> wanted = village.UnbuiltPlans.ToList();
			try {
				if (site != null)
					village.Buildings.Add(site);
				foreach (Blueprint plan in wanted) {
					if (PlotFinder.TryFindAny(village, plan) is not Building other)
						continue;
					village.Buildings.Add(other);
					fitting.Add(plan.Key);
				}
				return fitting;
			}
			finally {
				village.Buildings.RemoveRange(before, village.Buildings.Count - before);
			}
		}

		/// <summary>Call about once a second. Offers an empty room to whoever suits it best.</summary>
		public static void Update(VillageState village)
		{
			if (!Main.dayTime || settleTimer-- > 0)
				return;
			settleTimer = SettleInterval;
			Settle(village);
		}

		/// <summary>Moves one person in. Returns whether anyone was.</summary>
		public static bool Settle(VillageState village)
		{
			List<Room> empty = Rooms(village).Where(r => r.Resident == null).ToList();
			if (empty.Count == 0)
				return false;
			var offers = Seeking().SelectMany(t => empty.Select(r => (Type: t, Room: r, Suits: Suits(t, r.Middle)))).Where(o => o.Suits != null && !WasTurnedOut(o.Type, o.Room)).OrderByDescending(o => o.Suits);
			foreach ((int type, Room room, _) in offers) {
				if (HomeIn(room, type) is not Point home)
					continue;
				int index = NPC.FindFirstNPC(type);
				bool isNew = index < 0;
				if (isNew)
					index = NPC.NewNPC(new EntitySource_SpawnNPC(), home.X * 16 + 8, home.Y * 16, type, 1);
				if (index < 0 || index >= Main.maxNPCs)
					return false;
				NPC npc = Main.npc[index];
				if (isNew)
					NoteArrival(type);
				npc.homeless = false;
				npc.homeTileX = home.X;
				npc.homeTileY = home.Y;
				npc.netUpdate = true;
				VillageSystem.Announce(isNew ? "Village.GuestArrived" : "Village.GuestHoused", npc.FullName);
				return true;
			}
			return false;
		}

#if DEBUG
		public static string Explain(Room room, int type)
		{
			bool fits = HomeIn(room, type) != null;
			isOffering = true;
			bool isRoom = WorldGen.StartRoomCheck(room.Middle.X, room.Middle.Y);
			isOffering = false;
			return $"{(room.Upstairs ? "up" : "down")} fits {fits}, is a room {isRoom} ({WorldGen.roomCheckFailureReason}), needs met {isRoom && WorldGen.RoomNeeds(type)}, score {WorldGen.hiScore}, suits {Suits(type, room.Middle)}";
		}
#endif

		/// <summary>Has the game itself check a room, and returns where in it someone would live. Null if it will not do.</summary>
		private static Point? HomeIn(Room room, int type)
		{
			isOffering = true;
			try {
				if (!WorldGen.StartRoomCheck(room.Middle.X, room.Middle.Y) || !WorldGen.RoomNeeds(type))
					return null;
				WorldGen.ScoreRoom(-1, type);
				return WorldGen.hiScore > 0 ? new Point(WorldGen.bestX, WorldGen.bestY) : null;
			}
			finally {
				isOffering = false;
				WorldGen.canSpawn = false;
			}
		}

		/// <summary>Whether the game may treat this spot as somewhere to live. Left to itself it would fill empty rooms with anyone at all.</summary>
		public static bool IsOpenTo(Building building, int x, int y)
		{
			if (building.Plan != Plan || !building.Complete)
				return false;
			bool upstairs = y <= building.Position.Y + building.Blueprint.UpperFloor;
			if (isOffering || new Room(building, upstairs).Resident != null)
				return true;
			// Pets and the like may stay where the player has put them.
			return checking >= 0 && Main.npc[checking] is { active: true, homeless: false } npc && building.Area.Contains(npc.homeTileX, npc.homeTileY)
				&& npc.homeTileY <= building.Position.Y + building.Blueprint.UpperFloor == upstairs;
		}

		/// <summary>Whose home the game is looking over, or -1.</summary>
		private static int checking = -1;

		public static void CheckHome(On_WorldGen.orig_QuickFindHome orig, int npc)
		{
			checking = npc;
			try {
				orig(npc);
			}
			finally {
				checking = -1;
			}
		}

		// The player turned them out of this room today, so they are not sent straight back.
		private static readonly Dictionary<int, (Room Room, int Day)> turnedOut = new();

		private static bool WasTurnedOut(int type, Room room) => turnedOut.TryGetValue(type, out var last) && last.Room == room && last.Day == VillageSystem.Village?.Day;

		public static void NoteEviction(On_WorldGen.orig_kickOut orig, int npc)
		{
			if (VillageSystem.Village is VillageState village) {
				foreach (Room room in Rooms(village).Where(r => r.IsHomeOf(Main.npc[npc])).Take(1).ToList())
					turnedOut[Main.npc[npc].type] = (room, village.Day);
			}
			orig(npc);
		}

		/// <summary>The game remembers for good that some people have arrived once, and stops expecting them.</summary>
		private static void NoteArrival(int type)
		{
			switch (type) {
				case NPCID.Merchant: NPC.unlockedMerchantSpawn = true; break;
				case NPCID.Nurse: NPC.unlockedNurseSpawn = true; break;
				case NPCID.ArmsDealer: NPC.unlockedArmsDealerSpawn = true; break;
				case NPCID.Demolitionist: NPC.unlockedDemolitionistSpawn = true; break;
				case NPCID.DyeTrader: NPC.unlockedDyeTraderSpawn = true; break;
				case NPCID.PartyGirl: NPC.unlockedPartyGirlSpawn = true; break;
				case NPCID.Princess: NPC.unlockedPrincessSpawn = true; break;
			}
			Main.townNPCCanSpawn[type] = false;
			if (WorldGen.prioritizedTownNPCType == type)
				WorldGen.prioritizedTownNPCType = 0;
		}

		/// <summary>The player may house anyone here from the housing menu.</summary>
		public static bool AllowMove(On_WorldGen.orig_MoveTownNPC orig, int x, int y, int npc)
		{
			isOffering = true;
			try {
				return orig(x, y, npc);
			}
			finally {
				isOffering = false;
				if (VillageSystem.Village?.BuildingAt(x, y) is Building building && building.Plan != Plan)
					VillageSystem.Announce("Village.NotForRent");
			}
		}

		/// <summary>The second half of the same thing: the game checks the room again as someone moves in.</summary>
		public static void AllowRoom(On_WorldGen.orig_moveRoom orig, int x, int y, int npc)
		{
			isOffering = true;
			try {
				orig(x, y, npc);
			}
			finally {
				isOffering = false;
			}
		}

		public static void Reset()
		{
			settleTimer = 0;
			turnedOut.Clear();
			unfit.Clear();
			// Left over from another world, this would let people arrive who have not been earned here.
			Array.Clear(Main.townNPCCanSpawn);
		}
	}

	/// <summary>Has guests say a word about their hosts now and then.</summary>
	public class GuestChat : GlobalNPC
	{
		private const int Remarks = 10;

		public override void GetChat(NPC npc, ref string chat)
		{
			if (Main.rand.NextBool(3) && Guests.IsGuest(npc))
				chat = Remark(npc);
		}

		public static string Remark(NPC npc)
		{
			string own = $"Mods.HearthVale.Hospitality.{NPCID.Search.GetName(npc.type)}";
			return Language.Exists(own) && Main.rand.NextBool(3) ? Language.GetTextValue(own)
				: Language.GetTextValue($"Mods.HearthVale.Hospitality.Any{Main.rand.Next(1, Remarks + 1)}");
		}
	}
}
