using System;
using System.Collections.Generic;
using HearthVale.Common.Quests;
using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.DataStructures;
using Terraria.GameContent.Generation;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.WorldBuilding;

namespace HearthVale.Common.Villages
{
	/// <summary>Owns the world's village: founds it, saves it, and runs its day.</summary>
	public class VillageSystem : ModSystem
	{
		private static readonly Color AnnouncementColor = new(242, 201, 76);

		/// <summary>Null when this world has no village, such as one made before the mod was installed.</summary>
		public static VillageState Village { get; private set; }

		private bool wasDay;
		private int checkTimer;

		public override void ClearWorld()
		{
			Village = null;
			wasDay = true;
			checkTimer = 0;
			Construction.Reset();
			Economy.Reset();
			BossHunt.Reset();
			Obstructions.Reset();
			Outfitting.Reset();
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
			wasDay = Main.dayTime;
		}

		public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
		{
			// Last, so no later step can grow or carve through the hall.
			tasks.Add(new PassLegacy("Hearthvale Village", (progress, _) => {
				progress.Message = Text("WorldGen.Founding");
				Village = VillageFounder.TryFound();
				if (Village == null)
					Mod.Logger.Warn("No suitable land for a village near spawn; this world will not have one.");
				else
					Mod.Logger.Info($"Village founded at x={Village.Hall.Area.Center.X}, y={Village.Hall.GroundY}.");
			}));
		}

		public override void PostUpdateWorld()
		{
			if (Village == null || Main.netMode == NetmodeID.MultiplayerClient)
				return;

			if (Main.dayTime && !wasDay)
				StartDay();
			wasDay = Main.dayTime;

			if (Main.dayTime) {
				// Sleeping and sundials speed up time, and the village keeps pace.
				double rate = Math.Max(1, Main.dayRate);
				Economy.Work(Village, rate);
				Construction.Update(Village, rate);
			}

			Treasure.NoteOpenChests(Village);
			if (checkTimer-- <= 0) {
				checkTimer = 60;
				SpawnMissingVillagers();
				Storehouse.Update(Village);
				Outfitting.Update(Village);
				Village.Quests.Update(Village);
				BossHunt.Update(Village);
			}
		}

		private static void StartDay()
		{
			Village.Day++;
			Economy.Eat(Village);
			Village.Quests.NewDay();
			// Whatever kept a building from growing may be gone by now.
			foreach (Building building in Village.Buildings)
				building.CannotGrow = false;

			// A newcomer takes the post of anyone who died.
			foreach (VillagerRecord record in Village.Villagers) {
				if (!record.Alive) {
					record.Name = VillagerNames.PickUnused(Village.Villagers);
					record.Alive = true;
					Announce("Village.Replacement", record.Name, ProfessionName(record.Profession));
				}
			}
		}

		/// <summary>NPCs are not saved. They are recreated from the village's records whenever one is missing.</summary>
		public static void SpawnMissingVillagers()
		{
			foreach (VillagerRecord record in Village.Villagers) {
				if (!record.Alive || FindNpc(record.Id) != null)
					continue;

				Building home = HomeOf(record);
				int type = ModContent.Find<ModNPC>("HearthVale", record.Profession.ToString()).Type;
				int x = (home.Area.Center.X + record.Id % 3 - 1) * 16 + 8;
				int index = NPC.NewNPC(new EntitySource_WorldEvent(), x, home.GroundY * 16, type);
				if (index >= Main.maxNPCs)
					return;

				NPC npc = Main.npc[index];
				npc.GivenName = record.Name;
				((Villager)npc.ModNPC).VillagerId = record.Id;
				npc.netUpdate = true;
			}
		}

		public static Building HomeOf(VillagerRecord record) =>
			record.Home < Village.Buildings.Count ? Village.Buildings[record.Home] : Village.Hall;

		public static NPC FindNpc(int villagerId)
		{
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.ModNPC is Villager villager && villager.VillagerId == villagerId)
					return npc;
			}
			return null;
		}

		public static string Text(string key, params object[] args) => Language.GetTextValue("Mods.HearthVale." + key, args);

		public static string BuildingName(string plan) => Text($"Buildings.{plan}");

		public static string ProfessionName(Profession profession) => Text($"NPCs.{profession}.DisplayName");

		public static void Announce(string key, params object[] args)
		{
			if (Main.netMode == NetmodeID.Server)
				ChatHelper.BroadcastChatMessage(NetworkText.FromKey("Mods.HearthVale." + key, args), AnnouncementColor);
			else
				Main.NewText(Text(key, args), AnnouncementColor);
		}
	}
}
