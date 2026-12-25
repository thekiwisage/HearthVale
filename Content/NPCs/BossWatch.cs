using HearthVale.Common.Quests;
using Terraria;
using Terraria.ModLoader;

namespace HearthVale.Content.NPCs
{
	/// <summary>Lets the village know when a boss it challenged has been killed.</summary>
	public class BossWatch : GlobalNPC
	{
		public override void OnKill(NPC npc) => BossHunt.OnKilled(npc);
	}
}
