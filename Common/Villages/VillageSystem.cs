using System.Collections.Generic;
using HearthVale.Content.NPCs;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Generation;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.WorldBuilding;

namespace HearthVale.Common.Villages
{
	/// <summary>Owns the world's village: founds it, saves it, and keeps its villagers present.</summary>
	public class VillageSystem : ModSystem
	{
		/// <summary>Null when this world has no village, such as one made before the mod was installed.</summary>
		public static VillageState Village { get; private set; }

		private bool wasDay;
		private int checkTimer;

		public override void ClearWorld()
		{
			Village = null;
			wasDay = true;
			checkTimer = 0;
		}

		public override void SaveWorldData(TagCompound tag)
		{
			if (Village != null)
				tag["village"] = Village.Save();
		}

		public override void LoadWorldData(TagCompound tag)
		{
			if (tag.ContainsKey("village"))
				Village = VillageState.Load(tag.GetCompound("village"));
		}

		public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
		{
			// Last, so no later step can grow or carve through the hall.
			tasks.Add(new PassLegacy("Hearthvale Village", (progress, _) => {
				progress.Message = Mod.GetLocalization("WorldGen.Founding").Value;
				Village = VillageFounder.TryFound();
				if (Village == null)
					Mod.Logger.Warn("No suitable land for a village near spawn; this world will not have one.");
				else
					Mod.Logger.Info($"Village founded at x={Village.Hall.Center.X}, y={Village.GroundY}.");
			}));
		}

		public override void PostUpdateWorld()
		{
			if (Village == null || Main.netMode == NetmodeID.MultiplayerClient)
				return;

			if (Main.dayTime && !wasDay)
				WelcomeReplacements();
			wasDay = Main.dayTime;

			if (checkTimer-- <= 0) {
				checkTimer = 60;
				SpawnMissingVillagers();
			}
		}

		/// <summary>At dawn, a newcomer takes the post of anyone who died.</summary>
		private static void WelcomeReplacements()
		{
			foreach (VillagerRecord record in Village.Villagers) {
				if (!record.Alive) {
					record.Name = VillagerNames.PickUnused(Village.Villagers);
					record.Alive = true;
				}
			}
		}

		/// <summary>NPCs are not saved. They are recreated from the village's records whenever one is missing.</summary>
		public static void SpawnMissingVillagers()
		{
			foreach (VillagerRecord record in Village.Villagers) {
				if (!record.Alive || FindNpc(record.Id) != null)
					continue;

				int type = record.Profession switch {
					Profession.Reeve => ModContent.NPCType<Reeve>(),
					Profession.Mason => ModContent.NPCType<Mason>(),
					_ => ModContent.NPCType<Farmer>()
				};
				int x = (Village.Hall.Center.X + (record.Id - 1) * 3) * 16 + 8;
				int index = NPC.NewNPC(new EntitySource_WorldEvent(), x, Village.GroundY * 16, type);
				if (index >= Main.maxNPCs)
					return;

				NPC npc = Main.npc[index];
				npc.GivenName = record.Name;
				((Villager)npc.ModNPC).VillagerId = record.Id;
				npc.netUpdate = true;
			}
		}

		public static NPC FindNpc(int villagerId)
		{
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.ModNPC is Villager villager && villager.VillagerId == villagerId)
					return npc;
			}
			return null;
		}
	}
}
