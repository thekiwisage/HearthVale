using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;

namespace HearthVale.Content.NPCs
{
	public abstract partial class Villager
	{
		private const float FollowDistance = 5 * 16;
		private const float KeepUpDistance = 25 * 16;
		// Beyond this, or at another height, somebody has to look for the way.
		private const float InSight = 40 * 16;
		private const int StepUp = 5 * 16;
		private const int LookAgainAfter = 60;
		private const int TryAgainAfter = 600;
		private const int HeldUpFor = 40;
		// What using a mirror costs, in tiles of walking.
		private const int MirrorCost = 40;
		private const int MirrorDelay = 1800;

		private int leader = -1;
		private int heldUp;
		private int lookTimer;
		private int mirrorDelay;
		private Point sought;
		private bool hasSaidLost;
		private const int NodesPerTick = 800;
		private CavePaths.Search search;
		private CavePaths.Search searchFromHome;

		/// <summary>True while going about with a player instead of living the usual day.</summary>
		public bool IsFollowing => leader >= 0;

		protected int Leader => leader;

		/// <summary>Someone fighting at a player's side shoots on the move, and stops fighting altogether before being left behind.</summary>
		private bool IsTrailing(float distance) => IsFollowing && Main.player[leader].Distance(NPC.Center) > distance;

		protected virtual void Join(int player)
		{
			LeaveCourse();
			StopWork();
			leader = player;
			heldUp = lookTimer = mirrorDelay = 0;
			hasSaidLost = false;
			search = searchFromHome = null;
		}

		protected virtual void Dismiss(VillageState village)
		{
			leader = -1;
			bool isUpHigh = IsOnCourse;
			LeaveCourse();
			if (isUpHigh || !new Roads.Walk(village).IsBeside((int)(NPC.Center.X / 16), (int)(NPC.Bottom.Y / 16)))
				UseMirror(Middle(village.Hall.Area));
		}

		protected bool GoWithLeader(VillageState village)
		{
			Player player = Main.player[leader];
			if (!player.active) {
				Dismiss(village);
				return false;
			}
			Activity = Activity.Following;
			if (player.dead) {
				StandStill();
				StopWalking();
				heldUp = 0;
				return true;
			}

			lookTimer--;
			mirrorDelay--;
			if (search != null) {
				ConsiderWay(village);
				if (!IsOnCourse) {
					StandStill();
					StopWalking();
				}
				return true;
			}
			Vector2 gap = player.Bottom - NPC.Bottom;
			bool isLevel = Math.Abs(gap.Y) < StepUp;
			if (IsOnCourse) {
				// Look again now and then if the player has gone on, but only from firm ground.
				Point at = Whereabouts(player);
				bool hasMoved = Math.Abs(at.X - sought.X) + Math.Abs(at.Y - sought.Y) > 12;
				if (hasMoved && lookTimer <= 0 && IsOnFirmGround)
					SeekLeader(village, player);
				return true;
			}

			// There may be a way again once the player has gone somewhere else.
			if (lookTimer > LookAgainAfter && Math.Abs(player.Center.X / 16 - sought.X) + Math.Abs(player.Bottom.Y / 16 - sought.Y) > 12)
				lookTimer = LookAgainAfter;

			// Jumping at a ledge they cannot get over counts as getting nowhere.
			bool isHeldUp = Math.Abs(gap.X) > FollowDistance * 2 && Math.Abs(NPC.position.X - NPC.oldPosition.X) < 0.5f;
			heldUp = isHeldUp ? heldUp + 1 : 0;
			if (Math.Abs(gap.X) <= FollowDistance && (isLevel || player.velocity.Y != 0)) {
				hasSaidLost = false;
				StandStill();
				StopWalking();
			}
			else if (Math.Abs(gap.X) < InSight && isLevel && heldUp < HeldUpFor) {
				WalkTo(player.Center.X);
			}
			else if (lookTimer <= 0 && IsOnFirmGround) {
				SeekLeader(village, player);
			}
			else if (lookTimer > LookAgainAfter || Math.Abs(gap.X) <= FollowDistance) {
				StandStill();
				StopWalking();
			}
			else {
				WalkTo(player.Center.X);
			}
			return true;
		}

#if DEBUG
		public static readonly List<string> SeekLog = new();

