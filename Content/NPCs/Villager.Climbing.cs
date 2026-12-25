using System;
using System.Collections.Generic;
using System.Linq;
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
		private const int LookoutPatience = 300;
		// How long the tower is left alone after someone on top could do nothing about raiders close by.
		private const int RestAfterWatch = 1800;
		// About how many tiles raiders cover while someone climbs up.
		private const int HeadStart = 25;
		// Well before Travel resorts to the mirror.
		private const int GiveUpTowerAfter = 600;
		private const int TooClose = 12 * 16;
		private const int RoomToJump = 5;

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

		// The watchtower this villager is manning, whether they have gone up it, and the edge they stand at: -1 for the left.
		private Building tower;
		private bool isUp;
		private int edge;

		// How near the raiders have come to it, and how long since they came nearer or there was anyone to shoot at.
		private float nearestYet;
		private int idle;

		// The last course set on the tower, up, down or across, to tell it from any other.
		private List<Vector2> wayOnTower;

		// How long until anyone tries the tower again, after it was no use to this villager.
		private int offTower;

		/// <summary>Goes up the watchtower in a raid, if there is someone else to go out and meet them.</summary>
		protected virtual bool MansTower => false;

		/// <summary>True while standing at the edge on top of the watchtower.</summary>
		public bool IsOnTower => isUp && course == null;

		private bool IsOffGround => course != null || shaft != null || IsInBed || isUp;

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
			tower = null;
			isUp = false;
		}

#if DEBUG
		public void LeaveCourseForTest() => LeaveCourse();
