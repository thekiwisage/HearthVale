using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader.IO;

namespace HearthVale.Common.Villages
{
	/// <summary>Each name matches the villager NPC class that represents it.</summary>
	public enum Profession
	{
		Reeve,
		Mason,
		Farmer,
		Woodcutter,
		Quarrier,
		Merchant,
		Blacksmith,
		Guard,
		Priest,
		Adventurer,
		Scholar
	}

	public enum Good
	{
		Wood,
		Stone,
		Food
	}

	/// <summary>One villager's place in the village. Outlives the NPC that represents them in the world.</summary>
	public class VillagerRecord
	{
		public int Id;
		public string Name;
		public Profession Profession;
		public bool Alive = true;

		/// <summary>Index of the building they sleep in.</summary>
		public int Home;

		/// <summary>Item types an adventurer has found and uses in place of what the village makes, or 0, and the accessories they wear.</summary>
		public int Blade;
		public int Bow;
		public List<int> Worn = new();

		/// <summary>What they had in their arms when the world was saved. Null while they are up and about with it.</summary>
		public Cargo Carried;

		/// <summary>The last things said between them and the player, oldest first. Marked with > for the player and &lt; for themselves.</summary>
		public List<string> Talk = new();

		/// <summary>Ticks of work behind them, and how content they are from 0 to 100. See Wellbeing.</summary>
		public int Practice;
		public int Mood = Wellbeing.UsualMood;

		private const int MostTalk = 12;

		public void Remember(bool isPlayer, string text)
		{
			Talk.Add((isPlayer ? '>' : '<') + text);
			if (Talk.Count > MostTalk)
				Talk.RemoveRange(0, Talk.Count - MostTalk);
		}

		// By name, because the numbers of modded items can change.
		public static string NameOf(int type) => type == 0 ? "" : ItemID.Search.GetName(type);
		public static int TypeOf(string name) => ItemID.Search.TryGetId(name ?? "", out int type) ? type : 0;

		public TagCompound Save() => new() {
			["id"] = Id,
			["name"] = Name,
			["profession"] = Profession.ToString(),
			["alive"] = Alive,
			["home"] = Home,
			["blade"] = NameOf(Blade),
			["bow"] = NameOf(Bow),
			["worn"] = Worn.Select(NameOf).ToList(),
			["load"] = Carried?.Save() ?? new TagCompound(),
			["talk"] = Talk.ToList(),
			["practice"] = Practice,
			["mood"] = Mood
		};

		public static VillagerRecord Load(TagCompound tag) => new() {
			Id = tag.GetInt("id"),
			Name = tag.GetString("name"),
			Profession = Enum.TryParse(tag.GetString("profession"), out Profession p) ? p : Profession.Farmer,
			Alive = tag.GetBool("alive"),
			Home = tag.GetInt("home"),
			Blade = TypeOf(tag.GetString("blade")),
			Bow = TypeOf(tag.GetString("bow")),
			Worn = tag.GetList<string>("worn").Select(TypeOf).Where(t => t != 0).ToList(),
			Carried = tag.GetCompound("load") is { Count: > 0 } load ? Cargo.From(load) : null,
			Talk = tag.GetList<string>("talk").Where(t => t.Length > 0).ToList(),
			Practice = tag.GetInt("practice"),
			Mood = tag.ContainsKey("mood") ? tag.GetInt("mood") : Wellbeing.UsualMood
		};
	}

	/// <summary>What a villager is carrying.</summary>
	public class Cargo
	{
		public int[] Goods = new int[3];
		public Dictionary<int, int> Pack = new();

		/// <summary>Set for an adventurer: rope taken from the storehouse, how much of it was the player's, ore found, and the island they were climbing to.</summary>
		public int Rope, PlayersRope, Ore;
		public Point? Island;

		public bool IsEmpty => Goods.All(g => g == 0) && Pack.Count == 0 && Rope == 0 && Ore == 0 && Island == null;

		public TagCompound Save()
		{
			if (IsEmpty)
				return new();
			var pack = new TagCompound();
			foreach ((int type, int count) in Pack)
				pack[VillagerRecord.NameOf(type)] = count;
			var tag = new TagCompound { ["goods"] = Goods.ToArray(), ["pack"] = pack, ["rope"] = Rope, ["playersRope"] = PlayersRope, ["ore"] = Ore };
			if (Island is Point island)
				tag["island"] = new[] { island.X, island.Y };
			return tag;
		}

