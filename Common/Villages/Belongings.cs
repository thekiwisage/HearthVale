using System.Collections.Generic;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>Marks things on the ground that villagers must not pick up, such as whatever the player has dropped.</summary>
	public class Belongings : GlobalItem
	{
		public bool IsLeftAlone;

		public override bool InstancePerEntity => true;

		public override void OnSpawn(Item item, IEntitySource source)
		{
			if (source is EntitySource_Death { Entity: Player })
				IsLeftAlone = true;
		}

		public override void Load() => On_Player.DropSelectedItem_int_refItem += MarkThrown;

		// The game does not announce these, so look for what is on the ground that was not there before.
		private static void MarkThrown(On_Player.orig_DropSelectedItem_int_refItem orig, Player self, int slot, ref Item thrown)
		{
			var before = new HashSet<Item>(ReferenceEqualityComparer.Instance);
			foreach (Item item in Main.ActiveItems)
				before.Add(item);
			orig(self, slot, ref thrown);
			foreach (Item item in Main.ActiveItems) {
				if (!before.Contains(item) && item.TryGetGlobalItem(out Belongings mark))
					mark.IsLeftAlone = true;
			}
		}

		public override bool OnPickup(Item item, Player player)
		{
			IsLeftAlone = false;
			return true;
		}

		public static bool IsFree(Item item) => !item.questItem && !(item.TryGetGlobalItem(out Belongings b) && b.IsLeftAlone);
	}
}