#endif

		/// <summary>Moves along the course, or hangs on where they are. Runs last each tick so that nothing else moves them.</summary>
		private void ClimbAlong(bool paused)
		{
			bool wasLoose = NPC.noTileCollide;
			isOnDeck = !IsOffGround && WalkOnDeck();
			NPC.noGravity = NPC.noTileCollide = IsOffGround || isOnDeck;
			if (wasLoose && !NPC.noTileCollide)
				StandClear();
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
		/// Leans a pixel away from a sloped ledge beside them on coming off a course. A body is a little wider than the column it stands
		/// in, and the game would take any slope it touches for the ground, and lift them onto it.
		/// </summary>
		private void StandClear()
		{
			int x = (int)(NPC.Center.X / 16), top = (int)(NPC.position.Y / 16), feet = (int)((NPC.Bottom.Y - 1) / 16);
			bool HasLedge(int column) => Enumerable.Range(top, feet - top).Any(y => Terrain.IsGround(Main.tile[column, y]) && Main.tile[column, y].Slope is SlopeType.SlopeDownLeft or SlopeType.SlopeDownRight);
			if (HasLedge(x - 1))
				NPC.position.X = Math.Max(NPC.position.X, x * 16);
			if (HasLedge(x + 1))
				NPC.position.X = Math.Min(NPC.position.X, (x + 1) * 16 - NPC.width);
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

		/// <summary>In a raid, one guard shoots from the top of the watchtower. Returns true while there is nothing else for them to do.</summary>
		private bool ManTower(VillageState village)
		{
			if (!MansTower)
				return false;
			if (!Raids.IsOn)
				offTower = 0;
			else if (offTower > 0)
				offTower--;
			// Everyone is in view from above the parapet. Stopping to shoot there would use up their patience, so on the way they
			// only fight at arm's length.
			if (course != null && course == wayOnTower) {
				if (FindFoe() is NPC near && NPC.Distance(near.Hitbox.ClosestPointInRect(NPC.Center)) <= Reach)
					return false;
				fightingDirection = 0;
				travelDirection = 0;
				Activity = Activity.OnWatch;
				return true;
			}
			if (IsOnCourse || IsFollowing)
				return false;
			bool isWanted = Raids.IsOn && !IsBossToFight(village);
			if (isUp)
				return KeepLookout(village, isWanted);
			// With something this near, it is too late to go up.
			if (!isWanted || offTower > 0 || Main.dayTime || Raids.IsLeaving || FindFoe() is NPC foe && foe.Distance(NPC.Center) < TooClose) {
				tower = null;
				return false;
			}

			if (tower == null) {
				if (healTimer % 10 != 0 || village.Buildings.Find(b => b.Plan == "Watchtower" && b.Complete) is not Building found || !IsChosen(found))
					return false;
				(List<Vector2> way, Point trouble) = WayUp(village, found, Raids.Side);
				if (way == null) {
					Obstructions.Report(village, "Travel", NPC.GivenName, new Rectangle(trouble.X, trouble.Y, 1, 1), solidOnly: true);
					return false;
				}
				tower = found;
				stuckTimer = 0;
			}

			fightingDirection = 0;
			Activity = Activity.OnWatch;
			Rectangle inside = Middle(tower.Area);
			if (!IsInside(inside)) {
				Travel(village, inside);
				// Nothing will clear the way before the raid is over.
				if (stuckTimer > GiveUpTowerAfter)
					(tower, offTower) = (null, int.MaxValue);
				return true;
			}
			travelDirection = 0;
			if (NPC.velocity.Y != 0)
				return true;
			edge = NearestRaider(tower).Side;
			List<Vector2> up = WayUp(village, tower, edge).Way;
			if (up == null) {
				tower = null;
				return false;
			}
			(isUp, idle, nearestYet) = (true, 0, float.MaxValue);
			FollowOnTower(up);
			return true;
		}

		private void FollowOnTower(List<Vector2> way)
		{
			wayOnTower = way;
			Follow(way);
		}

		/// <summary>True for a boss that guards leave their posts for, which is one with a player to fight it on village land.</summary>
		private static bool IsBossToFight(VillageState village)
		{
			if (village.Standing < 0 || !IsBossAbout())
				return false;
			foreach (Player player in Main.ActivePlayers) {
				if (!player.dead && village.IsOnLand(player))
					return true;
			}
			return false;
		}

		/// <summary>True if raiders this far from the tower can be shot from the top, or soon will be.</summary>
		private bool IsInReach(float gap) => gap < (Sight + HighUp + HeadStart) * 16;

		/// <summary>What the lookout does on top: shoots, changes sides, and comes down once there is no more use in staying.</summary>
		private bool KeepLookout(VillageState village, bool isWanted)
		{
			travelDirection = 0;
			fightingDirection = 0;
			// Whatever they fought on the way up is no reason to hold back now.
			patience = 0;
			// Before the raiders come, there is nobody to lose patience with.
			float gap = NearestRaider(tower).Gap;
			if (gap == float.MaxValue || gap < nearestYet - 16)
				(nearestYet, idle) = (gap, 0);
			else
				idle++;
			bool hasFooting = Terrain.IsGround(Main.tile[(int)(NPC.Center.X / 16), (int)((NPC.Bottom.Y + 4) / 16)]);
			if (!isWanted || !hasFooting || idle > LookoutPatience) {
				// Raiders held up far away may still come, and then the tower is wanted at once.
				ClimbDown(village, idle > LookoutPatience && IsInReach(gap) ? RestAfterWatch : 0);
				return true;
			}
			if (Fight(village)) {
				Activity = Activity.Fighting;
				idle = 0;
				return true;
			}
			Activity = Activity.OnWatch;
			StandStill();
			NPC.direction = edge;
			// Nobody on this side. Go over the teeth to the other if there is someone there.
			if (FoeSeenFrom(PastEdge(-edge)) != null && WayUp(village, tower, -edge).Way is List<Vector2> way) {
				edge = -edge;
				idle = 0;
				FollowOnTower(new List<Vector2> { new(NPC.Center.X, way[^2].Y), way[^2], way[^1] });
			}
			return true;
		}

		/// <summary>The guard nearest to the tower goes up, as long as that leaves someone to meet the raiders on the ground.</summary>
		private bool IsChosen(Building building)
		{
			float middle = building.Area.Center.X * 16 + 8, gap = Math.Abs(NPC.Center.X - middle), raiders = NearestRaider(building).Gap;
			// At the call to arms, only whoever is by the tower goes up, to look out for them. Later they have to be near enough to
			// shoot at, but not so near that they would be there first.
			if (raiders == float.MaxValue ? gap > HeadStart * 16 : !IsInReach(raiders) || gap * 2 > raiders)
				return false;
			bool hasComrade = false;
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.ModNPC is not Villager other || other == this || other.VillagerId < 0)
					continue;
				// If it was no use to the last one, it will not be to the next.
				if (other.tower != null || other.offTower > 0)
					return false;
				if (!other.Defends || other.IsAway)
					continue;
				hasComrade = true;
				float theirs = Math.Abs(npc.Center.X - middle);
				if (other.MansTower && (theirs < gap || theirs == gap && npc.whoAmI < NPC.whoAmI))
					return false;
			}
			return hasComrade;
		}

		private static (float Gap, int Side) NearestRaider(Building building)
		{
			float middle = building.Area.Center.X * 16 + 8, gap = float.MaxValue;
			int side = Raids.Side;
			foreach (NPC npc in Main.ActiveNPCs) {
				float distance = Math.Abs(npc.Center.X - middle);
				if (npc.ModNPC is Raider && distance < gap)
					(gap, side) = (distance, npc.Center.X < middle ? -1 : 1);
			}
			return (gap, side);
		}

		private static int RoofRow(Blueprint plan)
		{
			int row = 0;
			while (plan.TileAt(plan.Width / 2, row) < 0)
				row++;
			return row;
		}

		/// <summary>
		/// The way from the ground floor of a tower to one edge of its roof: storey by storey, through the trapdoor and over the teeth.
		/// Null, with the place, if a floor is missing or something is in the way.
		/// </summary>
		private static (List<Vector2> Way, Point Trouble) WayUp(VillageState village, Building building, int side)
		{
			Blueprint plan = building.Blueprint;
			Point corner = building.Position;
			int middle = plan.Width / 2, beside = middle + 2, roof = RoofRow(plan);
			Vector2 At(int column, int row) => new((corner.X + column) * 16 + 8, (corner.Y + row) * 16);

			// Head room over the teeth, the roof itself, and the columns they climb in.
			for (int row = roof - 4; row < plan.Floor; row++) {
				for (int column = 1; column < plan.Width - 1; column++) {
					bool isClimbedIn = column >= middle && column <= beside;
					if (row > roof && !isClimbedIn)
						continue;
					int x = corner.X + column, y = corner.Y + row, wanted = row < 0 ? -1 : plan.TileAt(column, row);
					Tile tile = Main.tile[x, y];
					bool isPlatform = tile.HasTile && tile.TileType == TileID.Platforms;
					bool isRight = row == roof ? isPlatform || Terrain.IsGround(tile)
						: wanted == TileID.Platforms ? isPlatform
						: wanted >= 0 || !Terrain.IsGround(tile);
					// The trapdoor has to be the village's own.
					if (!isRight || row == roof && isClimbedIn && village.IsPlayersTile(x, y))
						return (null, new Point(x, y));
				}
			}

			var way = new List<Vector2> { At(middle, plan.Floor) };
			int here = middle;
			for (int row = plan.Floor - 1; row > roof; row--) {
				if (plan.TileAt(middle, row) != TileID.Platforms)
					continue;
				way.Add(At(here, row));
				here = middle + beside - here;
				way.Add(At(here, row));
			}
			int end = side < 0 ? 1 : plan.Width - 2;
			way.Add(At(here, roof - 1));
			way.Add(At(end, roof - 1));
			way.Add(At(end, roof));
			return (way, default);
		}

		/// <summary>Goes back down inside, or over the edge if the floors have been broken.</summary>
		/// <param name="rest">How long to leave the tower alone afterwards.</param>
		private void ClimbDown(VillageState village, int rest)
		{
			List<Vector2> way = WayUp(village, tower, edge).Way;
			if (way != null) {
				way.Reverse();
			}
			else {
				Rectangle area = tower.Area;
				// Not onto a neighbour's roof, if it can be helped.
				bool IsCrowded(int side) => village.Buildings.Any(b => b != tower && (side < 0 ? b.Area.Left < area.Left && b.Area.Right > area.Left - RoomToJump : b.Area.Right > area.Right && b.Area.Left < area.Right + RoomToJump));
				int side = IsCrowded(edge) && !IsCrowded(-edge) ? -edge : edge;
				float top = (tower.Position.Y + RoofRow(tower.Blueprint) - 1) * 16;
				way = new List<Vector2> { new(NPC.Center.X, top), new(side < 0 ? area.Left * 16 - 12 : area.Right * 16 + 12, top) };
			}
			(tower, isUp, offTower) = (null, false, rest);
			FollowOnTower(way);
		}

		/// <summary>Where arrows leave from on top: past the parapet, which would stop them otherwise.</summary>
		private Vector2 PastEdge(int side) => new(side < 0 ? tower.Area.Left * 16 - 8 : tower.Area.Right * 16 + 8, NPC.Center.Y - 4);
	}
}