		public static Cargo From(TagCompound tag)
		{
			var load = new Cargo { Rope = tag.GetInt("rope"), PlayersRope = tag.GetInt("playersRope"), Ore = tag.GetInt("ore") };
			int[] goods = tag.GetIntArray("goods");
			Array.Copy(goods, load.Goods, Math.Min(goods.Length, load.Goods.Length));
			foreach (KeyValuePair<string, object> entry in tag.GetCompound("pack")) {
				if (VillagerRecord.TypeOf(entry.Key) is int type and > 0)
					load.Pack[type] = (int)entry.Value;
			}
			if (tag.GetIntArray("island") is { Length: 2 } island)
				load.Island = new Point(island[0], island[1]);
			return load;
		}
	}

	public class Building
	{
		public string Plan;
		public Point Position;

		/// <summary>Columns on either side that are graded so villagers can walk up to the door.</summary>
		public int Apron;
		public bool Complete;

		/// <summary>1 as first built, more once enlarged. Goes up when the work starts.</summary>
		public int Level = 1;

		/// <summary>The age whose materials it is, or is being, made of.</summary>
		public int Style;

		/// <summary>Set when there is no room to enlarge it. Not saved, so it is tried again later.</summary>
		public bool CannotGrow;

		/// <summary>People go on using a building while it is being enlarged.</summary>
		public bool IsUsable => Complete || Level > 1;

		public Blueprint Blueprint => Blueprint.Of(Plan, Level, Style);

		/// <summary>What it looked like before the work now going on, or null if it is new or finished.</summary>
		public Blueprint Before => !Complete && Level > 1 ? Blueprint.Of(Plan, Level - 1, Style) : null;

		/// <summary>The part above ground, down to and including the floor.</summary>
		public Rectangle Area => new(Position.X, Position.Y, Blueprint.Width, Blueprint.Floor + 1);

		/// <summary>All of it, with any cellar.</summary>
		public Rectangle Whole => new(Position.X, Position.Y, Blueprint.Width, Blueprint.Height);

		public int GroundY => Area.Bottom - 1;

		public TagCompound Save() => new() {
			["plan"] = Plan,
			["x"] = Position.X,
			["y"] = Position.Y,
			["apron"] = Apron,
			["complete"] = Complete,
			["level"] = Level,
			["style"] = Style
		};

		public static Building Load(TagCompound tag) => new() {
			Plan = tag.GetString("plan"),
			Position = new Point(tag.GetInt("x"), tag.GetInt("y")),
			Apron = tag.GetInt("apron"),
			Complete = tag.GetBool("complete"),
			Level = Math.Max(1, tag.GetInt("level")),
			Style = Math.Clamp(tag.GetInt("style"), 0, Ages.Last)
		};
	}

	/// <summary>
	/// Everything the village needs to remember. It holds data only, so it can be saved,
	/// and later sent to other players, without touching NPCs or tiles.
	/// All coordinates are in tiles.
	/// </summary>
	public class VillageState
	{
		private const int SaveVersion = 6;

		/// <summary>First and last columns of the land the village claims.</summary>
		public int Left;
		public int Right;

		/// <summary>The hall is always first.</summary>
		public List<Building> Buildings = new();
		public List<VillagerRecord> Villagers = new();
		public int[] Stock = StartingStock();
		public List<Quarry> Quarries = new();

		/// <summary>The floor through the underworld. Null until a shaft gets that far down.</summary>
		public Causeway Causeway;

		/// <summary>Set once the player has been told that it is finished.</summary>
		public bool CausewayOpened;

		/// <summary>Bosses the village has said it is ready for. See BossHunt for the keys.</summary>
		public List<string> Heralded = new();

		/// <summary>The day the village will be fit to challenge another boss. 0 if it already is.</summary>
		public int RestedOn;

		/// <summary>The first day another guest house may be started.</summary>
		public int NextGuesthouse;

		/// <summary>True if they are resting because the last challenge was lost.</summary>
		public bool Weary;

		public bool IsRecovering => Day < RestedOn;

		/// <summary>What the storehouse chests held when last checked. Any difference is the player's doing. Null for an old save that did not say.</summary>
		public Dictionary<int, int> Shelved = new();

		/// <summary>What the player has stored there and not taken back, and the most they have been thanked for. See Storehouse for the keys.</summary>
		public Dictionary<int, int> Credit = new();
		public Dictionary<int, int> Thanked = new();

