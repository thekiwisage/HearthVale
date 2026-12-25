using System;
using HearthVale.Common.Villages;

namespace HearthVale.Common.Quests
{
	public enum Rank
	{
		Outlaw,
		Distrusted,
		Stranger,
		Friend,
		Trusted,
		Kin
	}

	/// <summary>Turns the village's Standing score into a rank and the prices that go with it.</summary>
	public static class Reputation
	{
		public const int FriendAt = 20;
		public const int TrustedAt = 50;
		public const int KinAt = 80;

		public static Rank RankOf(VillageState village) => village.Standing switch {
			<= -40 => Rank.Outlaw,
			< 0 => Rank.Distrusted,
			< FriendAt => Rank.Stranger,
			< TrustedAt => Rank.Friend,
			< KinAt => Rank.Trusted,
			_ => Rank.Kin
		};

		public static string RankName(Rank rank) => VillageSystem.Text($"Ranks.{rank}");

		public static double PriceMultiplier(VillageState village) => (village.Knows("Ledger") ? 0.9 : 1) * RankMultiplier(village);

		private static double RankMultiplier(VillageState village) => RankOf(village) switch {
			Rank.Distrusted => 1.5,
			Rank.Friend => 0.9,
			Rank.Trusted => 0.8,
			Rank.Kin => 0.7,
			_ => 1
		};

		public static void Change(VillageState village, int amount)
		{
			if (amount == 0)
				return;
			Rank before = RankOf(village);
			village.Standing = Math.Clamp(village.Standing + amount, -100, 100);
			Rank after = RankOf(village);
			if (after != before)
				VillageSystem.Announce("Village.RankChanged", RankName(after));
		}
	}
}
