using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Villages;
using HearthVale.Content.Items;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Quests
{
	/// <summary>
	/// Something the village asks of the player. Exactly one of <see cref="Wants"/>, <see cref="Foe"/> or
	/// <see cref="Achieved"/> says how it is completed. Its wording lives in the localization file under Quests.Key.
	/// </summary>
	public class Quest
	{
		public string Key { get; init; }
		public int Required { get; init; } = 1;
		public int Deniers { get; init; }
		public int Standing { get; init; }

		/// <summary>Items to hand over.</summary>
		public Func<Item, bool> Wants { get; init; }

		/// <summary>Enemies to defeat.</summary>
		public Func<NPC, bool> Foe { get; init; }

		/// <summary>A state the world must reach.</summary>
		public Func<VillageState, bool> Achieved { get; init; }

		public static readonly IReadOnlyList<Quest> Story = new Quest[] {
			new() { Key = "FirstRoof", Deniers = 10, Standing = 10, Achieved = v => v.Buildings.Count(b => b.Complete) >= 2 },
			new() { Key = "Seal", Deniers = 20, Standing = 10, Wants = i => i.type == ModContent.ItemType<BuildersSeal>() },
			new() { Key = "OldKeeper", Deniers = 30, Standing = 15, Achieved = _ => NPC.downedBoss3 },
			new() { Key = "Keystone", Deniers = 40, Standing = 15, Wants = i => i.type == ModContent.ItemType<FoundersKeystone>() },
			new() { Key = "DeepFire", Deniers = 60, Standing = 20, Achieved = _ => Main.hardMode }
		};

		public static readonly IReadOnlyList<Quest> Errands = new Quest[] {
			new() { Key = "Gel", Required = 20, Deniers = 6, Standing = 3, Wants = i => i.type == ItemID.Gel },
			new() { Key = "Mushrooms", Required = 5, Deniers = 5, Standing = 3, Wants = i => i.type == ItemID.Mushroom },
			new() { Key = "Daybloom", Required = 5, Deniers = 6, Standing = 3, Wants = i => i.type == ItemID.Daybloom },
			new() { Key = "Cobwebs", Required = 30, Deniers = 7, Standing = 3, Wants = i => i.type == ItemID.Cobweb },
			new() { Key = "Iron", Required = 6, Deniers = 12, Standing = 4, Wants = i => i.type is ItemID.IronBar or ItemID.LeadBar },
			new() { Key = "Slimes", Required = 10, Deniers = 7, Standing = 3, Foe = n => n.aiStyle == NPCAIStyleID.Slime },
			new() { Key = "Zombies", Required = 8, Deniers = 9, Standing = 4, Foe = n => NPCID.Sets.Zombies[n.type] },
			new() { Key = "DemonEyes", Required = 6, Deniers = 9, Standing = 4, Foe = n => NPCID.Sets.DemonEyes[n.type] },
			new() { Key = "Skeletons", Required = 8, Deniers = 12, Standing = 4, Foe = n => NPCID.Sets.Skeletons[n.type] }
		};

		public string Title => VillageSystem.Text($"Quests.{Key}.Title");
		public string Offer => VillageSystem.Text($"Quests.{Key}.Offer", Required);
		public string Thanks => VillageSystem.Text($"Quests.{Key}.Thanks");

		/// <summary>How far along the player is, out of <see cref="Required"/>.</summary>
		public int Progress(VillageState village, Player player, int kills)
		{
			int count = Wants != null ? player.inventory.Take(Main.InventorySlotsTotal).Where(i => !i.IsAir && Wants(i)).Sum(i => i.stack)
				: Foe != null ? kills
				: Achieved(village) ? Required : 0;
			return Math.Min(count, Required);
		}

		public void Collect(Player player)
		{
			if (Wants == null)
				return;
			int left = Required;
			foreach (Item item in player.inventory.Take(Main.InventorySlotsTotal)) {
				if (left == 0)
					break;
				if (item.IsAir || !Wants(item))
					continue;
				int taken = Math.Min(left, item.stack);
				left -= taken;
				item.stack -= taken;
				if (item.stack <= 0)
					item.TurnToAir();
			}
		}
	}
}
