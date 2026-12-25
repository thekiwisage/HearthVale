using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;

namespace HearthVale.Content.NPCs
{
	public abstract partial class Villager
	{
		// As long as it takes a player, who is gone halfway through.
		private const int MirrorTime = 90;

		private int mirrorTicks;
		private Rectangle mirrorTo;

		/// <summary>True while gazing into a magic mirror, the only thing that ever moves a villager from one place to another.</summary>
		public bool IsUsingMirror => mirrorTicks > 0;

#if DEBUG
		public int TimesMirrored { get; private set; }
		public string WhyMirrored { get; private set; }

		public void ForgetPlansForTest() => mirrorTicks = mirrorDelay = lookTimer = 0;
#endif

		/// <summary>Takes out a magic mirror and goes home with it. The rectangle's last row is the ground there.</summary>
		protected void UseMirror(Rectangle home)
		{
			if (IsUsingMirror)
				return;
			mirrorTo = home;
			mirrorTicks = MirrorTime;
#if DEBUG
			WhyMirrored = $"{Activity}, stuck {stuckTimer}, off the roof {offRoof / 16}, backing out {backingOut}, from {NPC.Center.X / 16:0.0},{NPC.Bottom.Y / 16:0.0} to {home}";
#endif
			SoundEngine.PlaySound(SoundID.Item6, NPC.Center);
		}

		/// <summary>Returns true while there is nothing else for them to do.</summary>
		private bool GazeIntoMirror()
		{
			if (!IsUsingMirror)
				return false;
			mirrorTicks--;
			travelDirection = 0;
			fightingDirection = 0;
			if (!IsOffGround)
				StandStill();
			Shimmer(1);
			if (mirrorTicks == MirrorTime / 2) {
				Shimmer(40);
				LeaveCourse();
				NPC.Bottom = new Vector2(mirrorTo.Center.X * 16 + 8, (mirrorTo.Bottom - 1) * 16);
				NPC.velocity = Vector2.Zero;
				NPC.netUpdate = true;
				stuckTimer = backingOut = 0;
				Shimmer(40);
#if DEBUG
				TimesMirrored++;
#endif
			}
			return true;
		}

		private void Shimmer(int count)
		{
			if (Main.dedServ)
				return;
			for (int i = 0; i < count; i++)
				Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.MagicMirror, 0, 0, 150, default, 1.1f);
		}

		private void DrawMirror(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, Vector2 screenPos, Color light)
		{
			Main.instance.LoadItem(ItemID.MagicMirror);
			var texture = TextureAssets.Item[ItemID.MagicMirror].Value;
			spriteBatch.Draw(texture, NPC.Center + new Vector2(NPC.direction * 10, 2) - screenPos, null, light, 0, texture.Bounds.Size() / 2, 0.7f, 0, 0);
		}
	}
}