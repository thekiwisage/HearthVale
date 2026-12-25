using System;
using System.Linq;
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
		private const int ClimbAfter = 90;
		private const int ComplainAfter = 200;
		private const int BackUpEvery = 240;
		private const int BackUpTime = 100;
		private const int LeaveTime = 900;
		private const int ClearOfTrouble = 12 * 16;

		// Vanilla passive AI states, held in NPC.ai[0].
		private const float Standing = 0f;
		private const float Walking = 1f;
		private const float Sitting = 5f;

		/// <summary>Links this NPC to its <see cref="VillagerRecord"/>. -1 for one spawned by other means, such as a cheat menu.</summary>
		public int VillagerId = -1;

		private Point? openedDoor;
		private int healTimer;
		private bool isPaused;

		/// <summary>Set to hold still partway along a course.</summary>
		protected bool IsHalted;

		// Set while walking somewhere on purpose: which way, and how long since getting any closer.
		private int travelDirection;
		private bool isChasing;
		private float lastTarget;
		private float closest;
		private int stuckTimer;
		// Where someone on a roof is heading to get off it.
		private float? offRoof;

		// Set while backing out of somewhere there is no way through.
		private int backingOut;
		private int backDirection;
		private bool isLeaving;
		private float leftFrom;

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

		public override string GetChat()
		{
			string line = VillageSystem.Text($"Dialogue.{Name}.{Main.rand.Next(DialogueLines)}");
			if (VillagerId < 0)
				return line;
			string state = VillageSystem.Village is VillageState village && village.Find(VillagerId) is VillagerRecord record ? $"\n{Wellbeing.Describe(village, record)}" : "";
			return $"{line}\n\n{DescribeActivity()}{state}";
		}

		/// <summary>Where this villager spends the night: at their own bedside, unless their job says otherwise.</summary>
		protected virtual Rectangle NightPost(VillagerRecord record) => Bedside(record);

		/// <summary>Goes out to meet raiders instead of staying indoors.</summary>
		protected virtual bool Defends => false;

		/// <summary>Stays up at night instead of sleeping.</summary>
		protected virtual bool KeepsWatch => false;

		protected virtual float WalkSpeed => IsFollowing ? 4.5f : TravelSpeed;

		/// <summary>True while away from the village on purpose.</summary>
		protected virtual bool IsAway => IsFollowing;

		/// <summary>Anything that takes the place of the usual day and night, such as a journey. Returns true while it does.</summary>
		protected virtual bool HasPlans(VillageState village) => false;

		/// <summary>The game works out defense afresh every tick from the default, adding to it as bosses are beaten.</summary>
		protected void SetDefense(int defense) => NPC.defense = NPC.defDefense = defense;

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
				NPC.life = Math.Min(NPC.life + (village.Knows("Medicine") ? 4 : 1), NPC.lifeMax);
			}

			CloseDoorBehind();
			DoJob(village);
			if (GazeIntoMirror()) {
				isPaused = true;
				return !IsOffGround;
			}

			// Work by day and go home at night. Vanilla handles wandering and stopping to talk.
			FindBed(village, record);
			bool isDefending = Defends && Raids.IsOn && !Main.dayTime && !IsFollowing;
			if (isDefending)
				wakeTimer = WakeTime;
			Rectangle? approach = isDefending ? null : BedApproach();
			Rectangle post = isDefending ? Raids.Front(village) : approach ?? NightPost(record);
			bool isHome = IsInside(post);
			bool talking = IsTalking();
			if (talking)
				fightingDirection = 0;
			if (!talking && Sleep(village)) {
				fightingDirection = 0;
				travelDirection = 0;
			}
			else if (!talking && ManTower(village)) { }
			else if (!talking && Fight(village)) {
				// Monsters come before work and sleep.
				Activity = Activity.Fighting;
				// Fighting takes both feet on the ground.
				if (IsFollowing && IsOnCourse && CavePaths.HasFloor((int)(NPC.Center.X / 16), (int)((NPC.Bottom.Y - 1) / 16)))
					LeaveCourse();
			}
			else if (talking) {
				travelDirection = 0;
			}
			else if (IsOnCourse && shaft == null && !IsAway) { }
			else if (HasPlans(village)) {
				GatherUnderfoot();
			}
			else if (!Main.dayTime && shaft != null) {
				Activity = Activity.GoingHome;
				ClimbOut();
			}
			else if (Main.dayTime) {
				GatherUnderfoot();
				if (WorkShift(village, record) is Rectangle place)
					Travel(village, place);
				else
					travelDirection = 0;
			}
			else {
				EndShift(village);
				Activity = !isHome ? Activity.GoingHome : KeepsWatch || isDefending ? Activity.OnWatch : Activity.Sleeping;
				if (!isHome)
					Travel(village, post);
				else
					travelDirection = 0;
				if (isHome && approach != null) {
					Activity = Activity.GoingHome;
					if (wakeTimer == 0 && NPC.velocity.Y == 0)
						GoToBed();
				}
			}

			isPaused = talking || fightingDirection != 0;
			// Vanilla walking would only get in the way of someone on a rope or stairs.
			if (IsOffGround)
				return false;

			// Once home at night, stay in. The raiders may be right by the tower that someone is on the way to.
			if (NPC.ai[0] == Walking && (Main.dayTime || !isHome || tower != null))
				OpenDoorAhead();
			return true;
		}

		private void Travel(VillageState village, Rectangle destination)
		{
#if DEBUG
			destination = PlaceForTest ?? destination;
#endif
			if (backingOut > 0) {
				BackOut(village);
				return;
			}
			// Up on a roof they are right above the place, and would never get any nearer to it. Off at the nearest edge.
			// Turning back in mid-air would only land them on it again.
			if (RoofUnderfoot(village) is Building house)
				offRoof ??= NPC.Center.X < house.Area.Center.X * 16 + 8 ? house.Area.Left * 16 - 24 : house.Area.Right * 16 + 24;
			else if (NPC.velocity.Y == 0)
				offRoof = null;
			MoveToward(offRoof ?? destination.Center.X * 16 + 8, chasing: false);

			if (stuckTimer == ComplainAfter) {
				int front = (int)(NPC.Center.X / 16) + (travelDirection < 0 ? -3 : 0), feet = (int)(NPC.Bottom.Y / 16);
				Obstructions.Report(village, "Travel", NPC.GivenName, new Rectangle(front, feet - 5, 4, 6), solidOnly: true);
			}

			if (stuckTimer > 0 && stuckTimer % ClimbAfter == 0 && ClimbBackUp(village))
				return;

			// Another run at it from further back often does it.
			if (stuckTimer > 0 && stuckTimer % BackUpEvery == 0) {
				backingOut = BackUpTime;
				backDirection = -travelDirection;
				isLeaving = false;
			}

			if (Main.dayTime && stuckTimer > GiveUpWorkAfter) {
				// Walk away if home is the other way.
				int homeward = NPC.Center.X < village.Hall.Area.Center.X * 16 ? 1 : -1;
				if (homeward == travelDirection) {
					GiveUpTask(village, mustMove: true);
					return;
				}
				backingOut = LeaveTime;
				backDirection = homeward;
				isLeaving = true;
				leftFrom = NPC.Center.X;
			}
			else if (!Main.dayTime && stuckTimer > GiveUpWalkingAfter) {
				// Last resort for someone who cannot reach their own bed.
				UseMirror(KeepsWatch || Raids.IsOn ? Middle(village.Hall.Area) : destination);
			}
		}

