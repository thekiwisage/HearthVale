using System;
using System.Collections.Generic;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace HearthVale.Content.NPCs
{
	public abstract partial class Villager
	{
		private const float ClimbSpeed = 1.6f;
		private const float MaxStride = 10;
		private const float StepHeight = 18;

		// A set course over ropes or stairs, as places for the feet. Ordinary walking cannot manage either.
		private List<Vector2> course;
		private int courseStep;

		// The quarry this villager is down in, and the step they are on.
		private Quarry shaft;
		private int shaftStep;

		// How far along the causeway they are, for someone who has gone past the foot of the stairs.
		private int? floorColumn;

		protected bool IsOnCourse => course != null;

		/// <summary>Index of the next point to reach on the course.</summary>
		protected int CourseStep => courseStep;

		protected virtual float CourseSpeed => IsFollowing ? 4.5f : ClimbSpeed;

		// Set while walking on platforms, whose stairs vanilla villagers tend to drop through.
		private bool isOnDeck;

		private bool IsOffGround => course != null || shaft != null || IsInBed;

		protected void Follow(List<Vector2> way)
		{
			course = way;
			courseStep = 0;
			IsHalted = false;
			travelDirection = 0;
		}

		protected void LeaveCourse()
		{
			course = null;
			shaft = null;
			floorColumn = null;
			IsHalted = false;
			IsInBed = false;
			wayToBed = null;
		}

#if DEBUG
		public void LeaveCourseForTest() => LeaveCourse();
#endif

		/// <summary>Moves along the course, or hangs on where they are. Runs last each tick so that nothing else moves them.</summary>
		private void ClimbAlong(bool paused)
		{
			isOnDeck = !IsOffGround && WalkOnDeck();
			NPC.noGravity = NPC.noTileCollide = IsOffGround || isOnDeck;
			if (!IsOffGround)
				return;

			NPC.velocity = Vector2.Zero;
			if (course == null || paused)
				return;

			Vector2 step = course[courseStep] - NPC.Bottom;
			float distance = step.Length();
			if (distance > CourseSpeed)
				step *= CourseSpeed / distance;
			else if (++courseStep >= course.Count)
				course = null;
			NPC.velocity = step;
			if (Math.Abs(step.X) > 0.1f)
				NPC.direction = step.X > 0 ? 1 : -1;
		}

		/// <summary>
		/// Keeps the feet on a bridge or its stairs. Like vanilla, this rests them on the highest point under any part of the body.
		/// Returns false if that is ordinary ground, or there is nothing here.
		/// </summary>
		private bool WalkOnDeck()
		{
			if (NPC.velocity.Y < 0)
				return false;
			float left = NPC.position.X + NPC.velocity.X, right = left + NPC.width;
			int feet = (int)(NPC.Bottom.Y / 16);
			float highest = float.MaxValue;
			bool onPlatform = false;
			for (int x = (int)(left / 16); x * 16 < right; x++) {
				for (int y = feet - 1; y <= feet + 1; y++) {
					Tile tile = Main.tile[x, y];
					bool isPlatform = tile.HasTile && tile.TileType == TileID.Platforms;
					if (!isPlatform && !Terrain.IsGround(tile))
						continue;
					float top = y * 16 + (tile.Slope == SlopeType.SlopeDownLeft ? Math.Max(0, left - x * 16) : tile.Slope == SlopeType.SlopeDownRight ? Math.Max(0, x * 16 + 16 - right) : 0);
					if (Math.Abs(top - NPC.Bottom.Y) > (isPlatform ? MaxStride : StepHeight) || top > highest || top == highest && isPlatform)
						continue;
					highest = top;
					onPlatform = isPlatform;
				}
			}
			// Leave walls and doors to stop them as usual.
			if (!onPlatform || Collision.SolidCollision(new Vector2(left, highest - NPC.height), NPC.width, NPC.height - 2))
				return false;
			NPC.velocity.Y = highest - NPC.Bottom.Y;
			return true;
		}

		/// <summary>Pulls themselves up again after ending up below a bridge or in a pit. Returns false if there is no road overhead.</summary>
		private bool ClimbBackUp(VillageState village)
		{
			int x = (int)(NPC.Center.X / 16);
			if (new Roads.Walk(village).RowAt(x) is not int row || NPC.Bottom.Y <= (row + 1) * 16)
				return false;
			Follow(new List<Vector2> { new(x * 16 + 8, NPC.Bottom.Y), new(x * 16 + 8, row * 16) });
			return true;
		}

		protected virtual int StepsAbove => 0;

		/// <summary>Goes down to the digging in a quarry. Returns true once there.</summary>
		/// <param name="above">How many steps up from the lowest to stand, so that people working together are not on top of each other.</param>
		/// <param name="isOnFloor">True if they are wanted out on the causeway rather than on the stairs.</param>
		private bool ClimbDownTo(Quarry quarry, int above, bool isOnFloor)
		{
			if (shaft == null) {
				shaft = quarry;
				shaftStep = -1;
			}
			if (IsOnCourse)
				return false;
			if (!isOnFloor && floorColumn != null && VillageSystem.Village?.Causeway is Causeway causeway) {
				WalkCauseway(causeway, shaft.FootColumn);
				return false;
			}
			int step = Math.Max(Math.Min(0, quarry.LowestStep), quarry.LowestStep - above);
			if (shaftStep == step)
				return true;
			Follow(quarry.Stairs(shaftStep, step));
			shaftStep = step;
			return false;
		}

		/// <summary>Walks along the causeway from the foot of the stairs. Returns true once there.</summary>
		private bool WalkCauseway(Causeway causeway, int column)
		{
			if (IsOnCourse)
				return false;
			int from = floorColumn ?? shaft.FootColumn;
			if (from == column)
				return true;
			Follow(causeway.Way(from, column));
			floorColumn = column == shaft.FootColumn ? null : column;
			return false;
		}

		/// <summary>Climbs the stairs back to the surface.</summary>
		private void ClimbOut()
		{
			if (IsOnCourse)
				return;
			if (floorColumn != null && VillageSystem.Village?.Causeway is Causeway causeway) {
				WalkCauseway(causeway, shaft.FootColumn);
				return;
			}
			if (shaftStep < 0) {
				shaft = null;
				return;
			}
			Follow(shaft.Stairs(shaftStep, -1));
			shaftStep = -1;
		}
	}
}
