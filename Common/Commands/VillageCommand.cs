using System;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using Terraria;
using Terraria.ModLoader;

namespace HearthVale.Common.Commands
{
	/// <summary>Reports the village's state. Works in chat and in a server console.</summary>
	public class VillageCommand : ModCommand
	{
		public override CommandType Type => CommandType.World | CommandType.Console;
		public override string Command => "village";
		public override string Usage => "/village";
		public override string Description => "Shows where the Hearthvale village is and how its people are doing";

		public override void Action(CommandCaller caller, string input, string[] args)
		{
			VillageState village = VillageSystem.Village;
			if (village == null) {
				caller.Reply("This world has no village. Villages only appear in worlds created with Hearthvale enabled.");
				return;
			}

			int offset = village.Hall.Area.Center.X - Main.spawnTileX;
			caller.Reply($"Hall: {Math.Abs(offset)} tiles {(offset < 0 ? "left" : "right")} of spawn. Land: x={village.Left} to {village.Right}. Day {village.Day}.");
			caller.Reply($"Standing: {village.Standing} ({Reputation.RankName(Reputation.RankOf(village))})");
			caller.Reply("Stock: " + string.Join(", ", Enum.GetValues<Good>().Select(g => $"{village[g]} {g.ToString().ToLower()} (+{Economy.DailyYield(village, g):0} a day)")));

			string next = village.Site is Building site ? $"building the {site.Plan} at x={site.Area.Center.X}"
				: village.NextPlan is not Blueprint plan ? "everything is built"
				: village.NoRoom ? $"no room found for the {plan.Key} yet"
				: $"saving {plan.Wood} wood and {plan.Stone} stone for the {plan.Key}";
			caller.Reply($"Buildings: {string.Join(", ", village.Buildings.Where(b => b.Complete).Select(b => b.Plan))}. Now: {next}.");

			foreach (VillagerRecord v in village.Villagers) {
				NPC npc = VillageSystem.FindNpc(v.Id);
				string status = !v.Alive ? "dead, replacement arrives at dawn"
					: npc == null ? "not in the world yet"
					: $"{npc.life}/{npc.lifeMax} health at x={(int)(npc.Center.X / 16)}, y={(int)(npc.Center.Y / 16)}";
				caller.Reply($"{v.Name} ({v.Profession}): {status}");
			}
		}
	}
}
