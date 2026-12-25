using System;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;

namespace HearthVale.Content.NPCs
{
	public abstract partial class Villager
	{
		private const float FollowDistance = 5 * 16;
		private const float KeepUpDistance = 25 * 16;
		private const float CatchUpDistance = 50 * 16;
		private const float CatchUpHeight = 14 * 16;
		private const int CatchUpDelay = 90;
		private const int LandMargin = 30;

		private int leader = -1;
		private int separated;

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
			separated = 0;
		}

		protected virtual void Dismiss(VillageState village)
		{
			leader = -1;
			// From far away, assume they find their own way back.
			if (!new Roads.Walk(village).IsBeside((int)(NPC.Center.X / 16), (int)(NPC.Bottom.Y / 16)))
				MoveTo(Middle(village.Hall.Area));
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
				return true;
			}

			Vector2 gap = player.Bottom - NPC.Bottom;
			separated = Math.Abs(gap.Y) > CatchUpHeight ? separated + 1 : 0;
			if (gap.Length() > CatchUpDistance || separated > CatchUpDelay || stuckTimer > CatchUpDelay) {
				separated = stuckTimer = 0;
				MoveTo(new Rectangle((int)(player.Bottom.X / 16), (int)(player.Bottom.Y / 16), 1, 1));
			}
			else if (Math.Abs(gap.X) > FollowDistance) {
				WalkTo(player.Center.X);
			}
			else {
				StandStill();
				StopWalking();
			}
			return true;
		}

		/// <summary>True for a player on the village's own land, above ground.</summary>
		protected static bool IsOnVillageLand(VillageState village, Player player)
		{
			Point at = player.Center.ToTileCoordinates();
			return at.X > village.Left - LandMargin && at.X < village.Right + LandMargin && Math.Abs(at.Y - village.Hall.GroundY) < LandMargin * 2;
		}

		protected bool IsBossAbout()
		{
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.boss && npc.CanBeChasedBy(NPC))
					return true;
			}
			return false;
		}
	}
}