		/// <summary>What the player has stolen and not brought back.</summary>
		public Dictionary<int, int> Owed = new();

		/// <summary>True until the storehouse has been looked over once after loading.</summary>
		public bool IsJustLoaded;

		/// <summary>True for a save from before the village kept track of which chests the player uses.</summary>
		public bool IsFromBeforeLooting;

		/// <summary>Goods that do not yet add up to a point of Standing, or to a denier.</summary>
		public int TowardsStanding, Unpaid;

		/// <summary>Bosses fought at the player's call, longest ago first.</summary>
		public List<string> Fought = new();

		/// <summary>Wood and stone the player has ever provided.</summary>
		public int Contributed;

		/// <summary>Ore ever brought home.</summary>
		public int Ore;

		/// <summary>How far the adventurers' weapons, the guards' weapons and the quarriers' pickaxes have come. See Outfitting.</summary>
		public int Gear;
		public int GuardGear;
		public int PickTier;

		/// <summary>Where adventurers have been lately, so that they look somewhere new.</summary>
		public List<Point> Explored = new();

		/// <summary>How the village regards the player, from -100 to 100.</summary>
		public int Standing;
		public int Day;
		public QuestLog Quests = new();

		/// <summary>The age the village has reached, the last one that every building has been reworked for, and the last one announced as within reach.</summary>
		public int Age, Styled, AgeHeralded;

		/// <summary>What the university has worked out, what it is working on, and how far that has come. See Research.</summary>
		public List<string> Learned = new();
		public string Studying = "";
		public int Studied;

		public bool Knows(string topic) => Learned.Contains(topic);

		/// <summary>The first day another raid may come, how many there have been, and how the next one will go about it.</summary>
		public int NextRaid, RaidsFought;
		public int RaidSide = 1;
		public bool IsRaidTonight, IsBanditRaid, HasWarned;

		/// <summary>The days on which these last happened, or 0.</summary>
		public int LastVictory, LastDefeat, LastDeath;

		/// <summary>True while there is raid damage to put right, which comes before building anything new.</summary>
		public bool NeedsRepair;

		/// <summary>True when the last search for a building plot failed.</summary>
		public bool NoRoom;

		/// <summary>True if that is what is holding it up. Enlarging a building takes no new ground.</summary>
		public bool IsShortOfRoom => NoRoom && NextToGrow == null;

		/// <summary>Blocks the player has placed near the village, by one tile of each. Villagers never touch these.</summary>
		public HashSet<int> PlayerPlaced = new();
		/// <summary>The same for background walls.</summary>
		public HashSet<int> PlayerWalls = new();

		public Building Hall => Buildings[0];
		public Building Site => Buildings.FirstOrDefault(b => !b.Complete);
		public int Population => Villagers.Count(v => v.Alive);

		/// <summary>The next building the village wants, or null once everything is built.</summary>
		public Blueprint NextPlan => NextToGrow is Building building ? Blueprint.Of(building.Plan, building.Level + 1) : UnbuiltPlans.FirstOrDefault();

		/// <summary>The building to enlarge next. Null while there are more pressing things to build. Growing up and down comes before spreading out.</summary>
		public Building NextToGrow
		{
			get {
				int grown = Buildings.Sum(b => b.Level - 1);
				if (Buildings.Count(b => b.Plan != Guests.Plan) < FirstGrowthAt + (NoRoom ? 0 : grown) && UnbuiltPlans.Any())
					return null;
				return Blueprint.Enlargements.Select(e => Buildings.Find(b => b.Plan == e.Plan && b.Complete && b.Level == e.Level - 1 && !b.CannotGrow)).FirstOrDefault(b => b != null);
			}
		}

		/// <summary>How much of each good there is room for.</summary>
		public int Room => Storehouse.Find(this) is not Building store ? 250 : store.Level switch { 1 => 600, 2 => 1500, _ => 4000 };

		private const int FirstGrowthAt = 4;
		// More than the storehouse could ever hold.
		private const int MostStock = 50000000;

		// Before version 6, the amount of ore alone decided how well equipped the adventurers were.
		private static readonly int[] OreForGear = { 30, 100, 220, 400 };

		public IEnumerable<Blueprint> UnbuiltPlans => Blueprint.GrowthOrder.Where(p => Buildings.All(b => b.Plan != p.Key && b.Plan != p.Narrower?.Key) && !(p.Key == "University" && HasStudy));

