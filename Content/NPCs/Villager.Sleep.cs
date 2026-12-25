using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace HearthVale.Content.NPCs
{
	public abstract partial class Villager
	{
		private const int BedCheckInterval = 300;
		private const int WakeTime = 900;
		// How far above the floor the middle of someone lying down is drawn.
		private const int LyingHeight = 27;
		// Width of one bed on its sheet.
		private const int BedWidth = 72;

		private (Building Building, Furnishing Bed)? bed;
		private int bedTimer;
		private int wakeTimer;

		// The way from the ground floor to the bed, while in it or on the way there.
		private List<Vector2> wayToBed;

		/// <summary>True while lying down.</summary>
		public bool IsInBed { get; private set; }

		private bool IsGoingToBed => wayToBed != null && !IsInBed;

		private void FindBed(VillageState village, VillagerRecord record)
		{
			if (IsInBed || IsGoingToBed || bedTimer-- > 0)
				return;
			bedTimer = BedCheckInterval;
			bed = village.BedOf(record);
			// Whoever is lying in it already may stay there tonight.
			foreach (NPC npc in Main.ActiveNPCs) {
				if (bed != null && npc.ModNPC is Villager other && other != this && other.wayToBed != null && other.bed.Equals(bed))
					bed = null;
			}
		}

		/// <summary>Where to walk to at bedtime: beside the bed, or beneath the hatch that leads to it.</summary>
		private Rectangle? BedApproach()
		{
			if (KeepsWatch || bed is not (Building building, Furnishing f))
				return null;
			int hatch = building.Blueprint.HatchTo(f);
			Rectangle area = building.Area;
			return new Rectangle(area.X + (hatch < 0 ? f.X : hatch) - 1, area.Y, 4, area.Height);
		}

		/// <summary>Climbs through the hatch if need be, and over to the bed.</summary>
		private void GoToBed()
		{
			(Building building, Furnishing f) = bed.Value;
			float ground = building.GroundY * 16, floor = (building.Position.Y + f.Y + 1) * 16;
			// A bed is four tiles wide, with one of them before its own position.
			float middle = (building.Position.X + f.X + 1) * 16;
			wayToBed = new List<Vector2> { new(NPC.Center.X, ground) };
			if (building.Blueprint.HatchTo(f) is int hatch and >= 0) {
				float x = (building.Position.X + hatch + 1) * 16;
				wayToBed.Add(new Vector2(x, ground));
				wayToBed.Add(new Vector2(x, floor));
			}
			wayToBed.Add(new Vector2(middle, floor));
			Follow(wayToBed.ToList());
		}

		/// <summary>Takes care of someone in bed or on the way there. Returns true if there is nothing else for them to do.</summary>
		private bool Sleep(VillageState village)
		{
			if (wakeTimer > 0)
				wakeTimer--;
			if (wayToBed == null)
				return false;
			if (IsGoingToBed) {
				Activity = Activity.GoingHome;
				if (!IsOnCourse)
					IsInBed = true;
				return true;
			}
			// Called away in the night, as when a boss appears.
			List<Vector2> wayUp = wayToBed;
			if (HasPlans(village)) {
				List<Vector2> down = Enumerable.Reverse(wayUp).ToList();
				LeaveCourse();
				if (down.Count > 0)
					Follow(down);
				return true;
			}
			Activity = Activity.Sleeping;
			bool isBedGone = healTimer == 0 && bed is (Building building, Furnishing f) && !Blueprint.IsFurnished(building, f);
			if (isBedGone)
				bedTimer = 0;
			if (Main.dayTime || wakeTimer > 0 || isBedGone) {
				List<Vector2> way = Enumerable.Reverse(wayToBed).ToList();
				IsInBed = false;
				wayToBed = null;
				Follow(way);
			}
			return true;
		}

		/// <summary>Beds come both ways round. The second half of each row of their sheet has the pillow on the left.</summary>
		private bool PillowIsOnLeft()
		{
			Point tile = (NPC.Bottom - new Vector2(0, 8)).ToTileCoordinates();
			return !WorldGen.InWorld(tile.X, tile.Y) || Main.tile[tile.X, tile.Y].TileFrameX >= BedWidth;
		}

		/// <summary>What they wear in this age.</summary>
		private Texture2D Outfit => VillageSystem.Village is { Age: > 0 } village && VillagerId >= 0
			? ModContent.Request<Texture2D>($"{Texture}_{Math.Min(village.Age, Ages.Last)}", ReLogic.Content.AssetRequestMode.ImmediateLoad).Value : TextureAssets.Npc[Type].Value;

		/// <summary>Draws someone asleep on their back, with their head on the pillow.</summary>
		public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
		{
			if (IsUsingMirror)
				DrawMirror(spriteBatch, screenPos, drawColor);
			Texture2D texture = Outfit;
			if (!IsInBed) {
				if (texture == TextureAssets.Npc[Type].Value)
					return true;
				// The same place the game would draw it.
				spriteBatch.Draw(texture, new Vector2(NPC.Center.X, NPC.Bottom.Y - NPC.frame.Height / 2f + 4 + NPC.gfxOffY) - screenPos, NPC.frame, drawColor, NPC.rotation, NPC.frame.Size() / 2, NPC.scale, NPC.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
				return false;
			}
			var frame = new Rectangle(0, 0, texture.Width, texture.Height / FrameCount);
			var middle = new Vector2(NPC.Center.X, NPC.Bottom.Y - LyingHeight) - screenPos;
			// The art faces left, so it has to be mirrored to look up when the pillow is on the left.
			bool pillowOnLeft = PillowIsOnLeft();
			spriteBatch.Draw(texture, middle, frame, drawColor, pillowOnLeft ? -MathHelper.PiOver2 : MathHelper.PiOver2, frame.Size() / 2, NPC.scale, pillowOnLeft ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
			return false;
		}
	}
}
