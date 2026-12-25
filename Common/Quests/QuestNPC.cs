using System.Linq;
using HearthVale.Common.Villages;
using HearthVale.Content.Items;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Quests
{
	/// <summary>Counts kills for errands and drops story relics while they are being sought.</summary>
	public class QuestNPC : GlobalNPC
	{
		private const int SealChance = 12;
		private const int KeystoneChance = 25;

		public override void OnKill(NPC npc)
		{
			VillageState village = VillageSystem.Village;
			// lastInteraction is 255 when no player had a hand in it.
			if (village == null || npc.lastInteraction == 255 || npc.friendly)
				return;

			village.Quests.CountKill(npc);

			Player player = Main.player[npc.lastInteraction];
			if (NPCID.Sets.Skeletons[npc.type] && village.Quests.IsSeeking("Seal"))
				TryDrop<BuildersSeal>(npc, player, SealChance);
			else if (player.ZoneDungeon && village.Quests.IsSeeking("Keystone"))
				TryDrop<FoundersKeystone>(npc, player, KeystoneChance);
		}

		private static void TryDrop<T>(NPC npc, Player player, int chance) where T : ModItem
		{
			if (Main.rand.NextBool(chance) && !player.inventory.Any(i => i.type == ModContent.ItemType<T>()))
				Item.NewItem(npc.GetSource_Loot(), npc.getRect(), ModContent.ItemType<T>());
		}
	}
}
