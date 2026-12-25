using System;
using System.Collections.Generic;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Content.NPCs
{
	// Keeping hold of what someone carries when the world is saved, and letting go of it when they die.
	public abstract partial class Villager
	{
		private static readonly int[] GoodItems = { ItemID.Wood, ItemID.StoneBlock, ItemID.Apple };

		/// <summary>A copy of everything they are carrying.</summary>
		public virtual Cargo Stow() => new() { Goods = (int[])carried.Clone(), Pack = new Dictionary<int, int>(pack) };

		/// <summary>Picks up where they left off before the world was closed, by taking it all to the storehouse.</summary>
		public virtual void Resume(VillageState village, Cargo cargo)
		{
			for (int i = 0; i < carried.Length; i++)
				carried[i] += cargo.Goods[i];
			foreach ((int type, int count) in cargo.Pack)
				Carry(type, count);
			DropEverythingOff();
		}

		/// <summary>Drops everything where they stand.</summary>
		protected virtual void DropLoad()
		{
			for (int i = 0; i < carried.Length; i++) {
				PutDown(GoodItems[i], carried[i] / Economy.UnitsPerItem((Good)i), NPC.Hitbox);
				carried[i] = 0;
			}
			foreach ((int type, int count) in pack)
				PutDown(type, count, NPC.Hitbox);
			pack.Clear();
		}

		/// <param name="leaveThere">Keeps the villagers from picking it up again.</param>
		protected void PutDown(int type, int count, Rectangle where, bool leaveThere = false)
		{
			int most = Math.Max(1, ContentSamples.ItemsByType[type].maxStack);
			while (count > 0) {
				int stack = Math.Min(count, most);
				count -= stack;
				int index = Item.NewItem(NPC.GetSource_FromThis(), where, type, stack);
				if (leaveThere && index < Main.maxItems && Main.item[index].TryGetGlobalItem(out Belongings belongings))
					belongings.IsLeftAlone = true;
			}
		}
	}
}