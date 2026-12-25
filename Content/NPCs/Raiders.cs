using System;
using HearthVale.Common.Villages;
using HearthVale.Content.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Content.NPCs
{
	/// <summary>Someone come to rob the village. Walks to the nearest building and tears at it, but goes for people first.</summary>
	public abstract class Raider : ModNPC
	{
		private const int Sight = 14 * 16;
		private const int ShotRange = 24 * 16;
		private const int ShotDelay = 120;
		private const int PillageDelay = 120;
		private const int DoorDelay = 90;
		private const int LoseHeartAfter = 480;
		// Someone who cannot be reached, or will not fall, is left alone for a while. Shorter than the villagers' own patience.
		private const int LongestFight = 480;
		private const int PressOnFor = 300;
		// With nothing to tear at and no blow taken for this long, there is no way in, or no way out of some hole.
		private const int GiveUpAfter = 3600;
		private const int SlipAwayAfter = 1800;

		/// <summary>The game's own creature that this one looks and moves like.</summary>
		protected abstract int Look { get; }
		protected virtual int Life => 60;
		protected virtual int Harm => 14;
		protected virtual int Armor => 4;
		protected virtual float Speed => 1.5f;
		protected virtual bool Shoots => false;
		protected virtual bool IsLooter => false;

		private Building target;
		private int offset, attackTimer, doorTimer, stuckFor;
		private float bestGap;
		// Ticks lately spent on people. Below 0 while pressing on past them.
		private int patience;
		// Ticks since it last tore at something or was hurt.
		private int idleFor;

		public override string Texture => $"Terraria/Images/NPC_{Look}";

		public override void SetStaticDefaults() => Main.npcFrameCount[Type] = Main.npcFrameCount[Look];

		public override void SetDefaults()
		{
			NPC.width = 18;
			NPC.height = 40;
			NPC.aiStyle = -1;
			NPC.lifeMax = Life;
			NPC.damage = Harm;
			NPC.defense = Armor;
			NPC.knockBackResist = 0.5f;
			NPC.npcSlots = 0;
			NPC.HitSound = SoundID.NPCHit1;
			NPC.DeathSound = SoundID.NPCDeath1;
			AnimationType = Look;
		}

		// They came for the village, so it does not matter how far away the player is.
		public override bool CheckActive() => false;

		public override void ModifyNPCLoot(NPCLoot npcLoot) => npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Denier>(), 2));

		public override void OnKill() => Raids.NoteKill(NPC.lastInteraction != 255);

		// The fighters have so much life and armour that they would hardly notice blows meant for a player early on.
		public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
		{
			if (target.ModNPC is Villager)
				modifiers.SourceDamage *= 1.7f;
		}

		// Even one who has given up turns to fight if struck.
		public override void HitEffect(NPC.HitInfo hit) => idleFor = 0;

		public override void AI()
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
				return;
			VillageState village = VillageSystem.Village;
			if (village == null || !Raids.IsOn) {
				NPC.active = false;
				return;
			}
			attackTimer--;
			idleFor++;

			if (Raids.IsLeaving || idleFor > GiveUpAfter) {
				float edge = (Raids.Side < 0 ? village.Left - 40 : village.Right + 40) * 16;
				Walk(village, Math.Sign(edge - NPC.Center.X), Speed * 1.4f);
				bool isPastEdge = Math.Abs(NPC.Center.X - village.Hall.Area.Center.X * 16) > Math.Abs((Raids.Side < 0 ? village.Left : village.Right) - village.Hall.Area.Center.X) * 16 - 64;
				// One who cannot even get away slips off into the dark, but never while someone is looking.
				if ((isPastEdge || idleFor > GiveUpAfter + SlipAwayAfter) && !IsSeen())
					NPC.active = false;
				return;
			}

			Entity foe = patience < 0 ? null : FindFoe(Shoots ? ShotRange : Sight);
			// Losing sight of someone for a moment does not make them any easier to reach.
			if (foe == null)
				patience -= Math.Sign(patience);
			else if (++patience > LongestFight)
				(patience, foe) = (-PressOnFor, null);
			if (foe != null && Shoots) {
				Face(foe.Center.X);
				Halt();
				if (attackTimer <= 0) {
					attackTimer = ShotDelay;
					Vector2 aim = NPC.DirectionTo(foe.Center - new Vector2(0, Math.Abs(foe.Center.X - NPC.Center.X) * 0.08f)) * 9f;
					Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Center, aim, ProjectileID.WoodenArrowHostile, Harm / 2, 2f, Main.myPlayer);
					SoundEngine.PlaySound(SoundID.Item5, NPC.Center);
				}
				return;
			}
			if (foe != null) {
				Walk(village, Math.Sign(foe.Center.X - NPC.Center.X), Speed);
				return;
			}

			target ??= Choose(village, null);
			if (target == null)
				return;
			float goal = (target.Area.Left + offset) * 16 + 8, gap = Math.Abs(goal - NPC.Center.X);
			bool isInside = NPC.Center.X / 16 > target.Area.Left - 2 && NPC.Center.X / 16 < target.Area.Right + 2 && NPC.Bottom.Y / 16 > target.Area.Top && NPC.Top.Y / 16 < target.GroundY + 2;
			if (gap < 20 && isInside || isInside && stuckFor > DoorDelay * 2) {
				Halt();
				if (attackTimer <= 0) {
					attackTimer = PillageDelay;
					idleFor = 0;
					Raids.Pillage(village, NPC, target, IsLooter);
					// Move about, and on to the next one now and then.
					if (Main.rand.NextBool(8))
						target = Choose(village, target);
					else
						offset = Main.rand.Next(2, target.Area.Width - 2);
					stuckFor = 0;
					bestGap = float.MaxValue;
				}
				return;
			}
			if (gap < bestGap - 8)
				(bestGap, stuckFor) = (gap, 0);
			else if (++stuckFor > LoseHeartAfter)
				target = Choose(village, target);
			Walk(village, Math.Sign(goal - NPC.Center.X), Speed);
		}

		private Building Choose(VillageState village, Building not)
		{
			Building next = Raids.Target(village, NPC, not) ?? not;
			offset = next == null ? 0 : Main.rand.Next(2, next.Area.Width - 2);
			(stuckFor, bestGap) = (0, float.MaxValue);
			return next;
		}

		private Entity FindFoe(float range)
		{
			Entity foe = null;
			void Consider(Entity other)
			{
				float distance = other.Distance(NPC.Center);
				if (distance < range && Math.Abs(other.Center.Y - NPC.Center.Y) < 6 * 16 && Collision.CanHitLine(NPC.position, NPC.width, NPC.height, other.position, other.width, other.height))
					(foe, range) = (other, distance);
			}
			foreach (Player player in Main.ActivePlayers) {
				if (!player.dead)
					Consider(player);
			}
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.ModNPC is Villager { IsInBed: false })
					Consider(npc);
			}
			return foe;
		}

		/// <summary>True if a player is near enough to have this one on the screen.</summary>
		public bool IsSeen()
		{
			foreach (Player player in Main.ActivePlayers) {
				if (Math.Abs(player.Center.X - NPC.Center.X) < 70 * 16 && Math.Abs(player.Center.Y - NPC.Center.Y) < 45 * 16)
					return true;
			}
			return false;
		}

		private void Face(float x) => NPC.direction = NPC.spriteDirection = x > NPC.Center.X ? 1 : -1;

		private void Halt() => NPC.velocity.X *= 0.8f;

		private void Walk(VillageState village, int direction, float speed)
		{
			if (direction == 0)
				return;
			NPC.direction = NPC.spriteDirection = direction;
			NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + direction * 0.12f, -speed, speed);
			Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);

			int ahead = (int)((NPC.Center.X + direction * (NPC.width / 2 + 6)) / 16), feet = (int)((NPC.Bottom.Y - 8) / 16);
			for (int y = feet - 2; y <= feet; y++) {
				Tile tile = Main.tile[ahead, y];
				if (!tile.HasTile || tile.TileType != TileID.ClosedDoor)
					continue;
				NPC.velocity.X = 0;
				if (++doorTimer % 30 == 0)
					WorldGen.KillTile(ahead, y, fail: true);
				if (doorTimer >= DoorDelay) {
					doorTimer = 0;
					Raids.BreakDoor(village, ahead, y);
					// A door of the player's never gives way.
					if (!Main.tile[ahead, y].HasTile)
						idleFor = 0;
				}
				return;
			}
			doorTimer = 0;
			if (NPC.collideX && NPC.velocity.Y == 0) {
				NPC.velocity.Y = -7.2f;
				NPC.netUpdate = true;
			}
		}
	}

	public class GoblinRaider : Raider
	{
		protected override int Look => NPCID.GoblinPeon;
	}

	public class GoblinLooter : Raider
	{
		protected override int Look => NPCID.GoblinThief;
		protected override int Life => 70;
		protected override int Harm => 16;
		protected override float Speed => 2.2f;
		protected override bool IsLooter => true;
	}

	public class GoblinBruiser : Raider
	{
		protected override int Look => NPCID.GoblinWarrior;
		protected override int Life => 120;
		protected override int Harm => 22;
		protected override int Armor => 8;
		protected override float Speed => 1.2f;
	}

	public class GoblinBowman : Raider
	{
		protected override int Look => NPCID.GoblinArcher;
		protected override int Life => 65;
		protected override bool Shoots => true;
	}

	public class Bandit : Raider
	{
		protected override int Look => NPCID.PirateDeckhand;
		protected override int Life => 75;
		protected override int Harm => 16;
		protected override bool IsLooter => true;
	}

	public class BanditSwordsman : Raider
	{
		protected override int Look => NPCID.PirateCorsair;
		protected override int Life => 110;
		protected override int Harm => 20;
		protected override int Armor => 6;
	}

	public class BanditCrossbowman : Raider
	{
		protected override int Look => NPCID.PirateCrossbower;
		protected override int Life => 70;
		protected override bool Shoots => true;
	}
}