using System.Linq;
using HearthVale.Common.Villages;
using HearthVale.Content.Items;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.Utilities;

namespace HearthVale.Common.Quests
{
	/// <summary>Tracks one story quest and one errand at a time.</summary>
	public class QuestLog
	{
		private const int ErrandDays = 3;

		public int StoryStage;
		public bool StoryAccepted;

		public Quest Errand;
		public bool ErrandAccepted;
		public int ErrandKills;
		public int ErrandDaysLeft;

		public Quest Story => StoryStage < Quest.Story.Count ? Quest.Story[StoryStage] : null;

		/// <summary>The quest the reeve should bring up when none is ready to hand in.</summary>
		private Quest Unaccepted => Story != null && !StoryAccepted ? Story : Errand != null && !ErrandAccepted ? Errand : null;

		private Quest Finished(VillageState village, Player player)
		{
			if (StoryAccepted && IsDone(Story, village, player))
				return Story;
			return ErrandAccepted && IsDone(Errand, village, player) ? Errand : null;
		}

		private bool IsDone(Quest quest, VillageState village, Player player) =>
			quest != null && quest.Progress(village, player, ErrandKills) >= quest.Required;

		public void NewDay()
		{
			if (ErrandAccepted && --ErrandDaysLeft <= 0) {
				VillageSystem.Announce("Village.ErrandExpired", Errand.Title);
				Errand = null;
				ErrandAccepted = false;
			}
			if (!ErrandAccepted) {
				Quest previous = Errand;
				var choices = new WeightedRandom<Quest>(Main.rand);
				foreach (Quest quest in Quest.Errands.Where(q => q != previous))
					choices.Add(quest);
				Errand = choices.Get();
			}
		}

		public string ButtonText(VillageState village, Player player, Quest offered) =>
			VillageSystem.Text(offered != null ? "Buttons.Accept" : Finished(village, player) != null ? "Buttons.HandIn" : "Buttons.Quests");

		/// <summary>Handles a press of the reeve's quest button. <paramref name="offered"/> is the quest on screen awaiting an answer.</summary>
		public string Talk(VillageState village, Player player, ref Quest offered)
		{
			if (offered != null) {
				Accept(offered);
				offered = null;
				return VillageSystem.Text("Village.QuestAccepted") + "\n\n" + Summary(village, player);
			}

			if (Finished(village, player) is Quest done)
				return HandIn(done, village, player);

			if (Reputation.RankOf(village) == Rank.Outlaw)
				return VillageSystem.Text("Village.OutlawQuests");

			offered = Unaccepted;
			if (offered != null)
				return $"[c/F2C94C:{offered.Title}]\n{offered.Offer}\n{RewardText(offered)}";

			string summary = Summary(village, player);
			return summary.Length > 0 ? summary : VillageSystem.Text("Village.NoQuests");
		}

		private void Accept(Quest quest)
		{
			if (quest == Story) {
				StoryAccepted = true;
			}
			else {
				ErrandAccepted = true;
				ErrandKills = 0;
				ErrandDaysLeft = ErrandDays;
			}
		}

		private string HandIn(Quest quest, VillageState village, Player player)
		{
			quest.Collect(player);
			player.QuickSpawnItem(player.GetSource_GiftOrReward(), ModContent.ItemType<Denier>(), quest.Deniers);
			Reputation.Change(village, quest.Standing);

			if (quest == Story) {
				StoryStage++;
				StoryAccepted = false;
			}
			else {
				Errand = null;
				ErrandAccepted = false;
			}
			return $"{quest.Thanks}\n{RewardText(quest)}";
		}

		private static string RewardText(Quest quest) => VillageSystem.Text("Village.Reward", quest.Deniers, quest.Standing);

		/// <summary>Progress on accepted quests, one per line. Empty if there are none.</summary>
		public string Summary(VillageState village, Player player)
		{
			string text = "";
			if (StoryAccepted && Story != null)
				text += Line(Story, village, player);
			if (ErrandAccepted && Errand != null)
				text += (text.Length > 0 ? "\n" : "") + Line(Errand, village, player) + " " + VillageSystem.Text("Village.DaysLeft", ErrandDaysLeft);
			return text;
		}

		private string Line(Quest quest, VillageState village, Player player) =>
			$"{quest.Title}: {quest.Progress(village, player, ErrandKills)}/{quest.Required}";

		public void CountKill(NPC npc)
		{
			if (ErrandAccepted && Errand?.Foe != null && ErrandKills < Errand.Required && Errand.Foe(npc) && ++ErrandKills == Errand.Required)
				VillageSystem.Announce("Village.ErrandReady", Errand.Title);
		}

		public bool IsSeeking(string storyKey) => StoryAccepted && Story?.Key == storyKey;

		public TagCompound Save() => new() {
			["storyStage"] = StoryStage,
			["storyAccepted"] = StoryAccepted,
			["errand"] = Errand?.Key ?? "",
			["errandAccepted"] = ErrandAccepted,
			["errandKills"] = ErrandKills,
			["errandDaysLeft"] = ErrandDaysLeft
		};

		public static QuestLog Load(TagCompound tag)
		{
			Quest errand = Quest.Errands.FirstOrDefault(q => q.Key == tag.GetString("errand"));
			return new QuestLog {
				StoryStage = tag.GetInt("storyStage"),
				StoryAccepted = tag.GetBool("storyAccepted"),
				Errand = errand,
				ErrandAccepted = errand != null && tag.GetBool("errandAccepted"),
				ErrandKills = tag.GetInt("errandKills"),
				ErrandDaysLeft = tag.GetInt("errandDaysLeft")
			};
		}
	}
}
