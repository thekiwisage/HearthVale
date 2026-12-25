using System;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;

namespace HearthVale.Content.NPCs
{
	/// <summary>What a villager fights with. The item is only what is drawn in their hand.</summary>
	/// <param name="Delay">Ticks between blows or shots.</param>
	public readonly record struct Weapon(int Item, int Damage, int Delay);

	public abstract partial class Villager
	{
		private const int FirstSwingFrame = 9;
		private const int SwingFrames = 3;
		private const int AimFrame = 10;
		private const int SwingTime = 24;
		private const float Reach = 56f;
		private const float ArrowSpeed = 11f;
		// Someone this much higher or lower cannot be walked up to.
		private const float MaxClimb = 80f;
		private const float HardmodeDamage = 2.5f;
		// How many tiles further someone sees from the top of a tower.
		private const int HighUp = 15;
		private const int ArrowSize = 10;

		// The near fist in each swing frame, in art pixels from the frame's top left. Set by Tools/Make-Sprites.ps1.
		private static readonly Vector2[] Fists = { new(13.5f, 9), new(5.5f, 15), new(6, 19) };

		private const int LongestFight = 600;

		private int cooldown;
		private int patience;
		// Whom they last shot at, and how much life it had then.
		private int shotAt, shotAtLife;
		private int swingTimer;
		private int swingLength;
		private int heldItem;
		private bool aiming;
		private float aimRotation;

		// Set while standing toe to toe with something: which way to face. 0 when not.
		private int fightingDirection;

		/// <summary>Also the tool shown while working.</summary>
		protected abstract Weapon Melee { get; }

		/// <summary>Used on anything out of arm's reach. Null for villagers who only fight up close.</summary>
		protected virtual Weapon? Bow => null;

		/// <summary>How far away a monster can be before this villager goes for it, in tiles. Most only defend themselves.</summary>
		protected virtual int Sight => 9;

		/// <summary>Plays the tool-swinging animation once.</summary>
		public void ShowWork() => Swing(Melee.Item);

		private void Swing(int item)
		{
			if (swingTimer > 0)
				return;
			heldItem = item;
			aiming = false;
			swingTimer = swingLength = SwingTime;
		}

		/// <summary>Deals with the nearest monster in sight. Returns false if there is none worth stopping for.</summary>
		private bool Fight(VillageState village)
		{
			fightingDirection = 0;
			if (cooldown > 0)
				cooldown--;

			// Do not let something that cannot be beaten hold up a journey for good.
			if (patience < 0) {
				patience++;
				return false;
			}
			if (IsTrailing(KeepUpDistance))
				return false;
			NPC foe = FindFoe();
			if (foe == null) {
				patience = 0;
				return false;
			}
			if (IsOnCourse && ++patience > LongestFight) {
				patience = -LongestFight;
				return false;
			}

			int direction = foe.Center.X > NPC.Center.X ? 1 : -1;
			float distance = NPC.Distance(foe.Hitbox.ClosestPointInRect(NPC.Center));

			if (distance <= Reach) {
				Stand(direction);
				if (cooldown == 0) {
					cooldown = Melee.Delay;
					swingTimer = 0;
					Swing(Melee.Item);
					SoundEngine.PlaySound(SoundID.Item1, NPC.Center);
					if (!IsOnCourse)
						patience = 0;
					foe.SimpleStrikeNPC(ScaledDamage(Melee), direction, knockBack: 5f, noPlayerInteraction: true);
				}
				return true;
			}

			if (Bow is Weapon bow) {
				bool isMoving = IsTrailing(FollowDistance);
				// Something in plain sight can still be out of reach of every arrow, behind the edge of a cliff for instance.
				if (foe.whoAmI != shotAt || foe.life < shotAtLife)
					patience = 0;
				(shotAt, shotAtLife) = (foe.whoAmI, foe.life);
				if (!IsOnCourse && ++patience > LongestFight) {
					patience = -LongestFight;
					return false;
				}
				if (!isMoving)
					Stand(direction);
				if (cooldown == 0) {
					cooldown = bow.Delay;
					Shoot(bow, foe, distance);
				}
				return !isMoving;
			}

			// Defend the village, but do not get drawn away from it.
			if (IsOffGround)
				return false;
			int x = foe.Center.ToTileCoordinates().X;
			if (Math.Abs(foe.Center.Y - NPC.Center.Y) > MaxClimb || x < village.Left || x > village.Right)
				return false;
			// Nor stand for ever under something that will not come down.
			if (++patience > LongestFight) {
				patience = -LongestFight;
				return false;
			}
			MoveToward(foe.Center.X, chasing: true);
			return true;
		}

		private NPC FindFoe() => FoeSeenFrom(IsOnTower ? (Vector2?)PastEdge(edge) : null);

		/// <param name="lookout">Where they look out from on top of a tower. Null for someone with their own two feet on the ground.</param>
		private NPC FoeSeenFrom(Vector2? lookout)
		{
			NPC foe = null;
			float nearest = (Sight + (lookout == null ? 0 : HighUp)) * 16;
			(Vector2 eyes, int width, int height) = lookout is Vector2 spot ? (spot - new Vector2(ArrowSize / 2), ArrowSize, ArrowSize) : (NPC.position, NPC.width, NPC.height);
			foreach (NPC npc in Main.ActiveNPCs) {
				float distance = npc.Distance(NPC.Center);
				if (distance < nearest && npc.CanBeChasedBy(NPC) && Collision.CanHitLine(eyes, width, height, npc.position, npc.width, npc.height)) {
					foe = npc;
					nearest = distance;
				}
			}
			return foe;
		}

