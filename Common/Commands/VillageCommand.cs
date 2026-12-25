using System;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using HearthVale.Content.NPCs;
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
				caller.Reply(VillageSystem.HasNoLand ? VillageSystem.Text("Village.NoLand") : "This world has no village. Villages only appear in worlds created with Hearthvale enabled.");
				return;
			}

			int offset = village.Hall.Area.Center.X - Main.spawnTileX;
			caller.Reply($"Hall: {Math.Abs(offset)} tiles {(offset < 0 ? "left" : "right")} of spawn. Land: x={village.Left} to {village.Right}. Day {village.Day}.");
			caller.Reply($"Standing: {village.Standing} ({Reputation.RankName(Reputation.RankOf(village))})");
			caller.Reply("Stock: " + string.Join(", ", Enum.GetValues<Good>().Select(g => $"{village[g]} {g.ToString().ToLower()} (about +{Economy.DailyYield(village, g):0} a day)")));

			caller.Reply($"Ore brought home: {village.Ore}. Adventurers' gear: level {village.Gear + 1} of 5. Guards' gear: level {village.GuardGear + 1} of 5. Quarriers use: {Lang.GetItemNameValue(Outfitting.Pickaxe(village))}.");
			if (Outfitting.FirstNeed(village) is { Length: > 0 } need)
				caller.Reply($"To make next: {need}.");
			foreach (Quarry quarry in village.Quarries)
				caller.Reply($"Quarry at x={quarry.Mouth.X}: {quarry.Depth} deep{(quarry.Arrived ? ", down to the underworld" : quarry.Exhausted ? ", closed" : "")}.");
			if (village.Causeway is Causeway causeway)
				caller.Reply($"Underworld floor: x={causeway.Left} to {causeway.Right}, {(causeway.NextColumn(village) is int column ? $"being laid at x={column}" : "finished")}.");
			if (village.IsRecovering)
				caller.Reply($"Resting after {(village.Weary ? "a hard fight" : "a victory")}. Ready for another boss in {village.RestedOn - village.Day} day(s).");
			if (village.Quarries.Count == 0 && village.Villagers.Any(v => v.Profession == Profession.Quarrier))
				caller.Reply("No quarry yet: looking for open, level ground.");
			if (BossHunt.Ready(village) is { Count: > 0 } ready)
				caller.Reply($"Prepared to challenge: {string.Join(", ", ready.Select(b => b.Name))}.");

			string next = village.Site is Building site ? $"building the {site.Blueprint.Key} at x={site.Area.Center.X}"
				: village.NextPlan is not Blueprint plan ? "everything is built"
				: village.IsShortOfRoom ? $"no room found for the {plan.Key} yet"
				: $"saving {plan.Wood} wood and {plan.Stone} stone for the {plan.Key}";
			caller.Reply($"Buildings: {string.Join(", ", village.Buildings.Where(b => b.Complete).Select(b => b.Plan))}. Now: {next}.");

			foreach (string notice in Obstructions.Texts)
				caller.Reply(notice);

			foreach (VillagerRecord v in village.Villagers) {
				NPC npc = VillageSystem.FindNpc(v.Id);
				string status = !v.Alive ? "dead, replacement arrives at dawn"
					: npc == null ? "not in the world yet"
					: $"{(npc.ModNPC as Villager)?.Activity}, {npc.life}/{npc.lifeMax} health at x={(int)(npc.Center.X / 16)}, y={(int)(npc.Center.Y / 16)}";
				caller.Reply($"{v.Name} ({v.Profession}): {status}");
			}
		}
	}
}
