using System.Linq;
using HearthVale.Common.Villages;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Commands
{
	/// <summary>Reports the village's state. Works in chat and in a server console.</summary>
	public class VillageCommand : ModCommand
	{
		public override CommandType Type => CommandType.World | CommandType.Console;
		public override string Command => "village";
		public override string Usage => "/village";
		public override string Description => "Shows where the Hearthvale village is and how its people are doing";

		public override void Action(CommandCaller caller, string input, string[] args)
		{
			VillageState village = VillageSystem.Village;
			if (village == null) {
				caller.Reply("This world has no village. Villages only appear in worlds created with Hearthvale enabled.");
				return;
			}

			int offset = village.Hall.Center.X - Main.spawnTileX;
			caller.Reply($"Hall: {System.Math.Abs(offset)} tiles {(offset < 0 ? "left" : "right")} of spawn (x={village.Hall.Center.X}, y={village.GroundY})");
			caller.Reply($"Land: x={village.Left} to {village.Right}");

			int missing = Blueprint.Hall.Furnishings.Count(f => {
				Tile tile = Main.tile[village.Hall.X + f.X, village.Hall.Y + f.Y];
				bool openDoor = f.Tile == TileID.ClosedDoor && tile.TileType == TileID.OpenDoor;
				return !tile.HasTile || tile.TileType != f.Tile && !openDoor;
			});
			caller.Reply($"Hall furnishings: {Blueprint.Hall.Furnishings.Count - missing} of {Blueprint.Hall.Furnishings.Count} in place");

			foreach (VillagerRecord v in village.Villagers) {
				NPC npc = VillageSystem.FindNpc(v.Id);
				string status = !v.Alive ? "dead, replacement arrives at dawn"
					: npc == null ? "not in the world yet"
					: $"{npc.life}/{npc.lifeMax} health at x={(int)(npc.Center.X / 16)}, y={(int)(npc.Center.Y / 16)}";
				caller.Reply($"{v.Name} ({v.Profession}): {status}");
			}
		}

	}
}
