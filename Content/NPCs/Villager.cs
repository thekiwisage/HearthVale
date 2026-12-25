using System.IO;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Content.NPCs
{
	/// <summary>Shared behaviour for everyone who lives in the village.</summary>
	public abstract class Villager : ModNPC
	{
		private const int WalkFrames = 6;
		private const int DialogueLines = 3;
		private const int StrayLimit = 30;

		/// <summary>Links this NPC to its <see cref="VillagerRecord"/>. -1 for one spawned by other means, such as a cheat menu.</summary>
		public int VillagerId = -1;

		private Point? openedDoor;

		public override void SetStaticDefaults()
		{
			Main.npcFrameCount[Type] = 2 + WalkFrames; // Standing, airborne, then walking.
			// Behaves like a town NPC, but takes no part in vanilla housing or happiness.
			NPCID.Sets.ActsLikeTownNPC[Type] = true;
			NPCID.Sets.NoTownNPCHappiness[Type] = true;
		}

		public override void SetDefaults()
		{
			NPC.friendly = true;
			NPC.width = 18;
			NPC.height = 40;
			NPC.aiStyle = NPCAIStyleID.Passive;
			NPC.damage = 10;
			NPC.defense = 15;
			NPC.lifeMax = 250;
			NPC.HitSound = SoundID.NPCHit1;
			NPC.DeathSound = SoundID.NPCDeath1;
			NPC.knockBackResist = 0.5f;
		}

		// Villagers stay in the world however far away the player is.
		public override bool CheckActive() => false;

		public override bool CanChat() => true;

		public override string GetChat() =>
			Mod.GetLocalization($"Dialogue.{Name}.{Main.rand.Next(DialogueLines)}").Value;

		private bool IsInHall(VillageState village) =>
			NPC.Center.X > (village.Hall.Left + 2) * 16 && NPC.Center.X < (village.Hall.Right - 2) * 16
			&& NPC.Center.Y > village.Hall.Top * 16 && NPC.Center.Y < village.Hall.Bottom * 16;

		// Vanilla only opens doors for true town NPCs. This runs before its AI, which turns around at a closed door.
		public override bool PreAI()
		{
			VillageState village = VillageSystem.Village;
			if (village == null || VillagerId < 0 || Main.netMode == NetmodeID.MultiplayerClient)
				return true;

			CloseDoorBehind();

			bool inHall = IsInHall(village);
			if (!Main.dayTime && !inHall) {
				// Head home for the night.
				NPC.ai[0] = 1f;
				NPC.ai[1] = 60f;
				NPC.direction = NPC.Center.X < village.Hall.Center.X * 16 ? 1 : -1;
			}

			// Once home at night, stay in.
			if (NPC.ai[0] == 1f && (Main.dayTime || !inHall))
				OpenDoorAhead();
			return true;
		}

		private void OpenDoorAhead()
		{
			if (openedDoor != null || NPC.velocity.Y != 0)
				return;

			int feet = (int)((NPC.Bottom.Y - 8) / 16);
			float front = NPC.direction == 1 ? NPC.Right.X : NPC.Left.X;
			int x = (int)((front + NPC.direction * 14) / 16);
			if (!WorldGen.InWorld(x, feet, 10) || !Main.tile[x, feet].HasTile || Main.tile[x, feet].TileType != TileID.ClosedDoor)
				return;

			// Prefer to push the door open, and pull it if something is in the way.
			foreach (int swing in new[] { NPC.direction, -NPC.direction }) {
				if (WorldGen.OpenDoor(x, feet, swing)) {
					NetMessage.SendData(MessageID.ToggleDoorState, -1, -1, null, 0, x, feet, swing);
					openedDoor = new Point(x, feet);
					return;
				}
			}
		}

		private void CloseDoorBehind()
		{
			if (openedDoor is not Point door || System.Math.Abs(NPC.Center.X / 16 - door.X) < 3)
				return;

			Tile tile = Main.tile[door.X, door.Y];
			if (!tile.HasTile || tile.TileType != TileID.OpenDoor) {
				openedDoor = null; // Someone else shut it, or it is gone.
			}
			else if (WorldGen.CloseDoor(door.X, door.Y)) {
				NetMessage.SendData(MessageID.ToggleDoorState, -1, -1, null, 1, door.X, door.Y, 1);
				openedDoor = null;
			}
		}

		public override void PostAI()
		{
			VillageState village = VillageSystem.Village;
			if (village == null || VillagerId < 0)
				return;

			int x = (int)(NPC.Center.X / 16f);
			int y = (int)(NPC.Center.Y / 16f);

			// Turn back at the edge of the village's land.
			if (x < village.Left)
				Face(1);
			else if (x > village.Right)
				Face(-1);

			// Rescue anyone who was knocked far away or fell down a hole.
			bool stray = x < village.Left - StrayLimit || x > village.Right + StrayLimit || y > village.GroundY + StrayLimit * 2;
			if (stray && Main.netMode != NetmodeID.MultiplayerClient) {
				NPC.Bottom = new Vector2(village.Hall.Center.X * 16 + 8, village.GroundY * 16);
				NPC.velocity = Vector2.Zero;
				NPC.netUpdate = true;
			}
		}

		private void Face(int direction)
		{
			NPC.direction = direction;
			if (NPC.velocity.X * direction < 0)
				NPC.velocity.X = -NPC.velocity.X;
		}

		public override void OnKill()
		{
			VillagerRecord record = VillageSystem.Village?.Find(VillagerId);
			if (record != null)
				record.Alive = false;
		}

		public override void FindFrame(int frameHeight)
		{
			NPC.spriteDirection = NPC.direction;

			int frame = 0;
			if (NPC.velocity.Y != 0) {
				frame = 1;
			}
			else if (NPC.velocity.X != 0) {
				NPC.frameCounter += System.Math.Abs(NPC.velocity.X);
				frame = 2 + (int)(NPC.frameCounter / 6) % WalkFrames;
			}
			else {
				NPC.frameCounter = 0;
			}
			NPC.frame.Y = frame * frameHeight;
		}

		public override void SendExtraAI(BinaryWriter writer) => writer.Write(VillagerId);

		public override void ReceiveExtraAI(BinaryReader reader) => VillagerId = reader.ReadInt32();
	}

	public class Reeve : Villager { }

	public class Mason : Villager { }

	public class Farmer : Villager { }
}
