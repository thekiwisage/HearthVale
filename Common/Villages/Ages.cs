using System;
using System.Collections.Generic;
using Terraria;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// The village moves on to a new age once the bosses that hold it back are beaten and it has saved up enough.
	/// Then the mason goes over every building in turn, and everyone gets new clothes.
	/// </summary>
	public static class Ages
	{
		private record Step(int Wood, int Stone, Func<bool> IsOpen);

		// What it takes to reach each age after the first.
		private static readonly Step[] Steps = {
			new(120, 200, () => NPC.downedSlimeKing && NPC.downedBoss1),
			new(200, 350, () => NPC.downedBoss3),
			new(300, 500, () => Main.hardMode)
		};

		public static int Last => Steps.Length;

		public static string Name(int age) => VillageSystem.Text($"Ages.{age}.Name");

		/// <summary>Where things stand, for the reeve to tell.</summary>
		public static string Describe(VillageState village)
		{
			string now = VillageSystem.Text("Ages.Now", Name(village.Age));
			if (village.Age >= Last)
				return now;
			Step step = Steps[village.Age];
			return $"{now} " + (step.IsOpen()
				? VillageSystem.Text("Ages.Saving", Name(village.Age + 1), Math.Min(village[Good.Wood], step.Wood), step.Wood, Math.Min(village[Good.Stone], step.Stone), step.Stone)
				: VillageSystem.Text($"Ages.{village.Age + 1}.Needs", Name(village.Age + 1)));
		}

		/// <summary>True when the village should put goods by for the next age and not start anything else.</summary>
		public static bool IsSavingUp(VillageState village) => village.Age < Last && village.Styled >= village.Age && Steps[village.Age].IsOpen();

		/// <summary>Call about once a second.</summary>
		public static void Update(VillageState village)
		{
			// One age at a time, with nothing half built.
			if (!IsSavingUp(village) || village.Site != null || village.NeedsRepair || Raids.IsOn)
				return;
			Step step = Steps[village.Age];
			if (village.AgeHeralded <= village.Age) {
				village.AgeHeralded = village.Age + 1;
				VillageSystem.Announce("Ages.Ready", Name(village.Age + 1), step.Wood, step.Stone);
			}
			if (village[Good.Wood] < step.Wood || village[Good.Stone] < step.Stone)
				return;
			village[Good.Wood] -= step.Wood;
			village[Good.Stone] -= step.Stone;
			village.Age++;
			foreach (Building building in village.Buildings)
				building.Style = village.Age;
			VillageSystem.Announce("Ages.Begun", Name(village.Age));
		}
	}
}