		/// <summary>True if the scholar works on an upper floor of the hall, for want of a plot. That is the hall's third level.</summary>
		public bool HasStudy => Buildings.Any(b => b.Plan == Blueprint.Hall.Key && b.Level > 2);

		/// <summary>What the village is putting goods by for. Null if there is nothing, or nowhere to put it.</summary>
		public Blueprint SavingFor => IsShortOfRoom ? AwaitingGoods : NextPlan;

		/// <summary>The plan the last search for land stopped at for want of goods, after passing over those with no plot. Not saved, as it is found again at once.</summary>
		public Blueprint AwaitingGoods;

		private static int[] StartingStock() => new[] { 40, 30, 20 };

		public int this[Good good]
		{
			get => Stock[(int)good];
			set => Stock[(int)good] = Math.Clamp(value, 0, MostStock);
		}

		/// <summary>Adds what the villagers bring in, up to what there is room for.</summary>
		public void Gather(Good good, int count) => this[good] += Math.Clamp(Room - this[good], 0, Math.Max(0, count));

		private const int LandMargin = 30;

		/// <summary>True for a player on the village's own land, above ground.</summary>
		public bool IsOnLand(Player player)
		{
			Point at = player.Center.ToTileCoordinates();
			return at.X > Left - LandMargin && at.X < Right + LandMargin && Math.Abs(at.Y - Hall.GroundY) < LandMargin * 2;
		}

		public VillagerRecord Find(int id) => Villagers.FirstOrDefault(v => v.Id == id);

		public VillagerRecord Settle(Profession profession, int home)
		{
			var record = new VillagerRecord {
				Id = Villagers.Count,
				Name = VillagerNames.PickUnused(Villagers),
				Profession = profession,
				Home = home
			};
			Villagers.Add(record);
			return record;
		}

		/// <summary>Every village has someone armed from the start. Villages founded before that was so gain one on loading.</summary>
		public void EnsureGuard()
		{
			if (Villagers.All(v => v.Profession != Profession.Guard))
				Settle(Profession.Guard, 0);
		}

		/// <summary>
		/// The bed someone sleeps in: one in their own home, or else whichever is spare elsewhere. Null if there are not enough to go round.
		/// Guards are up all night and need none.
		/// </summary>
		public (Building Building, Furnishing Bed)? BedOf(VillagerRecord record)
		{
			var beds = Buildings.Where(b => b.IsUsable && b.Plan != Guests.Plan).SelectMany(b => b.Blueprint.Furnishings.Where(f => f.Tile == Terraria.ID.TileID.Beds && Blueprint.IsFurnished(b, f)).Select(f => (Building: b, Bed: f))).ToList();
			var sleepers = Villagers.Where(v => v.Profession != Profession.Guard).ToList();
			var without = new List<VillagerRecord>();
			foreach (VillagerRecord v in sleepers) {
				int own = beds.FindIndex(b => Buildings.IndexOf(b.Building) == v.Home);
				if (own < 0) {
					without.Add(v);
					continue;
				}
				if (v == record)
					return beds[own];
				beds.RemoveAt(own);
			}
			int place = without.IndexOf(record);
			return place >= 0 && place < beds.Count ? beds[place] : null;
		}

		/// <summary>The open quarries of everyone who lives in the same lodge, deepest first. They work on one at a time together.</summary>
		public List<Quarry> QuarriesOf(VillagerRecord record) =>
			Quarries.Where(q => !q.Exhausted && (q.Digger == record.Id || Find(q.Digger)?.Home == record.Home)).OrderByDescending(q => q.Depth).ToList();

		/// <summary>The quarry someone is down in, or null.</summary>
		public Quarry QuarryAt(Vector2 feet) => Quarries.FirstOrDefault(q => q.Contains(feet));

		public static int Pack(int x, int y) => x + y * Main.maxTilesX;

		/// <summary>True for anything the player put here, in front or behind.</summary>
		public bool IsPlayerPlaced(int x, int y) => IsPlayersTile(x, y) || IsPlayersWall(x, y);

		public bool IsPlayersWall(int x, int y) => PlayerWalls.Contains(Pack(x, y));

