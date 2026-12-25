using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using Microsoft.Xna.Framework;
using Terraria;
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
		Priest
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

		public TagCompound Save() => new() {
			["id"] = Id,
			["name"] = Name,
			["profession"] = Profession.ToString(),
			["alive"] = Alive,
			["home"] = Home
		};

		public static VillagerRecord Load(TagCompound tag) => new() {
			Id = tag.GetInt("id"),
			Name = tag.GetString("name"),
			Profession = Enum.TryParse(tag.GetString("profession"), out Profession p) ? p : Profession.Farmer,
			Alive = tag.GetBool("alive"),
			Home = tag.GetInt("home")
		};
	}

	public class Building
	{
		public string Plan;
		public Point Position;

		/// <summary>Columns on either side that are graded so villagers can walk up to the door.</summary>
		public int Apron;
		public bool Complete;

		public Blueprint Blueprint => Blueprint.All[Plan];
		public Rectangle Area => new(Position.X, Position.Y, Blueprint.Width, Blueprint.Height);
		public int GroundY => Area.Bottom - 1;

		public TagCompound Save() => new() {
			["plan"] = Plan,
			["x"] = Position.X,
			["y"] = Position.Y,
			["apron"] = Apron,
			["complete"] = Complete
		};

		public static Building Load(TagCompound tag) => new() {
			Plan = tag.GetString("plan"),
			Position = new Point(tag.GetInt("x"), tag.GetInt("y")),
			Apron = tag.GetInt("apron"),
			Complete = tag.GetBool("complete")
		};
	}

	/// <summary>
	/// Everything the village needs to remember. It holds data only, so it can be saved,
	/// and later sent to other players, without touching NPCs or tiles.
	/// All coordinates are in tiles.
	/// </summary>
	public class VillageState
	{
		private const int SaveVersion = 2;

		/// <summary>First and last columns of the land the village claims.</summary>
		public int Left;
		public int Right;

		/// <summary>The hall is always first.</summary>
		public List<Building> Buildings = new();
		public List<VillagerRecord> Villagers = new();
		public int[] Stock = StartingStock();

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
		public Blueprint NextPlan => UnbuiltPlans.FirstOrDefault();

		public IEnumerable<Blueprint> UnbuiltPlans => Blueprint.GrowthOrder.Where(p => Buildings.All(b => b.Plan != p.Key));

		private static int[] StartingStock() => new[] { 40, 30, 20 };

		public int this[Good good]
		{
			get => Stock[(int)good];
			set => Stock[(int)good] = Math.Clamp(value, 0, 999);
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

		public static int Pack(int x, int y) => x + y * Main.maxTilesX;

		public bool IsPlayerPlaced(int x, int y) => PlayerPlaced.Contains(Pack(x, y));

		public Building BuildingAt(int x, int y) => Buildings.FirstOrDefault(b => b.Area.Contains(x, y));

		public TagCompound Save() => new() {
			["version"] = SaveVersion,
			["left"] = Left,
			["right"] = Right,
			["buildings"] = Buildings.Select(b => b.Save()).ToList(),
			["villagers"] = Villagers.Select(v => v.Save()).ToList(),
			["stock"] = Stock,
			["standing"] = Standing,
			["day"] = Day,
			["quests"] = Quests.Save(),
			["playerPlaced"] = PlayerPlaced.ToArray()
		};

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
			village.Standing = tag.GetInt("standing");
			village.Day = tag.GetInt("day");
			village.Quests = QuestLog.Load(tag.GetCompound("quests"));
			village.PlayerPlaced = new HashSet<int>(tag.GetIntArray("playerPlaced"));
			village.EnsureGuard();
			return village;
		}
	}
}
