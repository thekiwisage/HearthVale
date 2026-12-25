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

		/// <summary>What the player had given the village when the current story quest came up.</summary>
		public int GiftsBefore;

		public Quest Errand;
		public bool ErrandAccepted;
		public int ErrandKills;
		public int ErrandDaysLeft;

		// Whether the player has been told each is ready to hand in.
		private bool storyAnnounced, errandAnnounced;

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
			quest != null && Progress(quest, village, player) >= quest.Required;

		private int Progress(Quest quest, VillageState village, Player player) =>
			quest.Progress(village, player, ErrandKills, village.Contributed - GiftsBefore);

		/// <summary>Tells the player as soon as something can be handed in.</summary>
		public void Update(VillageState village)
		{
			if (Main.dedServ)
				return;
			void Tell(Quest quest, bool accepted, ref bool announced)
			{
				bool ready = accepted && IsDone(quest, village, Main.LocalPlayer);
				// Kills are announced as they are counted.
				if (ready && !announced && quest.Foe == null)
					VillageSystem.Announce("Village.ErrandReady", quest.Title);
				announced = ready;
			}
			Tell(Story, StoryAccepted, ref storyAnnounced);
			Tell(Errand, ErrandAccepted, ref errandAnnounced);
		}

		public void NewDay(VillageState village)
		{
			// The clock stops once there is nothing left to do but hand it in.
			bool isFinished = !Main.dedServ && ErrandAccepted && IsDone(Errand, village, Main.LocalPlayer);
			if (ErrandAccepted && !isFinished && --ErrandDaysLeft <= 0) {
				VillageSystem.Announce("Village.ErrandExpired", Errand.Title);
				Errand = null;
				ErrandAccepted = false;
			}
			if (!ErrandAccepted) {
				Quest previous = Errand;
				var choices = new WeightedRandom<Quest>(Main.rand);
				foreach (Quest quest in Quest.Errands.Where(q => q != previous && IsAvailable(q)))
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
				// The one on screen, even if a new day has brought another since.
				Errand = quest;
				ErrandAccepted = true;
				ErrandKills = 0;
				ErrandDaysLeft = ErrandDays;
			}
		}

		private string HandIn(Quest quest, VillageState village, Player player)
		{
			quest.Collect(village, player);
			player.QuickSpawnItem(player.GetSource_GiftOrReward(), ModContent.ItemType<Denier>(), quest.Deniers);
			Reputation.Change(village, quest.Standing);

			if (quest == Story) {
				StoryStage++;
				GiftsBefore = village.Contributed;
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
			$"{quest.Title}: {Progress(quest, village, player)}/{quest.Required}";

		public void CountKill(NPC npc)
		{
			if (ErrandAccepted && Errand?.Foe != null && ErrandKills < Errand.Required && Errand.Foe(npc) && ++ErrandKills == Errand.Required)
				VillageSystem.Announce("Village.ErrandReady", Errand.Title);
		}

		private static bool IsAvailable(Quest quest) => quest.Available?.Invoke() ?? true;

		public bool IsSeeking(string storyKey) => StoryAccepted && Story?.Key == storyKey;

		public TagCompound Save() => new() {
			["story"] = Story?.Key ?? "",
			["storyAccepted"] = StoryAccepted,
			["giftsBefore"] = GiftsBefore,
			["errand"] = Errand?.Key ?? "",
			["errandAccepted"] = ErrandAccepted,
			["errandKills"] = ErrandKills,
			["errandDaysLeft"] = ErrandDaysLeft
		};

		public static QuestLog Load(TagCompound tag)
		{
			Quest errand = Quest.Errands.FirstOrDefault(q => q.Key == tag.GetString("errand"));
			if (errand != null && !IsAvailable(errand))
				errand = null;

			bool accepted = tag.GetBool("storyAccepted");
			string story = tag.GetString("story");
			if (!tag.ContainsKey("story")) {
				// Older saves stored a position in a shorter list. Anyone sent for the seal too early gets the gentler quests first.
				string[] old = { "FirstRoof", "Seal", "OldKeeper", "Keystone", "DeepFire", "" };
				story = old[System.Math.Clamp(tag.GetInt("storyStage"), 0, old.Length - 1)];
				if (story == "Seal" && !NPC.downedBoss1) {
					story = "Stores";
					accepted = false;
				}
			}
			int stage = Quest.Story.TakeWhile(q => q.Key != story).Count();

			return new QuestLog {
				StoryStage = stage,
				StoryAccepted = accepted,
				GiftsBefore = tag.GetInt("giftsBefore"),
				Errand = errand,
				ErrandAccepted = errand != null && tag.GetBool("errandAccepted"),
				ErrandKills = tag.GetInt("errandKills"),
				ErrandDaysLeft = tag.GetInt("errandDaysLeft")
			};
		}
	}
}
