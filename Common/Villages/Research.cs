using System;
using System.Collections.Generic;
using System.Linq;

namespace HearthVale.Common.Villages
{
	/// <summary>Something the university can work out, after which the whole village is better for it.</summary>
	/// <param name="Days">How long it takes a scholar with no experience.</param>
	/// <param name="Age">The first age in which it can be studied.</param>
	public record Topic(string Key, int Days, int Wood, int Stone, int Food, int Age = 0)
	{
		public string Name => VillageSystem.Text($"Research.{Key}.Name");
		public string Effect => VillageSystem.Text($"Research.{Key}.Effect");
	}

	/// <summary>
	/// The scholar's studies. The player can choose what comes next, and otherwise the scholar picks something. A day's study is
	/// counted in quarters so that a practised scholar gets through it faster.
	/// </summary>
	public static class Research
	{
		private const int Quarters = 4;

		public static readonly IReadOnlyList<Topic> Topics = new Topic[] {
			new("Masonry", 2, 60, 120, 0),
			new("CropRotation", 2, 40, 0, 60),
			new("Tools", 3, 80, 80, 0),
			new("Beacons", 2, 90, 60, 0),
			new("Fortification", 3, 60, 200, 0, Age: 1),
			new("Drill", 3, 60, 60, 60, Age: 1),
			new("Medicine", 3, 30, 30, 90),
			new("Ledger", 2, 80, 0, 40),
			new("Steelwork", 4, 100, 250, 60, Age: 2),
			new("GreatWorks", 5, 200, 400, 100, Age: 3)
		};

		public static Topic Find(string key) => Topics.FirstOrDefault(t => t.Key == key);

		public static VillagerRecord Scholar(VillageState village) => village.Villagers.Find(v => v.Profession == Profession.Scholar && v.Alive);

		/// <summary>What could be studied next.</summary>
		public static List<Topic> Open(VillageState village) => Topics.Where(t => !village.Knows(t.Key) && t.Key != village.Studying && t.Age <= village.Age).ToList();

		public static bool CanAfford(VillageState village, Topic topic) =>
			village[Good.Wood] >= topic.Wood && village[Good.Stone] >= topic.Stone && village[Good.Food] >= topic.Food;

		/// <summary>Days left for the current study, rounded up.</summary>
		public static int DaysLeft(VillageState village) =>
			Find(village.Studying) is Topic topic && Scholar(village) is VillagerRecord scholar
				? (int)Math.Ceiling((topic.Days * Quarters - village.Studied) / (float)DailyProgress(scholar)) : 0;

		private static int DailyProgress(VillagerRecord scholar) => Quarters + Wellbeing.LevelOf(scholar) - 1;

		/// <summary>Sets the scholar to work on something. Returns whether the village could spare what it takes.</summary>
		public static bool Begin(VillageState village, Topic topic)
		{
			if (Find(village.Studying) != null || village.Knows(topic.Key) || topic.Age > village.Age || !CanAfford(village, topic))
				return false;
			village[Good.Wood] -= topic.Wood;
			village[Good.Stone] -= topic.Stone;
			village[Good.Food] -= topic.Food;
			(village.Studying, village.Studied) = (topic.Key, 0);
			VillageSystem.Announce("Research.Begun", topic.Name);
			return true;
		}

		public static void NewDay(VillageState village)
		{
			if (Scholar(village) is not VillagerRecord scholar)
				return;
			if (Find(village.Studying) is Topic topic) {
				village.Studied += DailyProgress(scholar);
				if (village.Studied < topic.Days * Quarters)
					return;
				village.Learned.Add(topic.Key);
				(village.Studying, village.Studied) = ("", 0);
				VillageSystem.Announce("Research.Finished", topic.Name, topic.Effect);
				// The player has today to choose what comes next.
				return;
			}
			// Never at the expense of the next building.
			Blueprint next = village.SavingFor;
			Topic choice = Open(village).Find(t => village[Good.Wood] >= t.Wood + (next?.Wood ?? 0) && village[Good.Stone] >= t.Stone + (next?.Stone ?? 0) && village[Good.Food] >= t.Food * 2);
			if (choice != null)
				Begin(village, choice);
		}
	}
}