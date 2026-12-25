using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria.ModLoader.IO;

namespace HearthVale.Common.Villages
{
	public enum Profession
	{
		Reeve,
		Mason,
		Farmer
	}

	/// <summary>One villager's place in the village. Outlives the NPC that represents them in the world.</summary>
	public class VillagerRecord
	{
		public int Id;
		public string Name;
		public Profession Profession;
		public bool Alive = true;

		public TagCompound Save() => new() {
			["id"] = Id,
			["name"] = Name,
			["profession"] = Profession.ToString(),
			["alive"] = Alive
		};

		public static VillagerRecord Load(TagCompound tag) => new() {
			Id = tag.GetInt("id"),
			Name = tag.GetString("name"),
			Profession = System.Enum.TryParse(tag.GetString("profession"), out Profession p) ? p : Profession.Farmer,
			Alive = tag.GetBool("alive")
		};
	}

	/// <summary>
	/// Everything the village needs to remember. It holds data only, so it can be saved,
	/// and later sent to other players, without touching NPCs or tiles.
	/// All coordinates are in tiles.
	/// </summary>
	public class VillageState
	{
		private const int SaveVersion = 1;

		/// <summary>First and last columns of the land the village claims.</summary>
		public int Left;
		public int Right;

		/// <summary>The hall's bounding box. Its bottom row is the floor, level with the ground.</summary>
		public Rectangle Hall;

		public List<VillagerRecord> Villagers = new();

		public int GroundY => Hall.Bottom - 1;

		public VillagerRecord Find(int id) => Villagers.FirstOrDefault(v => v.Id == id);

		public TagCompound Save() => new() {
			["version"] = SaveVersion,
			["left"] = Left,
			["right"] = Right,
			["hallX"] = Hall.X,
			["hallY"] = Hall.Y,
			["hallWidth"] = Hall.Width,
			["hallHeight"] = Hall.Height,
			["villagers"] = Villagers.Select(v => v.Save()).ToList()
		};

		public static VillageState Load(TagCompound tag) => new() {
			Left = tag.GetInt("left"),
			Right = tag.GetInt("right"),
			Hall = new Rectangle(tag.GetInt("hallX"), tag.GetInt("hallY"), tag.GetInt("hallWidth"), tag.GetInt("hallHeight")),
			Villagers = tag.GetList<TagCompound>("villagers").Select(VillagerRecord.Load).ToList()
		};
	}
}
