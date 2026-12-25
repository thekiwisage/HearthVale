using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace HearthVale.Common.Villages
{
	/// <summary>
	/// A platform is only a thin plank at the top of its tile, which leaves a gap above a post that fills the tile below.
	/// This draws the post on up behind the plank. Nothing in the world changes.
	/// </summary>
	public class PostTops : GlobalTile
	{
		// The rows of a tile below the plank, or below the middle of a stair.
		private const int From = 6;

		// How far down the top edge of a post is outlined.
		private const int Outline = 4;

		public override bool PreDraw(int i, int j, int type, SpriteBatch spriteBatch)
		{
			if (type != TileID.Platforms || VillageSystem.Village is not VillageState village)
				return true;
			Tile post = Main.tile[i, j + 1];
			if (!post.HasTile || post.TileType != TileID.WoodenBeam || village.IsPlayerPlaced(i, j + 1))
				return true;

			Vector2 offset = Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange);
			Vector2 position = new Vector2(i * 16, j * 16 + From) - Main.screenPosition.Floor() + offset;
			// A post taller than one tile has no outline across its second tile, which can cover the one across its first.
			Tile middle = Main.tile[i, j + 2];
			bool isTall = middle.HasTile && middle.TileType == TileID.WoodenBeam;
			Rectangle source = isTall ? new Rectangle(middle.TileFrameX, middle.TileFrameY, 16, 16 - From + Outline) : new Rectangle(post.TileFrameX, post.TileFrameY + From, 16, 16 - From);
			if (post.IsTileInvisible && !Main.LocalPlayer.CanSeeInvisibleBlocks)
				return true;
			spriteBatch.Draw(Main.instance.TilesRenderer.GetTileDrawTexture(post, i, j + 1), position, source, post.IsTileFullbright ? Color.White : Lighting.GetColor(i, j));
			return true;
		}
	}
}