		public bool IsOnCourseForTest => IsOnCourse;
#endif

		private Point FeetTile => new((int)(NPC.Center.X / 16), (int)((NPC.Bottom.Y - 1) / 16));

		private bool IsOnFirmGround => NPC.velocity.Y == 0 && !IsOnCourse || WorldGen.InWorld(FeetTile.X, FeetTile.Y, 60) && (CavePaths.HasFloor(FeetTile.X, FeetTile.Y) || Main.tile[FeetTile.X, FeetTile.Y].LiquidAmount > 0);

		/// <summary>Where a player stands, or the ground beneath one in the air.</summary>
		private static Point Whereabouts(Player player)
		{
			var feet = new Point((int)(player.Center.X / 16), (int)((player.Bottom.Y - 1) / 16));
			for (int y = feet.Y; y < feet.Y + 80 && WorldGen.InWorld(feet.X, y, 60); y++) {
				if (CavePaths.HasFloor(feet.X, y))
					return new Point(feet.X, y);
			}
			return feet;
		}

		/// <summary>Starts looking for the way to the player.</summary>
		private void SeekLeader(VillageState village, Player player)
		{
			sought = Whereabouts(player);
			heldUp = 0;
			lookTimer = LookAgainAfter;
			search = new CavePaths.Search(FeetTile, sought);
			searchFromHome = null;
			ConsiderWay(village);
		}

		/// <summary>Sets off once the way is found. Goes home by magic mirror first if that is quicker.</summary>
		private void ConsiderWay(VillageState village)
		{
			if (searchFromHome == null && !search.Continue(village, NodesPerTick))
				return;
			Point here = FeetTile, goal = sought;
			(bool isComplete, int length) = (search.IsComplete, search.Length);
			Rectangle hall = Middle(village.Hall.Area);
			var home = new Point(hall.Center.X, hall.Bottom - 2);
			int fromHome = Math.Abs(home.X - goal.X) + Math.Abs(home.Y - goal.Y);
			bool isAtHome = Math.Abs(home.X - here.X) + Math.Abs(home.Y - here.Y) < MirrorCost;
			if (mirrorDelay <= 0 && !isAtHome && (!isComplete || fromHome + MirrorCost < length)) {
				searchFromHome ??= new CavePaths.Search(home, goal);
				if (!searchFromHome.Continue(village, NodesPerTick))
					return;
				if (searchFromHome.IsComplete && (!isComplete || searchFromHome.Length + MirrorCost < length)) {
					search = searchFromHome = null;
					mirrorDelay = MirrorDelay;
					lookTimer = 0;
					LeaveCourse();
					UseMirror(hall);
					return;
				}
			}
			List<Point> way = search.Way();
			int seen = search.Seen;
			search = searchFromHome = null;
			Point end = way[^1];
#if DEBUG
			SeekLog.Add($"{here}>{goal} {(isComplete ? "whole" : "part")} {length} to {end} seen {seen}");
#endif
			int gained = Math.Abs(here.X - goal.X) + Math.Abs(here.Y - goal.Y) - Math.Abs(end.X - goal.X) - Math.Abs(end.Y - goal.Y);
			if (!isComplete && gained < 10) {
				// Nothing for it but to wait for the player to come out, or for a way to open.
				LeaveCourse();
				lookTimer = TryAgainAfter;
				if (!hasSaidLost)
					SayLost();
				hasSaidLost = true;
				return;
			}
			if (way.Count < 2)
				return;
			SetCourse(way);
			Follow(way.Select(p => new Vector2(p.X * 16 + 8, (p.Y + 1) * 16)).ToList());
		}

		/// <summary>Called with every step of the way before setting off after a player.</summary>
		protected virtual void SetCourse(List<Point> way) { }

		protected virtual void SayLost() { }

		/// <summary>True even while the boss cannot be hurt, as when one teleports.</summary>
		protected static bool IsBossAbout()
		{
			foreach (NPC npc in Main.ActiveNPCs) {
				if (!npc.friendly && BossHunt.IsBoss(npc))
					return true;
			}
			return false;
		}
	}
}
