using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Villages;
using Terraria;
using Terraria.ID;

namespace HearthVale.Content.NPCs
{
	/// <summary>Runs the university. The player can talk over what the village should work out next.</summary>
	public class Scholar : Villager
	{
		// The topic on screen. Only the local player's chat window uses it.
		private static string shown;

		protected override Weapon Melee => new(ItemID.Book, 10, 45);

		protected override bool Collects(Item item) => item.type is ItemID.Book or ItemID.FallenStar;

		protected override Job FindJob(VillageState village, VillagerRecord record) =>
			new() { Place = Middle(VillageSystem.HomeOf(record).Area), Ticks = 1500 };

		public override string GetChat()
		{
			shown = null;
			if (VillageSystem.Village is not VillageState village)
				return base.GetChat();
			string state = Research.Find(village.Studying) is Topic topic
				? VillageSystem.Text("Research.Studying", topic.Name, Research.DaysLeft(village))
				: VillageSystem.Text(Research.Open(village).Count > 0 ? "Research.Free" : "Research.AllKnown");
			return $"{base.GetChat()}\n\n{state}";
		}

		public override void SetChatButtons(ref string button, ref string button2)
		{
			if (VillageSystem.Village is not VillageState village || Research.Open(village).Count == 0)
				return;
			button = VillageSystem.Text(shown == null ? "Buttons.Research" : "Buttons.NextTopic");
			if (shown != null && Research.Find(village.Studying) == null)
				button2 = VillageSystem.Text("Buttons.Study");
		}

		public override void OnChatButtonClicked(bool firstButton, ref string shopName)
		{
			if (VillageSystem.Village is not VillageState village)
				return;
			List<Topic> open = Research.Open(village);
			if (open.Count == 0)
				return;
			if (firstButton) {
				Topic next = open[(open.FindIndex(t => t.Key == shown) + 1) % open.Count];
				shown = next.Key;
				Main.npcChatText = VillageSystem.Text("Research.Topic", next.Name, next.Effect, next.Days, next.Wood, next.Stone, next.Food);
				return;
			}
			Topic chosen = open.FirstOrDefault(t => t.Key == shown);
			if (chosen == null)
				return;
			bool isBegun = Research.Begin(village, chosen);
			Main.npcChatText = VillageSystem.Text(isBegun ? "Research.WillStudy" : "Research.CannotAfford", chosen.Name, chosen.Wood, chosen.Stone, chosen.Food);
			if (isBegun)
				shown = null;
		}
	}
}