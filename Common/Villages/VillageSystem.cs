using HearthVale.Common.Talk;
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

		private const int DoorClearance = 4 * 16;

		/// <summary>True if this world was made with the mod but had no good place for a village.</summary>
		public static bool HasNoLand { get; private set; }

		// Whether the player has been told so.
		private bool toldNoLand;

		// Null until the first update, because the clock is not set yet while a world loads.
		private bool? wasDay;

		// The save runs on another thread, so it writes a copy made between updates.
		private TagCompound snapshot;
		private int mainThread;
		private int checkTimer;

		public override void ClearWorld()
		{
			Village = null;
			HasNoLand = toldNoLand = false;
			wasDay = null;
			snapshot = null;
			mainThread = 0;
			checkTimer = 0;
			Guests.Reset();
			Storehouse.Reset();
			Construction.Reset();
			Economy.Reset();
			BossHunt.Reset();
			Obstructions.Reset();
			Outfitting.Reset();
			Raids.Reset();
		}

		public override void SaveWorldData(TagCompound tag)
		{
			if (HasNoLand)
				tag["noLand"] = toldNoLand;
			if (Village != null)
				tag["village"] = snapshot != null && Environment.CurrentManagedThreadId != mainThread ? snapshot : Snapshot();
		}

		private static TagCompound Snapshot()
		{
			// Someone not in the world yet still has what they had at the last save.
			var stowed = new List<VillagerRecord>();
			foreach (VillagerRecord record in Village.Villagers) {
				if (FindNpc(record.Id)?.ModNPC is Villager villager) {
					record.Carried = villager.Stow();
					stowed.Add(record);
				}
			}
			TagCompound tag = Village.Save();
			foreach (VillagerRecord record in stowed)
				record.Carried = null;
			return tag;
		}

		public override void PreSaveAndQuit()
		{
			if (Village == null || Main.netMode == NetmodeID.MultiplayerClient)
				return;
			Storehouse.Update(Village, leaving: true);
			snapshot = Snapshot();
		}

		public override void LoadWorldData(TagCompound tag)
		{
			if (tag.ContainsKey("village"))
				Village = VillageState.Load(tag.GetCompound("village"));
			HasNoLand = tag.ContainsKey("noLand");
			toldNoLand = tag.GetBool("noLand");
		}

		public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
		{
			// Last, so no later step can grow or carve through the hall.
			tasks.Add(new PassLegacy("Hearthvale Village", (progress, _) => {
				progress.Message = Text("WorldGen.Founding");
				Village = VillageFounder.TryFound();
				HasNoLand = Village == null;
				if (Village == null)
					Mod.Logger.Warn("No suitable land for a village near spawn; this world will not have one.");
				else
					Mod.Logger.Info($"Village founded at x={Village.Hall.Area.Center.X}, y={Village.Hall.GroundY}.");
			}));
		}

		public override void PostUpdateWorld()
		{
			if (HasNoLand && !toldNoLand) {
				toldNoLand = true;
				Announce("Village.NoLand");
			}
			if (Village == null || Main.netMode == NetmodeID.MultiplayerClient)
				return;
			mainThread = Environment.CurrentManagedThreadId;
			if (Village.IsFromBeforeLooting) {
				Village.IsFromBeforeLooting = false;
				Treasure.NoteKnownChests(Village);
			}

			if (Main.dayTime && wasDay == false)
				StartDay();
			wasDay = Main.dayTime;

			if (Main.dayTime) {
				// Sleeping and sundials speed up time, and the village keeps pace.
				double rate = Math.Max(1, Main.dayRate);
				Economy.Work(Village, rate);
				Construction.Update(Village, rate);
			}

			Raids.Update(Village);
			Treasure.NoteOpenChests(Village);
			if (checkTimer-- <= 0) {
				checkTimer = 60;
				SpawnMissingVillagers();
				Storehouse.Update(Village);
				Outfitting.Update(Village);
				Village.Quests.Update(Village);
				BossHunt.Update(Village);
				Guests.Update(Village);
				Ages.Update(Village);
				foreach (Quarry quarry in Village.Quarries)
					quarry.Tend(Village);
				CloseDoors();
				snapshot = Snapshot();
			}
		}

		/// <summary>Shuts village doors that something has left open at night, or whatever came in would be followed by more.</summary>
		private static void CloseDoors()
		{
			if (Main.dayTime && !Main.eclipse && Main.invasionType == 0)
				return;
			static bool IsAnyoneNear(Vector2 door)
			{
				foreach (Player player in Main.ActivePlayers) {
					if (player.Distance(door) < DoorClearance)
						return true;
				}
				foreach (NPC npc in Main.ActiveNPCs) {
					if (npc.Distance(door) < DoorClearance)
						return true;
				}
				return false;
			}
			foreach (Building building in Village.Buildings) {
				foreach (Furnishing f in building.Blueprint.Furnishings) {
					if (f.Tile != TileID.ClosedDoor)
						continue;
					int x = building.Position.X + f.X, y = building.Position.Y + f.Y;
					Tile tile = Main.tile[x, y];
					if (!tile.HasTile || tile.TileType != TileID.OpenDoor || IsAnyoneNear(new Vector2(x * 16 + 8, y * 16)) || !WorldGen.CloseDoor(x, y))
						continue;
					NetMessage.SendData(MessageID.ToggleDoorState, -1, -1, null, 1, x, y, 1);
				}
			}
		}

		private static void StartDay()
		{
			Village.Day++;
			Economy.Eat(Village);
			Village.Quests.NewDay(Village);
			Wellbeing.NewDay(Village);
			Research.NewDay(Village);
			Raids.NewDay(Village);
			// Whatever kept a building from growing may be gone by now.
			foreach (Building building in Village.Buildings)
				building.CannotGrow = false;
			VillageProtection.ForgetMissing(Village);
			foreach (Quarry quarry in Village.Quarries)
				quarry.Reconsider(Village);

			// A newcomer takes the post of anyone who died.
			foreach (VillagerRecord record in Village.Villagers) {
				if (!record.Alive) {
					record.Name = VillagerNames.PickUnused(Village.Villagers);
					record.Alive = true;
					record.Talk.Clear();
					// Whatever the last one had learned died with them.
					(record.Practice, record.Mood) = (0, Wellbeing.UsualMood);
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
				var villager = (Villager)npc.ModNPC;
				villager.VillagerId = record.Id;
				if (record.Carried is Cargo cargo) {
					record.Carried = null;
					villager.Resume(Village, cargo);
				}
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
			Conversation.Note(Text(key, args));
			if (Main.netMode == NetmodeID.Server)
				ChatHelper.BroadcastChatMessage(NetworkText.FromKey("Mods.HearthVale." + key, args), AnnouncementColor);
			else
				Main.NewText(Text(key, args), AnnouncementColor);
		}
	}
}