		private void Stand(int direction)
		{
			StandStill();
			travelDirection = 0;
			fightingDirection = NPC.direction = direction;
		}

		private void Shoot(Weapon bow, NPC foe, float distance)
		{
			// Lead the target, and allow for the arrow's drop over long shots. Aiming higher makes for a longer flight,
			// and so for a deeper drop, which a few rounds settle.
			bool isGun = ContentSamples.ItemsByType[bow.Item].useAmmo == AmmoID.Bullet;
			Vector2 from = IsOnTower ? PastEdge(edge) : NPC.Center;
			// Whoever walks keeps going, and is soon back on the ground after a jump. Whatever flies soon turns, so it is only led a little.
			// Bullets move twice a tick.
			Vector2 lead = (foe.noGravity ? foe.velocity * 0.6f : new Vector2(foe.velocity.X, 0)) * distance / ArrowSpeed * (isGun ? 0.5f : 1);
			Vector2 target = foe.Center + lead, aim = target;
			for (int i = 0; i < 4 && !isGun; i++)
				aim.Y = target.Y - MathF.Pow(Math.Max(0, Vector2.Distance(from, aim) / ArrowSpeed - 15), 2) * 0.05f;
			Vector2 velocity = Vector2.Normalize(aim - from) * ArrowSpeed;

			heldItem = bow.Item;
			aiming = true;
			aimRotation = velocity.ToRotation();
			swingTimer = swingLength = SwingTime;
			SoundEngine.PlaySound(isGun ? SoundID.Item11 : SoundID.Item5, NPC.Center);

			Projectile arrow = Projectile.NewProjectileDirect(NPC.GetSource_FromAI(), from, velocity, isGun ? ProjectileID.Bullet : ProjectileID.WoodenArrowFriendly, ScaledDamage(bow), 3f, Main.myPlayer);
			arrow.npcProj = true;
			arrow.noDropItem = true;
		}

		private int ScaledDamage(Weapon weapon)
		{
			float damage = weapon.Damage * (Main.hardMode ? HardmodeDamage : 1);
			if (VillageSystem.Village is not VillageState village)
				return (int)damage;
			if (village.Find(VillagerId) is VillagerRecord record)
				damage *= 1 + 0.1f * (Wellbeing.LevelOf(record) - 1);
			return (int)(damage * (1 + 0.05f * village.Age + (village.Knows("Drill") ? 0.2f : 0) + (village.Knows("Steelwork") ? 0.2f : 0)));
		}

		private int SwingFrame() =>
			aiming ? AimFrame : FirstSwingFrame + Math.Min(SwingFrames - 1, (int)(SwingProgress * SwingFrames));

		private float SwingProgress => 1 - swingTimer / (float)swingLength;

		public override void PostDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
		{
			if (swingTimer <= 0 || heldItem <= 0) {
				DrawLoad(spriteBatch, screenPos, drawColor);
				return;
			}

			Main.instance.LoadItem(heldItem);
			Texture2D texture = TextureAssets.Item[heldItem].Value;
			int facing = NPC.spriteDirection;

			// The art faces left and is mirrored to face right. Frames are drawn 4 pixels below the hitbox.
			Vector2 fist = Fists[SwingFrame() - FirstSwingFrame];
			var hand = new Vector2(NPC.Center.X + (10 - fist.X) * 2 * facing, NPC.Bottom.Y + 4 + NPC.gfxOffY - (28 - fist.Y) * 2) - screenPos;

			if (aiming) {
				spriteBatch.Draw(texture, hand, null, drawColor, aimRotation, texture.Size() / 2, NPC.scale,
					facing == 1 ? SpriteEffects.None : SpriteEffects.FlipVertically, 0f);
				return;
			}

			// Item art points up and away from its bottom corner, which is where the hand goes.
			float rotation = MathHelper.Lerp(-1.3f, 1.4f, SwingProgress) * facing;
			var grip = new Vector2(facing == 1 ? 4 : texture.Width - 4, texture.Height - 4);
			spriteBatch.Draw(texture, hand, null, drawColor, rotation, grip, NPC.scale,
				facing == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0f);
		}

		private void DrawLoad(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
		{
			int item = CarriedItem;
			if (item == 0)
				return;
			Main.instance.LoadItem(item);
			Texture2D texture = TextureAssets.Item[item].Value;
			// Food art is a stack of frames, of which the first is the whole item.
			Rectangle frame = Main.itemAnimations[item]?.GetFrame(texture) ?? texture.Bounds;
			var chest = new Vector2(NPC.Center.X + 12 * NPC.spriteDirection, NPC.Bottom.Y - 18 + NPC.gfxOffY) - screenPos;
			spriteBatch.Draw(texture, chest, frame, drawColor, 0f, frame.Size() / 2, NPC.scale, SpriteEffects.None, 0f);
		}
	}
}
