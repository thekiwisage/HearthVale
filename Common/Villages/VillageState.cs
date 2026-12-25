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
		Adventurer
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

		// By name, because the numbers of modded items can change.
		private static string NameOf(int type) => type == 0 ? "" : ItemID.Search.GetName(type);
		private static int TypeOf(string name) => ItemID.Search.TryGetId(name ?? "", out int type) ? type : 0;

		public TagCompound Save() => new() {
			["id"] = Id,
			["name"] = Name,
			["profession"] = Profession.ToString(),
			["alive"] = Alive,
			["home"] = Home,
			["blade"] = NameOf(Blade),
			["bow"] = NameOf(Bow),
			["worn"] = Worn.Select(NameOf).ToList()
		};

		public static VillagerRecord Load(TagCompound tag) => new() {
			Id = tag.GetInt("id"),
			Name = tag.GetString("name"),
			Profession = Enum.TryParse(tag.GetString("profession"), out Profession p) ? p : Profession.Farmer,
			Alive = tag.GetBool("alive"),
			Home = tag.GetInt("home"),
			Blade = TypeOf(tag.GetString("blade")),
			Bow = TypeOf(tag.GetString("bow")),
			Worn = tag.GetList<string>("worn").Select(TypeOf).Where(t => t != 0).ToList()
		};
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

		/// <summary>Set when there is no room to enlarge it. Not saved, so it is tried again later.</summary>
		public bool CannotGrow;

		/// <summary>People go on using a building while it is being enlarged.</summary>
		public bool IsUsable => Complete || Level > 1;

		public Blueprint Blueprint => Blueprint.Of(Plan, Level);

		/// <summary>What it looked like before the work now going on, or null if it is new or finished.</summary>
		public Blueprint Before => !Complete && Level > 1 ? Blueprint.Of(Plan, Level - 1) : null;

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
			["level"] = Level
		};

		public static Building Load(TagCompound tag) => new() {
			Plan = tag.GetString("plan"),
			Position = new Point(tag.GetInt("x"), tag.GetInt("y")),
			Apron = tag.GetInt("apron"),
			Complete = tag.GetBool("complete"),
			Level = Math.Max(1, tag.GetInt("level"))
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

		/// <summary>True if they are resting because the last challenge was lost.</summary>
		public bool Weary;

		public bool IsRecovering => Day < RestedOn;

		/// <summary>What the storehouse chests held when last checked. Any difference is the player's doing. Null for an old save that did not say.</summary>
		public Dictionary<int, int> Shelved = new();

		/// <summary>What the player has stored there and not taken back, and the most they have been thanked for. See Storehouse for the keys.</summary>
		public Dictionary<int, int> Credit = new();
		public Dictionary<int, int> Thanked = new();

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

		/// <summary>True when the last search for a building plot failed.</summary>
		public bool NoRoom;

		/// <summary>Blocks and walls the player has placed near the village. Villagers never touch these.</summary>
		public HashSet<int> PlayerPlaced = new();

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
				if (Buildings.Count < FirstGrowthAt + (NoRoom ? 0 : grown) && UnbuiltPlans.Any())
					return null;
				return Blueprint.Enlargements.Select(e => Buildings.Find(b => b.Plan == e.Plan && b.Complete && b.Level == e.Level - 1 && !b.CannotGrow)).FirstOrDefault(b => b != null);
			}
		}

		/// <summary>How much of each good there is room for.</summary>
		public int Room => Storehouse.Find(this) is not Building store ? 200 : store.Level switch { 1 => 600, 2 => 1500, _ => 4000 };

		private const int FirstGrowthAt = 4;
		private const int MostStock = 9999;

		// Before version 6, the amount of ore alone decided how well equipped the adventurers were.
		private static readonly int[] OreForGear = { 30, 100, 220, 400 };

		public IEnumerable<Blueprint> UnbuiltPlans => Blueprint.GrowthOrder.Where(p => Buildings.All(b => b.Plan != p.Key));

		private static int[] StartingStock() => new[] { 40, 30, 20 };

		public int this[Good good]
		{
			get => Stock[(int)good];
			set => Stock[(int)good] = Math.Clamp(value, 0, MostStock);
		}

		/// <summary>Adds what the villagers bring in, up to what there is room for.</summary>
		public void Gather(Good good, int count) => this[good] += Math.Clamp(Room - this[good], 0, Math.Max(0, count));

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

		/// <summary>The quarry someone is down in, or null.</summary>
		public Quarry QuarryAt(Vector2 feet) => Quarries.FirstOrDefault(q => q.Contains(feet));

		public static int Pack(int x, int y) => x + y * Main.maxTilesX;

		public bool IsPlayerPlaced(int x, int y) => PlayerPlaced.Contains(Pack(x, y));

		public Building BuildingAt(int x, int y) => Buildings.FirstOrDefault(b => b.Whole.Contains(x, y) && !b.Blueprint.IsEarth(x - b.Position.X, y - b.Position.Y));

		public TagCompound Save()
		{
			TagCompound tag = SaveBasics();
			if (Causeway != null)
				tag["causeway"] = Causeway.Save();
			return tag;
		}

		private TagCompound SaveBasics() => new() {
			["version"] = SaveVersion,
			["heralded"] = Heralded.ToList(),
			["restedOn"] = RestedOn,
			["weary"] = Weary,
			["causewayOpened"] = CausewayOpened,
			["left"] = Left,
			["right"] = Right,
			["buildings"] = Buildings.Select(b => b.Save()).ToList(),
			["villagers"] = Villagers.Select(v => v.Save()).ToList(),
			["stock"] = Stock,
			["quarries"] = Quarries.Select(q => q.Save()).ToList(),
			["shelved"] = Tally(Shelved ?? new()),
			["credit"] = Tally(Credit),
			["thanked"] = Tally(Thanked),
			["contributed"] = Contributed,
			["ore"] = Ore,
			["gear"] = Gear,
			["guardGear"] = GuardGear,
			["pickTier"] = PickTier,
			["explored"] = Explored.SelectMany(p => new[] { p.X, p.Y }).ToArray(),
			["standing"] = Standing,
			["day"] = Day,
			["quests"] = Quests.Save(),
			["playerPlaced"] = PlayerPlaced.ToArray()
		};

		private static int[] Tally(Dictionary<int, int> counts) => counts.Where(p => p.Value != 0).SelectMany(p => new[] { p.Key, p.Value }).ToArray();

		private static Dictionary<int, int> LoadTally(int[] pairs) => pairs.Chunk(2).ToDictionary(p => p[0], p => p[1]);

		public static VillageState Load(TagCompound tag)
		{
			var village = new VillageState {
				Left = tag.GetInt("left"),
				Right = tag.GetInt("right"),
				Villagers = tag.GetList<TagCompound>("villagers").Select(VillagerRecord.Load).ToList()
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
			village.Shelved = tag.GetInt("version") < 4 ? null : LoadTally(tag.GetIntArray("shelved"));
			village.Credit = LoadTally(tag.GetIntArray("credit"));
			village.Thanked = LoadTally(tag.GetIntArray("thanked"));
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
			if (tag.ContainsKey("causeway"))
				village.Causeway = Causeway.Load(tag.GetCompound("causeway"));
			village.CausewayOpened = tag.GetBool("causewayOpened");
			village.Heralded = tag.GetList<string>("heralded").ToList();
			village.RestedOn = tag.GetInt("restedOn");
			village.Weary = tag.GetBool("weary");
			village.EnsureGuard();
			return village;
		}
	}
}
