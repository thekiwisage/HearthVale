using Terraria;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>A lived-in village draws fewer monsters than the wilds, though not so few that the guards have nothing to do.</summary>
	public class VillagePeace : GlobalNPC
	{
		private const int LeastPeople = 4;

		public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
		{
			if (VillageSystem.Village is not VillageState village || village.Population < LeastPeople || !village.IsOnLand(player))
				return;
			if (Main.bloodMoon || Main.eclipse || Main.invasionType > 0 || Main.pumpkinMoon || Main.snowMoon || Main.slimeRain)
				return;
			spawnRate *= 2;
			maxSpawns = System.Math.Max(1, maxSpawns * 3 / 5);
		}
	}
}