		/// <summary>True for the player's blocks, every tile of their furniture, and the trees they planted.</summary>
		public bool IsPlayersTile(int x, int y)
		{
			if (PlayerPlaced.Contains(Pack(x, y)))
				return true;
			Tile tile = Main.tile[x, y];
			if (!tile.HasTile || !Main.tileFrameImportant[tile.TileType])
				return false;
			if (Terraria.ID.TileID.Sets.IsATreeTrunk[tile.TileType]) {
				while (y < Main.maxTilesY - 10 && Main.tile[x, y + 1].HasTile && Terraria.ID.TileID.Sets.IsATreeTrunk[Main.tile[x, y + 1].TileType])
					y++;
				return PlayerPlaced.Contains(Pack(x, y));
			}
			if (Terrain.ObjectAt(x, y) is not Rectangle whole)
				return false;
			for (int column = whole.Left; column < whole.Right; column++) {
				for (int row = whole.Top; row < whole.Bottom; row++) {
					if (PlayerPlaced.Contains(Pack(column, row)))
						return true;
				}
			}
			return false;
		}

		/// <summary>True for ground that holds up a chest, or furniture or a tree of the player's, which would break without it.</summary>
		public bool IsSupport(int x, int y)
		{
			Tile above = Main.tile[x, y - 1];
			if (!above.HasTile)
				return false;
			if (Terraria.ID.TileID.Sets.IsATreeTrunk[above.TileType])
				return IsPlayersTile(x, y - 1);
			return Terrain.ObjectAt(x, y - 1) != null && (Main.tileContainer[above.TileType] || IsPlayersTile(x, y - 1));
		}

		public Building BuildingAt(int x, int y) => Buildings.FirstOrDefault(b => b.Whole.Contains(x, y) && !b.Blueprint.IsEarth(x - b.Position.X, y - b.Position.Y));

		public TagCompound Save()
		{
			TagCompound tag = SaveBasics();
			tag["age"] = new[] { Age, Styled, AgeHeralded };
			tag["learned"] = Learned.ToList();
			tag["studying"] = Studying;
			tag["studied"] = Studied;
			tag["raids"] = new[] { NextRaid, RaidsFought, RaidSide, IsRaidTonight ? 1 : 0, IsBanditRaid ? 1 : 0, HasWarned ? 1 : 0, LastVictory, LastDefeat, LastDeath, NeedsRepair ? 1 : 0 };
			if (Causeway != null)
				tag["causeway"] = Causeway.Save();
			return tag;
		}

		private TagCompound SaveBasics() => new() {
			["version"] = SaveVersion,
			["heralded"] = Heralded.ToList(),
			["restedOn"] = RestedOn,
			["nextGuesthouse"] = NextGuesthouse,
			["weary"] = Weary,
			["causewayOpened"] = CausewayOpened,
			["left"] = Left,
			["right"] = Right,
			["buildings"] = Buildings.Select(b => b.Save()).ToList(),
			["villagers"] = Villagers.Select(v => v.Save()).ToList(),
			["stock"] = Stock,
			["quarries"] = Quarries.Select(q => q.Save()).ToList(),
			["shelvedItems"] = Tally(Shelved ?? new()),
			["creditItems"] = Tally(Credit),
			["thankedItems"] = Tally(Thanked),
			["owedItems"] = Tally(Owed),
			["towardsStanding"] = TowardsStanding,
			["unpaid"] = Unpaid,
			["fought"] = Fought.ToList(),
			["contributed"] = Contributed,
			["ore"] = Ore,
			["gear"] = Gear,
			["guardGear"] = GuardGear,
			["pickTier"] = PickTier,
			["explored"] = Explored.SelectMany(p => new[] { p.X, p.Y }).ToArray(),
			["standing"] = Standing,
			["day"] = Day,
			["quests"] = Quests.Save(),
			["playerPlaced"] = PlayerPlaced.ToArray(),
			["playerWalls"] = PlayerWalls.ToArray()
		};

		// Items go by name, because the numbers of modded ones can change. Goods have a number below 0.
		private static TagCompound Tally(Dictionary<int, int> counts)
		{
			var tag = new TagCompound();
			foreach ((int key, int count) in counts.Where(p => p.Value != 0))
				tag[key < 0 ? key.ToString() : VillagerRecord.NameOf(key)] = count;
			return tag;
		}

