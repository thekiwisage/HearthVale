using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HearthVale.Common.Quests;
using HearthVale.Common.Villages;
using HearthVale.Content.NPCs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.Chat.Commands;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace HearthVale.Common.Talk
{
	/// <summary>
	/// Lets adventurers answer in the chat from wherever they are, as another player would. A language model on this computer
	/// writes what they say. Without one, they still understand the commonest questions and requests.
	/// </summary>
	public class Conversation : ModSystem
	{
		private const string Nothing = "nothing", Come = "come_to_player", GoHome = "go_home", Fight = "challenge_boss";
		private const int LongestMessage = 400;
		private const int LongestLine = 110;
		// A second sentence is only worth having if both are short.
		private const int LongestPair = 75;
		private const int LinesRecalled = 6;
		private const int MostWaiting = 3;
		private const int MostEvents = 6;

		private static readonly Regex AsksToCome = new(@"\b(come (here|with|to me|along|over|back|help|join|fight)|follow me|join me|with me|help me|come on)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksToLeave = new(@"\b(go home|head home|go back home|stop following|leave me|stay (here|there|home)|dismissed)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksToFight = new(@"\b(fight|boss|challenge|battle|summon|take on|kill|beat)\b", RegexOptions.IgnoreCase);
		// Talk of a fight that is not a call to one.
		private static readonly Regex OnlyWonders = new(@"\b(how|what|which|when|why|who|did|does|have you|had)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfTasks = new(@"\b(reeve|quests?|tasks?|jobs?|errands?|chores?|work|village|help|cottage|build(ing)?|what (can|should|do) (i|we)|to do)\b", RegexOptions.IgnoreCase);
		private static readonly Regex Denies = new(@"\b(don'?t|do not|not|never|no need|can'?t|won'?t)\b", RegexOptions.IgnoreCase);
		// Said only to round off. Nobody answers these with a speech.
		private static readonly Regex OnlyNods = new(@"^\W*((yeah|yea|yep|yes|ok|okay|k|kk|alright|aight|sure|cool|nice|awesome|great|good|thanks?|thank you|thx|ty|lol|lmao|haha|gg|got it|i got it|sounds good|right|true|no worries|np|nvm|never ?mind|uh|um|oh|well|man|dude|bro)\W*)+$", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfHealth = new(@"\b(health|hp|hurt|ok(ay)?\?|alive|heal|injured|are you (ok|okay|good|alright))\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfGoods = new(@"\b(carry(ing)?|found|find|finds|loot|have|got|bring|brought|inventory|bag|treasure|chests?)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfArms = new(@"\b(weapons?|swords?|bows?|gear|armou?r|equipped|fight with|using|use|damage)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfStanding = new(@"\b(reputation|standing|rank|trust|like me|friends?|kin)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfStores = new(@"\b(wood|stone|food|storehouse|storage|stock|suppl(y|ies)|materials?|resources?)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfSmith = new(@"\b(smith|blacksmith|ore|ores|bars?|pickaxe|need|needs|missing|help|what (can|should|do) (i|we)|next|to do)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfNews = new(@"\b(news|lately|happen(ed|ing)?|new|today|miss(ed)?|going on)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksOfPeople = new(@"\b(who|who'?s|whos|villagers?|people|names?|everyone|reeve|mason|farmer|guards?|woodcutter|quarrier|trader|blacksmith|smith|priest|adventurers?)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksWhere = new(@"\bwhere\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksWhat = new(@"\b(doing|up to|busy|how are|how's|hows|what's up|whats up|sup)\b", RegexOptions.IgnoreCase);
		private static readonly Regex AsksNeed = new(@"\b(need|needs|want|looking for|bring you|get you)\b", RegexOptions.IgnoreCase);
		private static readonly Regex ItemTag = new(@"\[i(?:/[^:\]]*)?:(\d+)\]");

		private readonly record struct Message(int Player, string PlayerName, int Villager, string Text);

		private readonly Queue<Message> waiting = new();
		private Message current;
		// First what the message asks for, then, once that is done, what to say about it.
		private Task<string> thinking;
		private string choice;
		private string stockLine;
		private CancellationTokenSource leaving = new();
		private bool hasStarted;
		private bool hasTriedToStart;
		// Whoever was last spoken to goes on being the one addressed.
		private int listener = -1;

		private static readonly List<string> Events = new();

#if DEBUG
		/// <summary>Everything said, for tests.</summary>
		public static readonly List<string> Said = new();
		public static string LastPrompt { get; private set; }
		public static string LastChoice { get; set; }
#endif

		private static TalkConfig Config => ModContent.GetInstance<TalkConfig>();

		public override void Load() => On_ChatCommandProcessor.ProcessIncomingMessage += Overhear;

		public override void Unload() => LocalModel.Stop(wait: true);

		public override void OnWorldUnload()
		{
			leaving.Cancel();
			leaving = new CancellationTokenSource();
			waiting.Clear();
			thinking = null;
			choice = null;
			hasStarted = false;
			listener = -1;
			Events.Clear();
			LocalModel.Stop();
		}

		/// <summary>Remembers something the village announced, so that it can come up in conversation.</summary>
		public static void Note(string text)
		{
			Events.Add(Plain(text));
			if (Events.Count > MostEvents)
				Events.RemoveAt(0);
		}

		private static void Overhear(On_ChatCommandProcessor.orig_ProcessIncomingMessage orig, ChatCommandProcessor self, ChatMessage message, int clientId)
		{
			// Commands such as /roll are not addressed to anybody.
			bool isSpeech = message.CommandId.Equals(ChatCommandId.FromType<SayChatCommand>()) && !message.Text.StartsWith('/');
			string text = message.Text;
			orig(self, message, clientId);
			if (isSpeech && Main.netMode != NetmodeID.MultiplayerClient && Config?.AnswerInChat != false)
				ModContent.GetInstance<Conversation>().Hear(clientId, text);
		}

		private void Hear(int player, string text)
		{
			text = Plain(text).Trim();
			if (VillageSystem.Village is not VillageState village || text.Length == 0 || waiting.Count >= MostWaiting)
				return;
			List<VillagerRecord> present = village.Villagers.Where(v => v.Alive && VillageSystem.FindNpc(v.Id)?.ModNPC is Adventurer).ToList();
			VillagerRecord addressed = present.FirstOrDefault(v => Regex.IsMatch(text, $@"\b{Regex.Escape(v.Name)}\b", RegexOptions.IgnoreCase))
				?? present.FirstOrDefault(v => v.Id == listener) ?? present.FirstOrDefault();
			if (addressed == null)
				return;
			listener = addressed.Id;
			waiting.Enqueue(new Message(player, Main.player[player].name, addressed.Id, text[..Math.Min(text.Length, LongestMessage)]));
		}

#if DEBUG
		public static readonly List<string> Failures = new();
#endif

		public override void PostUpdateWorld()
		{
			if (VillageSystem.Village is not VillageState village || Main.netMode == NetmodeID.MultiplayerClient)
				return;
			if (!hasStarted) {
				hasStarted = true;
				if (Config?.AnswerInChat != false && Config?.UseLanguageModel != false && village.Villagers.Any(v => v.Profession == Profession.Adventurer))
					StartModel();
			}

			if (thinking != null) {
				if (!thinking.IsCompleted)
					return;
				Task<string> done = thinking;
				thinking = null;
				if (!done.IsCompletedSuccessfully) {
					string reason = done.Exception?.InnerException?.Message ?? "it took too long";
					Mod.Logger.Warn("The language model gave no answer: " + reason);
#if DEBUG
					Failures.Add(reason);
#endif
				}
				if (choice == null && done.IsCompletedSuccessfully) {
					Respond(village, done.Result);
					return;
				}
				string line = done.IsCompletedSuccessfully ? done.Result : null;
				bool hasChosen = choice != null;
				choice = null;
				FinishAnswer(village, line, hasChosen);
			}
			if (waiting.Count == 0)
				return;
			if (Config?.UseLanguageModel != false && !LocalModel.IsRunning && !hasTriedToStart) {
				hasTriedToStart = true;
				StartModel();
			}
			// Better to answer properly in a moment than at once with a stock line.
			if (LocalModel.IsStarting)
				return;
			hasTriedToStart = false;
			current = waiting.Dequeue();
			if (Config?.UseLanguageModel == false || !LocalModel.IsRunning || Speaker(village, current) is not (VillagerRecord record, Adventurer)) {
				AnswerPlainly(village, current);
				return;
			}
			string before = LastLine(record), text = current.Text;
			if (OnlyNods.IsMatch(text) && !(before != null && before.EndsWith('?'))) {
				bool isThanked = Regex.IsMatch(text, @"\b(thank|thanks|thx|ty)", RegexOptions.IgnoreCase);
				Reply(record, current, VillageSystem.Text($"Talk.{(isThanked ? "Thanked" : "Nod")}.{Main.rand.Next(4)}"));
#if DEBUG
				LastChoice = Nothing;
#endif
				return;
			}
			// What is said plainly needs no guessing.
			if (Plainly(text) is string wanted) {
				Respond(village, wanted);
				return;
			}
			CancellationToken cancel = leaving.Token;
			thinking = Task.Run(() => LocalModel.Sort(Sorting, before == null ? $"{text} =" : $"Companion: {before}\nPlayer: {text} =", new[] { Nothing, Come, GoHome, Fight }, cancel));
		}

		private static string Plainly(string text)
		{
			if (OnlyWonders.IsMatch(text) || Denies.IsMatch(text))
				return null;
			return AsksToLeave.IsMatch(text) ? GoHome : AsksToCome.IsMatch(text) ? Come : null;
		}

		/// <summary>Does what the message was found to ask for, then thinks of what to say about it.</summary>
		private void Respond(VillageState village, string wanted)
		{
#if DEBUG
			LastChoice = wanted;
#endif
			if (Speaker(village, current) is not (VillagerRecord record, Adventurer adventurer))
				return;
			// A model may misunderstand, and a boss is not something to be surprised by.
			if (wanted == Fight && !MayMeanFight(village, record, current.Text))
				wanted = Nothing;
			string outcome = "";
			stockLine = null;
			switch (wanted) {
				case Come:
					bool wasFollowing = adventurer.IsFollowing;
					if (adventurer.GoWith(village, current.Player) is string refusal) {
						Reply(record, current, refusal);
						return;
					}
					outcome = wasFollowing ? "The player wants you with them. You already are, and you stay by them." : "The player wants you with them. You agree and are setting off to them now.";
					stockLine = VillageSystem.Text("Village.Joined");
					break;
				case GoHome:
					outcome = adventurer.IsFollowing ? "The player sends you off. You agree and are leaving for the village now." : "The player sends you off, but you were not with them. You leave them be.";
					stockLine = VillageSystem.Text(adventurer.IsFollowing ? "Village.Dismissed" : "Talk.NotFollowing");
					adventurer.HeadHome(village);
					break;
				case Fight:
					// Where and when a boss can be met has to be told exactly.
					string answer = Plain(BossHunt.Challenge(village, Main.player[current.Player]));
					// Asked for one in particular, there is no need to go through them all.
					if (BossHunt.Current == null && !village.IsRecovering && BossHunt.Willing(village).Find(b => b.Name.Split(' ').Any(w => w.Length > 2 && !w.Equals("the", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(current.Text, $@"\b{Regex.Escape(w)}\b", RegexOptions.IgnoreCase))) is Boss asked)
						answer = VillageSystem.Text("Talk.NotHere", asked.When);
					Reply(record, current, answer);
					return;
			}
			if (wanted == Nothing)
				outcome = "You are staying at what you do. Do not say that you are coming or going anywhere.";
			choice = wanted;
			string character = Character(record, current.PlayerName);
			// Only the latest, and nothing long-winded: a small model goes on in whatever manner it began.
			var talk = record.Talk.Select(Unpack).Where(t => t.IsPlayer || t.Text.Length <= LongestLine).TakeLast(LinesRecalled).ToList();
			// What is true right now comes last, so that the rest need not be read again every time.
			talk.Add((true, $"({Situation(village, adventurer, Main.player[current.Player], current.Text)}{outcome})\n{current.PlayerName} says: {current.Text}"));
#if DEBUG
			LastPrompt = character + "\n\n" + string.Join("\n", talk.Select(t => (t.IsPlayer ? "> " : "< ") + t.Text));
#endif
			talk = TakeTurns(talk);
			CancellationToken cancel = leaving.Token;
			thinking = Task.Run(() => LocalModel.Speak(character, talk, cancel));
		}

		/// <param name="line">What the model came up with, or null.</param>
		/// <param name="hasChosen">Whether what was asked for has been done already.</param>
		private void FinishAnswer(VillageState village, string line, bool hasChosen)
		{
			if (Speaker(village, current) is not (VillagerRecord record, Adventurer))
				return;
			line = line == null ? "" : Tidy(line, record.Name);
			if (line.Length == 0 && hasChosen)
				line = stockLine ?? "";
			if (line.Length > 0)
				Reply(record, current, line);
			else
				AnswerPlainly(village, current, mayAct: !hasChosen);
		}

		private static void Reply(VillagerRecord record, Message message, string line)
		{
			Say(record, line);
			record.Remember(true, $"{message.PlayerName} says: {message.Text}");
			record.Remember(false, line);
		}

		/// <summary>Has an adventurer say something of their own accord.</summary>
		public static void SayTo(int villager, string line)
		{
			if (VillageSystem.Village?.Find(villager) is VillagerRecord record)
				Say(record, line);
		}

		private static string LastLine(VillagerRecord record) => record.Talk.Count > 0 && Unpack(record.Talk[^1]) is (false, string line) ? line : null;

		/// <summary>Whether a message could be a call to fight a boss: it speaks of a fight, or briefly answers someone who did.</summary>
		private static bool MayMeanFight(VillageState village, VillagerRecord record, string text)
		{
			return !OnlyWonders.IsMatch(text) && (SpeaksOfFight(village, text) || text.Split(' ').Length <= 4 && LastLine(record) is string before && SpeaksOfFight(village, before));
		}

		private static bool SpeaksOfFight(VillageState village, string text) => Regex.IsMatch(text, @"\bboss(es)?\b", RegexOptions.IgnoreCase) || AsksToFight.IsMatch(text) || BossNames(village).Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

		private static IEnumerable<string> BossNames(VillageState village) =>
			BossHunt.Willing(village).SelectMany(b => b.Name.Split(' ')).Where(w => w.Length > 2 && !w.Equals("the", StringComparison.OrdinalIgnoreCase)).Distinct();
		private void StartModel()
		{
#if DEBUG
			// Test worlds run many at a time.
			if (Environment.GetEnvironmentVariable("HEARTHVALE_SELFTEST") != null)
				return;
#endif
			LocalModel.Start(text => Mod.Logger.Info(text));
		}

		/// <summary>Whoever was spoken to, unless they have died since.</summary>
		private static (VillagerRecord, Adventurer)? Speaker(VillageState village, Message message) =>
			village.Find(message.Villager) is { Alive: true } record && VillageSystem.FindNpc(record.Id)?.ModNPC is Adventurer adventurer && Main.player[message.Player].active ? (record, adventurer) : null;

		/// <summary>Answers without a language model.</summary>
		private static void AnswerPlainly(VillageState village, Message message, bool mayAct = true)
		{
			if (Speaker(village, message) is not (VillagerRecord record, Adventurer adventurer))
				return;
			string text = message.Text;
			Player player = Main.player[message.Player];
			string line;
			if (mayAct && AsksToLeave.IsMatch(text)) {
				line = VillageSystem.Text(adventurer.IsFollowing ? "Village.Dismissed" : "Talk.NotFollowing");
				adventurer.HeadHome(village);
			}
			else if (mayAct && AsksToCome.IsMatch(text)) {
				line = adventurer.GoWith(village, message.Player) ?? VillageSystem.Text("Village.Joined");
			}
			else if (mayAct && AsksToFight.IsMatch(text)) {
				line = Plain(BossHunt.Challenge(village, player, mayStart: CallsForFight(village, text)));
			}
			else if (AsksWhere.IsMatch(text)) {
				line = VillageSystem.Text("Talk.Where", Bearing(adventurer.NPC, player), Plain(adventurer.DescribeActivity()).Trim('(', ')'));
			}
			else if (AsksWhat.IsMatch(text)) {
				line = Plain(adventurer.DescribeActivity()).Trim('(', ')');
			}
			else if (AsksNeed.IsMatch(text)) {
				line = Outfitting.FirstNeed(village) is { Length: > 0 } need ? VillageSystem.Text("Talk.Need", Plain(need)) : VillageSystem.Text("Talk.NoNeed");
			}
			else {
				line = VillageSystem.Text("Talk.Hello", message.PlayerName);
			}
			Say(record, line);
		}

		/// <summary>Whether a player plainly wants a boss fight now, such as "let us fight the Eye", and is not only talking about one.</summary>
		private static bool CallsForFight(VillageState village, string text)
		{
			var names = BossNames(village).Append("boss");
			return !text.Contains('?') && !OnlyWonders.IsMatch(text)
				&& Regex.IsMatch(text, $@"\b(challenge|fight|summon|take on|battle)\s+((the|a|this|that|next|another)\s+)*({string.Join("|", names.Select(Regex.Escape))})\b", RegexOptions.IgnoreCase);
		}

		/// <summary>Some models insist that the two sides take turns, starting with the player.</summary>
		private static List<(bool IsPlayer, string Text)> TakeTurns(IEnumerable<(bool IsPlayer, string Text)> talk)
		{
			var turns = new List<(bool IsPlayer, string Text)>();
			foreach (var line in talk.SkipWhile(t => !t.IsPlayer)) {
				if (turns.Count > 0 && turns[^1].IsPlayer == line.IsPlayer)
					turns[^1] = (line.IsPlayer, turns[^1].Text + "\n" + line.Text);
				else
					turns.Add(line);
			}
			return turns;
		}

		private static void Say(VillagerRecord record, string line)
		{
			string text = $"<{record.Name}> {line}";
#if DEBUG
			Said.Add(text);
#endif
			if (Main.netMode == NetmodeID.Server)
				ChatHelper.BroadcastChatMessage(NetworkText.FromLiteral(text), Color.White);
			else
				Main.NewText(text, Color.White);
		}

		private static (bool IsPlayer, string Text) Unpack(string line) => (line[0] == '>', line[1..]);

		/// <summary>Leaves only what somebody would type: one line, without names in front or anything the chat would turn into a picture.</summary>
		private static string Tidy(string text, string name)
		{
			// What it was told in parentheses is not for repeating.
			text = Regex.Replace(Plain(text ?? ""), @"\([^)]*(\)|$)", " ");
			text = Regex.Replace(text, @"\s+", " ").Trim().Trim('"');
			text = Regex.Replace(text, $@"^<?{Regex.Escape(name)}>?( says)?:\s*", "", RegexOptions.IgnoreCase);
			// One sentence, or two if they are short.
			string[] sentences = Regex.Split(text, @"(?<=[.!?])\s+(?=\S)");
			if (sentences.Length > 1)
				text = sentences[0].Length + sentences[1].Length < LongestPair ? sentences[0] + " " + sentences[1] : sentences[0];
			if (text.Length <= LongestLine)
				return text;
			int end = text.LastIndexOfAny(new[] { ',', ';', ' ' }, LongestLine - 1);
			return text[..(end > 0 ? end : LongestLine)].Trim();
		}

		/// <summary>Writes out item pictures as names and drops the brackets the chat gives a meaning to.</summary>
		private static string Plain(string text) =>
			ItemTag.Replace(text.Replace("] [i", "], [i"), m => int.TryParse(m.Groups[1].Value, out int type) && type > 0 && type < ItemLoader.ItemCount ? Lang.GetItemNameValue(type) : "").Replace('[', '(').Replace(']', ')');

		private static string Character(VillagerRecord record, string player) =>
			$"You are {record.Name}, playing Terraria with your friend {player}. You are an adventurer from the Norman village of Hearthvale: you explore caves, bring back loot and fight monsters.\n"
				+ $"You are typing in the game chat. Write like a relaxed friend who is busy playing: one short sentence, usually under twelve words. Plain modern words. No speeches, no old-fashioned talk, no boasting, no pet names.\n"
				+ $"Answer exactly what {player} said and then stop. Do not add news, reminders, plans or advice that nobody asked for.\n"
				+ $"Things you know come in parentheses before a message. They are true, and numbers are exact. If you are asked for something that is not there, say you don't know. Never make things up.\n"
				+ $"If {player} complains about how you talk, just say sorry and do better.\n\n"
				+ "This is how you sound:\n"
				+ "hey -> hey, what's up?\n"
				+ "what are you doing -> just got back from a cave, sorting my stuff\n"
				+ "how do I beat the twins -> not sure, never fought them\n"
				+ "what should I do next -> the reeve wants 30 wood, start there\n"
				+ "I just built a boat -> nice, does it float?\n"
				+ "this cave is huge -> yeah, easy to get lost in there\n"
				+ "where do I find a jungle temple -> no idea, never found one\n"
				+ "can you come here -> on my way\n"
				+ "you talk too much -> my bad, keeping it short";
		// Asked before anything is said. A small model does far better at one thing at a time, and with examples.
		private const string Sorting = "Sort what a player types to their adventurer companion in a game. Answer with one word. What the companion said just before may come first; use it to understand a short answer such as yes or no.\n"
			+ Come + ": asks the companion to come, follow, help, or go somewhere or hunt monsters together.\n"
			+ GoHome + ": sends the companion away, or says they are done for the day.\n"
			+ Fight + ": calls for a boss fight to begin now.\n"
			+ Nothing + ": anything else: greetings, remarks, stories, thanks, insults, and all questions about facts, places, monsters or bosses.\n\n"
			+ "hey there = " + Nothing + "\nhelp, skeletons! = " + Come + "\ncan you help me out here? = " + Come + "\nwant to go mining? = " + Come + "\ncome to the desert with me = " + Come
			+ "\nthats all, you can go now = " + GoHome + "\nyeah i got it thanks = " + Nothing + "\ncan you come over to me? = " + Come + "\nstop talking so much = " + Nothing + "\nleave me be = " + GoHome + "\nlets take down the boss = " + Fight + "\nsummon the twins = " + Fight
			+ "\nwhich boss is next? = " + Nothing + "\nwe could try a boss some day = " + Nothing + "\nhow do I kill it? = " + Nothing + "\nI killed a slime = " + Nothing + "\nthat bat nearly got me = " + Nothing
			+ "\nwhere are you? = " + Nothing + "\nI went to bed = " + Nothing + "\nI went back to base and rested = " + Nothing
			+ "\nCompanion: Shall I come along?\nPlayer: sure = " + Come + "\nCompanion: Shall I come along?\nPlayer: nah = " + Nothing + "\nCompanion: Ready to face the boss?\nPlayer: yes, now = " + Fight
			+ "\nCompanion: Fine day for a hunt.\nPlayer: true = " + Nothing + "\nCompanion: We are short of stone.\nPlayer: alright, I will get some = " + Nothing;
		/// <summary>What the adventurer knows. A small model brings up whatever it is told, so some things are only told when they matter.</summary>
		private static string Situation(VillageState village, Adventurer adventurer, Player player, string text)
		{
			NPC npc = adventurer.NPC;
			var facts = new StringBuilder();
			void Fact(string fact) => facts.Append(fact.TrimEnd('.', '!', ' ')).Append(". ");
			if (OnlyNods.IsMatch(text))
				return "";
			if (AsksWhat.IsMatch(text) || AsksWhere.IsMatch(text) || AsksOfNews.IsMatch(text))
				Fact($"Right now: {Plain(adventurer.DescribeActivity()).Trim('(', ')')}");
			if (AsksWhere.IsMatch(text))
				Fact($"You are {BearingFromPlayer(npc, player)}{(npc.Center.Y / 16 > Main.worldSurface ? ", underground" : "")}");
			if (AsksOfHealth.IsMatch(text))
				Fact($"Your health is {npc.life * 100 / npc.lifeMax}%");
			if (AsksOfGoods.IsMatch(text))
				Fact(Plain(adventurer.Haul) is { Length: > 0 } haul ? $"You are carrying {haul}" : "You are carrying nothing worth mentioning");
			if (AsksOfArms.IsMatch(text) && Regex.IsMatch(text, @"\b(you|your|ur|u)\b", RegexOptions.IgnoreCase))
				Fact($"You fight with {Plain(adventurer.Arms)}");
			if (AsksOfStanding.IsMatch(text))
				Fact($"The village's opinion of the player, from Outlaw at worst to Kin at best, is \"{Reputation.RankName(Reputation.RankOf(village))}\"");
			if (AsksOfStores.IsMatch(text))
				Fact($"The storehouse holds {village[Good.Wood]} wood, {village[Good.Stone]} stone and {village[Good.Food]} food");
			if (AsksOfTasks.IsMatch(text) || AsksOfNews.IsMatch(text))
				Fact(village.Site is Building site ? $"The village is building a {VillageSystem.BuildingName(site.Plan)}" : village.NextPlan is Blueprint plan ? $"The village is saving up for a {VillageSystem.BuildingName(plan.Key)}" : "The village has finished all its buildings");
			if (AsksOfSmith.IsMatch(text) && Outfitting.FirstNeed(village) is { Length: > 0 } need)
				Fact($"The smith needs {Plain(need)}");
			if (AsksOfTasks.IsMatch(text) && village.Quests.Story is Quest quest)
				Fact($"The reeve's task for the player: {Plain(quest.Offer)}");
			if (AsksOfPeople.IsMatch(text))
				Fact("Who lives here: " + string.Join(", ", village.Villagers.Where(v => v.Alive && v.Id != adventurer.VillagerId).Select(v => $"{v.Name} the {VillageSystem.ProfessionName(v.Profession).ToLower()}")));
			List<Boss> bosses = BossHunt.Willing(village);
			if (SpeaksOfFight(village, text))
				Fact(village.IsRecovering ? $"You all need {village.RestedOn - village.Day} more days of rest before another boss" : bosses.Count > 0 ? $"You are ready to challenge {string.Join(", ", bosses.Select(b => $"{b.Name} ({b.When.TrimEnd('.')})"))}" : "You are not ready for any boss yet");
			if (Raids.IsOn && !OnlyNods.IsMatch(text))
				Fact("Raiders are attacking the village right now");
			else if (village.IsRaidTonight && village.HasWarned && (AsksOfNews.IsMatch(text) || AsksOfTasks.IsMatch(text)))
				Fact("Raiders will attack the village tonight, so the player should be there to help");
			if (AsksOfNews.IsMatch(text) && Events.Count > 0)
				Fact("Latest news: " + string.Join(" / ", Events.TakeLast(2)));
			return facts.ToString();
		}
		/// <summary>The same as <see cref="Bearing"/>, for the model, to whom "you" is the adventurer.</summary>
		private static string BearingFromPlayer(NPC npc, Player player)
		{
			int across = (int)(npc.Center.X - player.Center.X) / 16, down = (int)(npc.Center.Y - player.Center.Y) / 16;
			if (Math.Abs(across) < 15 && Math.Abs(down) < 15)
				return "right beside the player";
			var parts = new List<string>();
			if (Math.Abs(across) >= 15)
				parts.Add($"{Math.Abs(across)} tiles to the {(across < 0 ? "left" : "right")} of the player");
			if (Math.Abs(down) >= 15)
				parts.Add($"{Math.Abs(down)} tiles {(down < 0 ? "higher up" : "deeper")} than the player");
			return string.Join(" and ", parts);
		}

		/// <summary>Where someone is, as seen by the player.</summary>
		private static string Bearing(NPC npc, Player player)
		{
			int across = (int)(npc.Center.X - player.Center.X) / 16, down = (int)(npc.Center.Y - player.Center.Y) / 16;
			if (Math.Abs(across) < 15 && Math.Abs(down) < 15)
				return VillageSystem.Text("Talk.Beside");
			var parts = new List<string>();
			if (Math.Abs(across) >= 15)
				parts.Add(VillageSystem.Text(across < 0 ? "Talk.Left" : "Talk.Right", Math.Abs(across)));
			if (Math.Abs(down) >= 15)
				parts.Add(VillageSystem.Text(down < 0 ? "Talk.Above" : "Talk.Below", Math.Abs(down)));
			return string.Join(VillageSystem.Text("Talk.And"), parts);
		}
	}
}