#if DEBUG
		public Rectangle? PlaceForTest;
#endif

		/// <summary>Turns round and climbs out the way they came.</summary>
		private void BackOut(VillageState village)
		{
			backingOut--;
			travelDirection = backDirection;
			NPC.ai[0] = Walking;
			NPC.ai[1] = 60f;
			NPC.direction = travelDirection;
			if (!isLeaving)
				return;
			bool isClear = Math.Abs(NPC.Center.X - leftFrom) > ClearOfTrouble;
			if (isClear || backingOut == 0) {
				backingOut = 0;
				stuckTimer = 0;
				// Being moved is the last resort.
				GiveUpTask(village, mustMove: !isClear);
			}
		}

		protected void WalkTo(float x) => MoveToward(x, chasing: false);

		protected void StopWalking() => travelDirection = 0;

		private void MoveToward(float target, bool chasing)
		{
			float distance = Math.Abs(target - NPC.Center.X);
			bool newTarget = !chasing && Math.Abs(target - lastTarget) > 8;
			lastTarget = target;
			if (travelDirection == 0 || chasing != isChasing || newTarget || distance < closest - 4) {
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
			int offset = record.Home == 0 ? (record.Id % 4) * 4 - 6 : VillageSystem.HomeOf(record).Level > 1 ? (record.Id % 3 - 1) * 2 : 0;
			return new Rectangle(area.Center.X + offset - 1, area.Y, 3, area.Height);
		}

		private bool IsInside(Rectangle tiles) =>
			NPC.Center.X > tiles.Left * 16 && NPC.Center.X < tiles.Right * 16
			&& NPC.Center.Y > tiles.Top * 16 && NPC.Center.Y < tiles.Bottom * 16
			&& RoofUnderfoot(VillageSystem.Village) == null;

		/// <summary>The building whose roof they are standing on, or null. Indoors there is a wall behind them.</summary>
		private Building RoofUnderfoot(VillageState village)
		{
			if (village == null || NPC.velocity.Y != 0)
				return null;
			int feet = (int)((NPC.Bottom.Y + 4) / 16);
			// The game holds a body up for as long as any part of it is over a block.
			for (int x = (int)(NPC.Left.X / 16); x * 16 < NPC.Right.X; x++) {
				// Something loose under the eaves is no roof, nor is the side of a room that they are pressed against.
				if (Main.tile[x, feet - 1].WallType == WallID.None && !Terrain.IsGround(Main.tile[x, feet - 1]) && Terrain.IsGround(Main.tile[x, feet]) && village.BuildingAt(x, feet) is Building house && feet < house.GroundY
					&& house.Blueprint.TileAt(x - house.Position.X, feet - house.Position.Y) >= 0)
					return house;
			}
			return null;
		}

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
			bool underground = IsOffGround || IsAway || village.QuarryAt(NPC.Bottom) != null;
			if (underground) { }
			else if (x < village.Left)
				Face(1);
			else if (x > village.Right)
				Face(-1);

			// Vanilla turns around at ledges and small obstacles. Someone with a place to be keeps going.
			if (travelDirection != 0) {
				NPC.direction = travelDirection;
				NPC.velocity.X = travelDirection * WalkSpeed;
				if (backingOut > 0 && NPC.collideX && NPC.velocity.Y == 0)
					NPC.velocity.Y = -6.5f;
				// Swim up a bank, and out over the top of it.
				if (NPC.wet && NPC.collideX && !isChasing && NPC.velocity.Y > -3)
					NPC.velocity.Y = -6.5f;
				// A monster being knocked back is no reason to jump; a wall is.
				if (NPC.velocity.Y == 0 && backingOut == 0 && stuckTimer > 0 && stuckTimer % JumpWhenStuckFor == 0 && (!isChasing || NPC.collideX) || IsAway && NPC.collideX && NPC.velocity.Y == 0)
					NPC.velocity.Y = -6.5f;
			}

			// Vanilla would have an unarmed villager run from danger. Ours hold their ground.
			if (fightingDirection != 0) {
				NPC.direction = fightingDirection;
				if (NPC.velocity.Y == 0)
					NPC.velocity.X = 0;
			}

			// Rescue anyone who was knocked far away, fell down a hole, or was walled in.
			bool stray = !underground && (x < village.Left - StrayLimit || x > village.Right + StrayLimit || y > village.Buildings.Max(b => b.GroundY) + StrayLimit * 2)
				|| !IsOffGround && !IsFollowing && Collision.SolidCollision(NPC.position + new Vector2(4, 4), NPC.width - 8, NPC.height - 16);
			if (stray && Main.netMode != NetmodeID.MultiplayerClient)
				UseMirror(Middle(village.Hall.Area));

			ClimbAlong(isPaused || IsHalted);
		}

		// Being struck in any way at night gets someone out of bed, and keeps them up for a while.
		public override void HitEffect(NPC.HitInfo hit)
		{
			if (!Main.dayTime || wayToBed != null)
				wakeTimer = WakeTime;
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
			VillageSystem.Village.LastDeath = VillageSystem.Village.Day;
			DropLoad();
			VillageSystem.Announce("Village.Death", record.Name, VillageSystem.ProfessionName(record.Profession));
		}

		public override void FindFrame(int frameHeight)
		{
			NPC.spriteDirection = NPC.direction;

			int frame = 0;
			if (swingTimer > 0) {
				frame = SwingFrame();
			}
			else if (NPC.velocity.Y != 0 && !isOnDeck && (!IsOffGround || NPC.velocity.X == 0)) {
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
