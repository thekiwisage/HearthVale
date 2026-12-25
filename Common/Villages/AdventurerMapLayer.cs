using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;

namespace HearthVale.Common.Villages
{
	/// <summary>Shows where the adventurers are on the full map, the minimap and the map overlay, wherever they have gone.</summary>
	public class AdventurerMapLayer : ModMapLayer
	{
		private const float HoverScale = 1.3f;

		private static Asset<Texture2D> icon;

		public override void Load() => icon = ModContent.Request<Texture2D>("HearthVale/Content/NPCs/AdventurerMapIcon");

		public override void Unload() => icon = null;

		public override void Draw(ref MapOverlayDrawContext context, ref string text)
		{
			int type = ModContent.NPCType<Adventurer>();
			foreach (NPC npc in Main.ActiveNPCs) {
				if (npc.type != type)
					continue;
				// The art faces left, so turn it to face the way they are going.
				SpriteEffects flip = npc.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
				var result = context.Draw(icon.Value, npc.Center / 16f, Color.White, new SpriteFrame(1, 1), 1f, HoverScale, Alignment.Center, flip);
				if (result.IsMouseOver)
					text = npc.GivenName is { Length: > 0 } name ? $"{name} ({npc.TypeName})" : npc.TypeName;
			}
		}
	}
}
