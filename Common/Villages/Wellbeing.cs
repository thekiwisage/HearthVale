using System;
using System.Collections.Generic;
using System.Linq;

namespace HearthVale.Common.Villages
{
	/// <summary>What villagers learn from their work, and how content they are. Both decide how fast they get things done.</summary>
	public static class Wellbeing
	{
		public const int BestLevel = 5;
		public const int UsualMood = 60;

		// Ticks of work it takes to reach each level after the first.
		private static readonly int[] Needed = { 40000, 100000, 200000, 350000 };
		private const int MostChange = 12;
		private const int Recent = 3;

		public static int LevelOf(VillagerRecord record) => 1 + Needed.Count(n => record.Practice >= n);

		/// <summary>How quickly someone works: up to 40% faster with skill, and 15% either way with their mood.</summary>
		public static float Pace(VillagerRecord record) => (1 + 0.1f * (LevelOf(record) - 1)) * (0.85f + 0.3f * record.Mood / 100);

		public static void Practise(VillagerRecord record, int ticks)
		{
			int before = LevelOf(record);
			record.Practice = Math.Min(record.Practice + ticks, Needed[^1]);
			int level = LevelOf(record);
			if (level > before && level >= 3)
				VillageSystem.Announce("Wellbeing.Improved", record.Name, LevelName(level), VillageSystem.ProfessionName(record.Profession).ToLower());
		}

		public static string LevelName(int level) => VillageSystem.Text($"Wellbeing.Levels.{level}");

		/// <summary>What weighs on someone, for better or worse, the heaviest first.</summary>
		public static List<(string Key, int Weight)> Reasons(VillageState village, VillagerRecord record)
		{
			bool IsRecent(int day) => day > 0 && village.Day - day <= Recent;
			var reasons = new List<(string, int)> { village[Good.Food] > 0 ? ("Fed", 12) : ("Hungry", -25) };
			if (record.Profession != Profession.Guard)
				reasons.Add(village.BedOf(record) != null ? ("Bed", 10) : ("NoBed", -15));
			if (IsRecent(village.LastDefeat))
				reasons.Add(("Robbed", -20));
			else if (IsRecent(village.LastVictory))
				reasons.Add(("Victory", 12));
			if (IsRecent(village.LastDeath))
				reasons.Add(("Grief", -12));
			if (village.NeedsRepair)
				reasons.Add(("Damage", -8));
			int guards = village.Villagers.Count(v => v.Alive && v.Profession == Profession.Guard);
			reasons.Add(guards == 0 ? ("Unguarded", -12) : guards > 1 ? ("Guarded", 8) : ("Guarded", 4));
			if (village.Buildings.Any(b => b.Plan == "Chapel" && b.IsUsable))
				reasons.Add(("Chapel", 6));
			return reasons.OrderByDescending(r => Math.Abs(r.Item2)).ToList();
		}

		public static void NewDay(VillageState village)
		{
			foreach (VillagerRecord record in village.Villagers.Where(v => v.Alive)) {
				int target = Math.Clamp(50 + Reasons(village, record).Sum(r => r.Weight), 0, 100);
				record.Mood += Math.Clamp(target - record.Mood, -MostChange, MostChange);
			}
		}

		private static string MoodName(int mood) => VillageSystem.Text("Wellbeing.Moods." + (mood >= 75 ? "Happy" : mood >= 50 ? "Content" : mood >= 30 ? "Uneasy" : "Miserable"));

		/// <summary>One line on how someone is doing, with their chief complaint if they have one.</summary>
		public static string Describe(VillageState village, VillagerRecord record)
		{
			string line = VillageSystem.Text("Wellbeing.Line", LevelName(LevelOf(record)), LevelOf(record), BestLevel, MoodName(record.Mood));
			(string key, int weight) = Reasons(village, record).Find(r => r.Weight < 0);
			return weight < 0 ? $"{line} {VillageSystem.Text($"Wellbeing.Reasons.{key}")}" : line;
		}
	}
}