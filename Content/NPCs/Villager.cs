using System;
using System.IO;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Content.NPCs
{
	/// <summary>Shared behaviour for everyone who lives in the village.</summary>
	public abstract partial class Villager : ModNPC
	{
		// Frame order is set by Tools/Make-Sprites.ps1.
		private const int AirborneFrame = 1;
		private const int FirstWalkFrame = 2;
		private const int WalkFrames = 6;
		private const int SitFrame = 8;
		private const int FrameCount = 12;

		private const int DialogueLines = 3;
		private const int StrayLimit = 30;
		private const int HealInterval = 60;
		private const float TravelSpeed = 1.4f;
		private const int JumpWhenStuckFor = 20;
		private const int GiveUpWalkingAfter = 900;

		// Vanilla passive AI states, held in NPC.ai[0].
		private const float Standing = 0f;
		private const float Walking = 1f;
		private const float Sitting = 5f;

		/// <summary>Links this NPC to its <see cref="VillagerRecord"/>. -1 for one spawned by other means, such as a cheat menu.</summary>
		public int VillagerId = -1;

		private Point? openedDoor;
		private int healTimer;

		// Set while walking somewhere on purpose: which way, and how long since getting any closer.
		private int travelDirection;
		private bool isChasing;
		private float closest;
		private int stuckTimer;

		public override void SetStaticDefaults()
		{
			Main.npcFrameCount[Type] = FrameCount;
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

		public override string GetChat() => VillageSystem.Text($"Dialogue.{Name}.{Main.rand.Next(DialogueLines)}");

		/// <summary>Where this villager's job needs them right now, or null to let them wander.</summary>
		protected virtual Rectangle? Workplace(VillageState village) => null;

		/// <summary>Where this villager spends the night: at their own bedside, unless their job says otherwise.</summary>
		protected virtual Rectangle NightPost(VillagerRecord record) => Bedside(record);

		/// <summary>Extra behaviour each tick. Not called on multiplayer clients.</summary>
		protected virtual void DoJob(VillageState village) { }

		public override bool PreAI()
		{
			if (swingTimer > 0)
				swingTimer--;

			VillageState village = VillageSystem.Village;
			VillagerRecord record = village?.Find(VillagerId);
			if (record == null || Main.netMode == NetmodeID.MultiplayerClient)
				return true;

			if (++healTimer >= HealInterval) {
				healTimer = 0;
				NPC.life = Math.Min(NPC.life + 1, NPC.lifeMax);
			}

			CloseDoorBehind();
			DoJob(village);

			// Go home at night and to work by day. Vanilla handles wandering and stopping to talk.
			Rectangle? destination = Main.dayTime ? Workplace(village) : NightPost(record);
			bool arrived = destination is not Rectangle place || IsInside(place);
			bool talking = IsTalking();
			if (talking)
				fightingDirection = 0;
			if (!talking && Fight(village)) {
				// Monsters come before work and sleep.
			}
			else if (arrived || talking)
				travelDirection = 0;
			else
				Travel(destination.Value, isHome: !Main.dayTime);

			// Once home at night, stay in.
			if (NPC.ai[0] == Walking && (Main.dayTime || !arrived))
				OpenDoorAhead();
			return true;
		}

		private void Travel(Rectangle destination, bool isHome)
		{
			MoveToward(destination.Center.X * 16, chasing: false);

			// Last resort for someone who cannot reach their own bed.
			if (isHome && stuckTimer > GiveUpWalkingAfter) {
				NPC.Bottom = new Vector2(destination.Center.X * 16 + 8, (destination.Bottom - 1) * 16);
				NPC.velocity = Vector2.Zero;
				NPC.netUpdate = true;
				travelDirection = 0;
			}
		}

		private void MoveToward(float target, bool chasing)
		{
			float distance = Math.Abs(target - NPC.Center.X);
			if (travelDirection == 0 || chasing != isChasing || distance < closest - 4) {
				closest = distance;
				stuckTimer = 0;
			}
			else {
				stuckTimer++;
			}

			isChasing = chasing;
			travelDirection = NPC.Center.X < target ? 1 : -1;
			NPC.ai[0] = Walking;
			NPC.ai[1] = 60f;
			NPC.direction = travelDirection;
		}

		private bool IsTalking()
		{
			foreach (Player player in Main.ActivePlayers) {
				if (player.talkNPC == NPC.whoAmI)
					return true;
			}
			return false;
		}

		/// <summary>Where this villager settles for the night. Housemates get separate spots so they do not stand in a pile.</summary>
		protected static Rectangle Bedside(VillagerRecord record)
		{
			Rectangle area = VillageSystem.HomeOf(record).Area;
			int offset = record.Home == 0 ? (record.Id % 4) * 4 - 6 : 0;
			return new Rectangle(area.Center.X + offset - 1, area.Y, 3, area.Height);
		}

		private bool IsInside(Rectangle tiles) =>
			NPC.Center.X > tiles.Left * 16 && NPC.Center.X < tiles.Right * 16
			&& NPC.Center.Y > tiles.Top * 16 && NPC.Center.Y < tiles.Bottom * 16;

		// Vanilla only opens doors for true town NPCs. This runs before its AI, which turns around at a closed door.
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
			if (openedDoor is not Point door || Math.Abs(NPC.Center.X / 16 - door.X) < 3)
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

			// Vanilla turns around at ledges and small obstacles. Someone with a place to be keeps going.
			if (travelDirection != 0) {
				NPC.direction = travelDirection;
				NPC.velocity.X = travelDirection * TravelSpeed;
				// A monster being knocked back is no reason to jump; a wall is.
				if (NPC.velocity.Y == 0 && stuckTimer > 0 && stuckTimer % JumpWhenStuckFor == 0 && (!isChasing || NPC.collideX))
					NPC.velocity.Y = -6.5f;
			}

			// Vanilla would have an unarmed villager run from danger. Ours hold their ground.
			if (fightingDirection != 0) {
				NPC.direction = fightingDirection;
				if (NPC.velocity.Y == 0)
					NPC.velocity.X = 0;
			}

			// Rescue anyone who was knocked far away, fell down a hole, or was walled in.
			int ground = village.Hall.GroundY;
			bool stray = x < village.Left - StrayLimit || x > village.Right + StrayLimit || y > ground + StrayLimit * 2
				|| Collision.SolidCollision(NPC.position + new Vector2(4, 4), NPC.width - 8, NPC.height - 16);
			if (stray && Main.netMode != NetmodeID.MultiplayerClient) {
				NPC.Bottom = new Vector2(village.Hall.Area.Center.X * 16 + 8, ground * 16);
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
			if (record == null)
				return;
			record.Alive = false;
			VillageSystem.Announce("Village.Death", record.Name, VillageSystem.ProfessionName(record.Profession));
		}

		public override void FindFrame(int frameHeight)
		{
			NPC.spriteDirection = NPC.direction;

			int frame = 0;
			if (swingTimer > 0) {
				frame = SwingFrame();
			}
			else if (NPC.velocity.Y != 0) {
				frame = AirborneFrame;
			}
			else if (NPC.velocity.X != 0) {
				NPC.frameCounter += Math.Abs(NPC.velocity.X);
				frame = FirstWalkFrame + (int)(NPC.frameCounter / 6) % WalkFrames;
			}
			else if (NPC.ai[0] == Sitting) {
				frame = SitFrame;
			}
			else {
				NPC.frameCounter = 0;
			}
			NPC.frame.Y = frame * frameHeight;
		}

		/// <summary>Stops walking so that work animations can be seen.</summary>
		protected void StandStill()
		{
			NPC.ai[0] = Standing;
			NPC.ai[1] = 30f;
			NPC.velocity.X = 0;
		}

		public override void SendExtraAI(BinaryWriter writer) => writer.Write(VillagerId);

		public override void ReceiveExtraAI(BinaryReader reader) => VillagerId = reader.ReadInt32();
	}
}