		private static Dictionary<int, int> LoadTally(TagCompound tag, string name)
		{
			// Older saves used numbers for everything.
			if (!tag.ContainsKey(name + "Items"))
				return tag.GetIntArray(name).Chunk(2).ToDictionary(p => p[0], p => p[1]);
			var counts = new Dictionary<int, int>();
			foreach (KeyValuePair<string, object> entry in tag.GetCompound(name + "Items")) {
				int key = int.TryParse(entry.Key, out int number) && number < 0 ? number : VillagerRecord.TypeOf(entry.Key);
				if (key != 0)
					counts[key] = (int)entry.Value;
			}
			return counts;
		}

		public static VillageState Load(TagCompound tag)
		{
			var village = new VillageState {
				Left = tag.GetInt("left"),
				Right = tag.GetInt("right"),
				Villagers = tag.GetList<TagCompound>("villagers").Select(VillagerRecord.Load).ToList(),
				IsJustLoaded = true,
				IsFromBeforeLooting = tag.GetInt("version") < 6
			};

			// Version 1 knew only the hall and had no economy; the defaults fill in the rest.
			if (tag.GetInt("version") < 2) {
				village.Buildings.Add(new Building {
					Plan = Blueprint.Hall.Key,
					Position = new Point(tag.GetInt("hallX"), tag.GetInt("hallY")),
					Complete = true
				});
				village.EnsureGuard();
				return village;
			}

			village.Buildings = tag.GetList<TagCompound>("buildings").Select(Building.Load).ToList();
			int[] stock = tag.GetIntArray("stock");
			Array.Copy(stock, village.Stock, Math.Min(stock.Length, village.Stock.Length));
			village.Quarries = tag.GetList<TagCompound>("quarries").Select(Quarry.Load).Where(q => q != null).ToList();
			village.Shelved = tag.GetInt("version") < 4 ? null : LoadTally(tag, "shelved");
			village.Credit = LoadTally(tag, "credit");
			village.Thanked = LoadTally(tag, "thanked");
			village.Owed = LoadTally(tag, "owed");
			village.TowardsStanding = tag.GetInt("towardsStanding");
			village.Unpaid = tag.GetInt("unpaid");
			village.Fought = tag.GetList<string>("fought").ToList();
			village.Contributed = tag.GetInt("contributed");
			village.Ore = tag.GetInt("ore");
			village.Gear = tag.GetInt("version") < 6 ? OreForGear.Count(needed => village.Ore >= needed) : tag.GetInt("gear");
			village.GuardGear = tag.GetInt("guardGear");
			village.PickTier = tag.GetInt("pickTier");
			village.Explored = tag.GetIntArray("explored").Chunk(2).Select(p => new Point(p[0], p[1])).ToList();
			village.Standing = tag.GetInt("standing");
			village.Day = tag.GetInt("day");
			village.Quests = QuestLog.Load(tag.GetCompound("quests"));
			village.PlayerPlaced = new HashSet<int>(tag.GetIntArray("playerPlaced"));
			// Blocks and walls used to share one list.
			village.PlayerWalls = new HashSet<int>(tag.GetIntArray(tag.ContainsKey("playerWalls") ? "playerWalls" : "playerPlaced"));
			if (tag.ContainsKey("causeway"))
				village.Causeway = Causeway.Load(tag.GetCompound("causeway"));
			village.CausewayOpened = tag.GetBool("causewayOpened");
			village.Heralded = tag.GetList<string>("heralded").ToList();
			village.RestedOn = tag.GetInt("restedOn");
			village.NextGuesthouse = tag.GetInt("nextGuesthouse");
			village.Weary = tag.GetBool("weary");
			if (tag.GetIntArray("age") is { Length: 3 } age)
				(village.Age, village.Styled, village.AgeHeralded) = (Math.Clamp(age[0], 0, Ages.Last), age[1], age[2]);
			village.Learned = tag.GetList<string>("learned").ToList();
			village.Studying = tag.GetString("studying");
			village.Studied = tag.GetInt("studied");
			if (tag.GetIntArray("raids") is { Length: 10 } raids) {
				(village.NextRaid, village.RaidsFought, village.RaidSide) = (raids[0], raids[1], raids[2]);
				(village.IsRaidTonight, village.IsBanditRaid, village.HasWarned) = (raids[3] != 0, raids[4] != 0, raids[5] != 0);
				(village.LastVictory, village.LastDefeat, village.LastDeath, village.NeedsRepair) = (raids[6], raids[7], raids[8], raids[9] != 0);
			}
			village.EnsureGuard();
			return village;
		}
	}
}
