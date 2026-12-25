using System.Collections.Generic;
using System.Linq;
using Terraria.ID;

namespace HearthVale.Common.Villages
{
	/// <summary>Ores and gems that villagers know how to mine, and what each one yields.</summary>
	public static class Ores
	{
		private static readonly Dictionary<int, int> Items = new() {
			[TileID.Copper] = ItemID.CopperOre, [TileID.Tin] = ItemID.TinOre, [TileID.Iron] = ItemID.IronOre, [TileID.Lead] = ItemID.LeadOre,
			[TileID.Silver] = ItemID.SilverOre, [TileID.Tungsten] = ItemID.TungstenOre, [TileID.Gold] = ItemID.GoldOre, [TileID.Platinum] = ItemID.PlatinumOre,
			[TileID.Amethyst] = ItemID.Amethyst, [TileID.Topaz] = ItemID.Topaz, [TileID.Sapphire] = ItemID.Sapphire,
			[TileID.Emerald] = ItemID.Emerald, [TileID.Ruby] = ItemID.Ruby, [TileID.Diamond] = ItemID.Diamond,
			[TileID.Demonite] = ItemID.DemoniteOre, [TileID.Crimtane] = ItemID.CrimtaneOre, [TileID.Hellstone] = ItemID.Hellstone, [TileID.Meteorite] = ItemID.Meteorite,
			[TileID.Cobalt] = ItemID.CobaltOre, [TileID.Palladium] = ItemID.PalladiumOre, [TileID.Mythril] = ItemID.MythrilOre,
			[TileID.Orichalcum] = ItemID.OrichalcumOre, [TileID.Adamantite] = ItemID.AdamantiteOre, [TileID.Titanium] = ItemID.TitaniumOre
		};

		/// <summary>The item a block yields, or 0 if it is not an ore.</summary>
		public static int ItemFor(int tile) => Items.GetValueOrDefault(tile);

		public static int TileFor(int item) => Items.First(p => p.Value == item).Key;

		public static bool IsOre(int item) => Items.ContainsValue(item);
	}
}
