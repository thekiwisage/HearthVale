using System.ComponentModel;
using Terraria.ModLoader.Config;

namespace HearthVale.Common.Talk
{
	/// <summary>How the adventurers take part in the chat.</summary>
	public class TalkConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		[DefaultValue(true)]
		public bool AnswerInChat;

		[DefaultValue(true)]
		public bool UseLanguageModel;

		// Empty for the usual place. See LocalModel.Folder.
		[DefaultValue("")]
		public string ModelFolder;
	}
}