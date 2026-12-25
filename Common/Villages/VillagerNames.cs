using System.Collections.Generic;
using System.Linq;
using Terraria;

namespace HearthVale.Common.Villages
{
	public static class VillagerNames
	{
		private static readonly string[] Names = {
			"Osbern", "Rainald", "Turold", "Hamon", "Guiscard", "Drogo", "Ansel", "Odo", "Serlo", "Wace",
			"Hawise", "Emma", "Adela", "Sibylla", "Maude", "Gunnora", "Rohese", "Avice", "Judith", "Aubrey",
			"Fulk", "Ivo", "Hugh", "Estrild", "Muriel", "Rogier", "Basilia", "Tancred"
		};

		/// <summary>Picks a name nobody in the village is using, unless every name is taken.</summary>
		public static string PickUnused(IEnumerable<VillagerRecord> villagers)
		{
			string[] free = Names.Except(villagers.Select(v => v.Name)).ToArray();
			return Main.rand.Next(free.Length > 0 ? free : Names);
		}
	}
}
