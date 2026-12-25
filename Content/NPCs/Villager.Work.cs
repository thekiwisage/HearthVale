using System;
using System.Collections.Generic;
using System.Linq;
using HearthVale.Common.Villages;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;

namespace HearthVale.Content.NPCs
{
	public enum Activity
	{
		Idle,
		Resting,
		Traveling,
		Working,
		Collecting,
		Hauling,
		Fighting,
		GoingHome,
		Sleeping,
		OnWatch,
		Exploring,
		Returning,
		Following
	}

	/// <summary>One piece of work at one place.</summary>
	public class Job
	{
		public Rectangle Place;
		public int Ticks = 600;

		/// <summary>Something to face while working.</summary>
		public Point? Target;

		/// <summary>Runs with every swing of the tool. Null for work done without one.</summary>
		public Action Strike;
		public Action Finish;
		public bool IsPickup;

		/// <summary>True once there is no point in finishing, as when someone else has done it.</summary>
		public Func<bool> IsMoot;

		/// <summary>What they say they are doing, as a key under Activities. Null for whatever their profession usually says.</summary>
		public string Says;

		/// <summary>The quarry this happens at the bottom of.</summary>
		public Quarry Quarry;

		/// <summary>The column of the causeway to stand in, for work beyond the foot of the quarry's stairs.</summary>
		public int? Column;
	}

	public abstract partial class Villager
	{
		private const int NothingToDoTime = 300;
		private const int GiveUpWorkAfter = 1200;
		private const int PickupAge = 300;
		private const float PickupPlayerDistance = 5 * 16;
		private const int PickupTime = 20;
		private const int PickupReach = 40;
		private const int Capacity = 100;
		/// <summary>From this time of day, people take in what they have.</summary>
		private const int LateInTheDay = 46000;

		public Activity Activity { get; protected set; }

		private Job job;
		private int progress;
		private int resting;
		private readonly int[] carried = new int[3];
		private readonly Dictionary<int, int> pack = new();
		private bool hauling;

		// Items knocked loose by this villager's own work, which nobody else has a claim to.
		private readonly HashSet<Item> harvest = new(ReferenceEqualityComparer.Instance);

		// Whether they are at a loose end rather than taking a break.
		private bool isIdle;

		/// <summary>True for someone on their way to, or at, a job in a quarry.</summary>
		protected bool IsDigging => job?.Quarry != null;

		/// <summary>Gatherers fill their arms before going to the storehouse. Everyone else drops things off as they find them.</summary>
		protected virtual bool IsGatherer => false;

		/// <summary>How many items make a trip to the storehouse worthwhile for a gatherer, if there is nothing more to pick up.</summary>
		protected virtual int ReturnsWith => 40;

		/// <summary>Length of the break between trips or tasks.</summary>
		protected virtual int RestTime => 600;

		/// <summary>The next thing to do, or null if there is nothing at the moment.</summary>
		protected abstract Job FindJob(VillageState village, VillagerRecord record);

		/// <summary>Whether this villager picks such an item up off the ground.</summary>
		protected virtual bool Collects(Item item) => false;

		protected void Carry(Good good, int count) => carried[(int)good] += count;

		protected void Carry(int item, int count) => pack[item] = pack.GetValueOrDefault(item) + count;

		/// <summary>Takes hold of something, counting it as one of the village's goods if it is one.</summary>
		protected void Take(int item, int count)
		{
			if (Economy.GoodFor(ContentSamples.ItemsByType[item]) is Good good)
				Carry(good, count * Economy.UnitsPerItem(good));
			else
				Carry(item, count);
		}

		/// <summary>Number of items in their arms.</summary>
		public int Burden => pack.Where(p => !IsCoin(p.Key)).Sum(p => p.Value) + Enum.GetValues<Good>().Sum(g => carried[(int)g] / Economy.UnitsPerItem(g));

		// Coins go in a purse, and take up no room.
		private static bool IsCoin(int type) => ContentSamples.ItemsByType[type].IsACoin;

		/// <summary>Takes everything out of the pack that does not come in stacks, such as weapons and accessories.</summary>
		protected List<int> TakeSingles()
		{
			var singles = new List<int>();
			foreach ((int type, int count) in pack.Where(p => ContentSamples.ItemsByType[p.Key].maxStack == 1).ToList()) {
				singles.AddRange(Enumerable.Repeat(type, count));
				pack.Remove(type);
			}
			return singles;
		}

		protected bool IsFull => Burden >= Capacity;

		/// <summary>What they are carrying, as chat icons.</summary>
		protected string CarriedList {
			get {
				var items = pack.OrderBy(p => IsCoin(p.Key) ? 2 : ContentSamples.ItemsByType[p.Key].maxStack == 1 ? 0 : 1).ThenByDescending(p => p.Value).Take(6).Select(p => (p.Key, p.Value)).ToList();
				if (carried[(int)Good.Stone] > 0)
					items.Add((ItemID.StoneBlock, carried[(int)Good.Stone]));
				return string.Join(" ", items.Select(i => $"[i/s{i.Item2}:{i.Item1}]"));
			}
		}

		/// <summary>Remembers whatever an action drops, so that all of it can be picked up at once.</summary>
		protected void ClaimDrops(Action action)
		{
			// By object, because a new item does not know its own index until it is first updated.
			var before = new HashSet<Item>(ReferenceEqualityComparer.Instance);
			foreach (Item item in Main.ActiveItems)
				before.Add(item);
			action();
			for (int i = 0; i < Main.maxItems; i++) {
				if (Main.item[i].active && !before.Contains(Main.item[i]))
					harvest.Add(Main.item[i]);
			}
		}

		private static bool IsLoose(Item item) => item.active && Array.IndexOf(Main.item, item) >= 0;

		private bool MayTake(Item item)
		{
			if (!Belongings.IsFree(item) || !Collects(item) || Economy.GoodFor(item) == null && VillageSystem.Village is VillageState village && Storehouse.Find(village) == null)
				return false;
			if (harvest.Contains(item))
				return true;
			// Somebody had this reforged.
			if (item.prefix != 0)
				return false;
			// Never from under a player's nose.
			if (item.timeSinceItemSpawned < PickupAge)
				return false;
			foreach (Player player in Main.ActivePlayers) {
				if (player.Distance(item.Center) < PickupPlayerDistance)
					return false;
			}
			return true;
		}

		/// <summary>Scoops up everything useful underfoot.</summary>
		private void GatherUnderfoot()
		{
			if (healTimer % 10 != 0)
				return;
			if (harvest.Count > 0)
				harvest.RemoveWhere(i => !IsLoose(i));
			if (IsFull)
				return;
			Rectangle reach = NPC.Hitbox;
			reach.Inflate(PickupReach, PickupReach / 2);
			foreach (Item item in Main.ActiveItems) {
				if (reach.Intersects(item.Hitbox) && MayTake(item))
					PickUp(item, item.type);
			}
		}

		/// <summary>Runs the working day. Returns where to walk to, or null to stay put.</summary>
		private Rectangle? WorkShift(VillageState village, VillagerRecord record)
		{
			if (shaft != null && (hauling || IsFull || job != null && job.Quarry != shaft)) {
				ClimbOut();
				return null;
			}
			if (IsOnCourse)
				return null;

			if (resting > 0) {
				resting--;
				Activity = isIdle ? Activity.Idle : Activity.Resting;
				return null;
			}

			isIdle = false;

			if (IsFull) {
				hauling = true;
				job = null;
			}
			if (hauling) {
				Activity = Activity.Hauling;
				Rectangle store = Middle((Storehouse.Find(village) ?? village.Hall).Area);
				if (!IsInside(store))
					return store;
				Deposit(village);
				hauling = false;
				resting = RestTime;
				return null;
			}

			if (job == null) {
				progress = 0;
				job = FindPickup(village);
				if (job == null && Burden > 0 && (Burden >= (IsGatherer ? ReturnsWith : 1) || Main.time > LateInTheDay)) {
					hauling = true;
					return null;
				}
				job ??= FindJob(village, record);
				if (job == null) {
					Activity = Activity.Idle;
					isIdle = true;
					resting = NothingToDoTime;
					return null;
				}
			}

			if (job.IsMoot?.Invoke() == true) {
				job = null;
				return null;
			}

			if (job.Quarry != null) {
				Activity = Activity.Traveling;
				if (shaft == null && !IsInside(job.Quarry.Entrance))
					return job.Quarry.Entrance;
				if (!ClimbDownTo(job.Quarry, job.Column == null ? StepsAbove : 0, isOnFloor: job.Column != null))
					return null;
				if (job.Column is int column && !WalkCauseway(village.Causeway, column))
					return null;
			}
			else if (!IsInside(job.Place)) {
				Activity = job.IsPickup ? Activity.Collecting : Activity.Traveling;
				return job.Place;
			}

			Activity = job.IsPickup ? Activity.Collecting : Activity.Working;
			StandStill();
			if (job.Target is Point target)
				NPC.direction = target.X * 16 + 8 > NPC.Center.X ? 1 : -1;
			if (job.Strike != null && swingTimer == 0) {
				ShowWork();
				job.Strike();
			}
			float pace = Wellbeing.Pace(record) * (IsGatherer && village.Knows("Tools") ? 1.2f : 1);
			if (++progress >= job.Ticks / pace) {
				Job done = job;
				if (!done.IsPickup)
					Wellbeing.Practise(record, done.Ticks);
				job = null;
				done.Finish?.Invoke();
				if (!IsGatherer && Burden == 0)
					resting = RestTime;
			}
			return null;
		}

		/// <summary>Someone who cannot get where they are going stops trying, so the village never grinds to a halt.</summary>
		private void GiveUpTask(VillageState village, bool mustMove)
		{
			Deposit(village);
			job = null;
			hauling = false;
			resting = NothingToDoTime;
			travelDirection = 0;
			if (mustMove)
				UseMirror(village.QuarryAt(NPC.Bottom)?.Exit ?? Middle(village.Hall.Area));
		}

		private void EndShift(VillageState village)
		{
			harvest.Clear();
			Deposit(village);
			job = null;
			hauling = false;
			resting = 0;
		}

		/// <summary>Drops the current task without losing what is carried.</summary>
		protected void StopWork()
		{
			job = null;
			hauling = false;
			resting = 0;
		}

		protected void DropEverythingOff() => hauling = Burden > 0 || pack.Count > 0;

		private void Deposit(VillageState village)
		{
			for (int i = 0; i < carried.Length; i++) {
				village.Gather((Good)i, carried[i]);
				carried[i] = 0;
			}
			foreach ((int type, int stack) in pack.ToList()) {
				if (Storehouse.Add(village, type, stack) is int left and > 0) {
					Rectangle floor = Middle((Storehouse.Find(village) ?? village.Hall).Area);
					PutDown(type, left, new Rectangle(floor.X * 16, (floor.Bottom - 3) * 16, floor.Width * 16, 16), leaveThere: true);
				}
			}
			pack.Clear();
		}

		/// <summary>What to draw in someone's arms, or 0 for nothing.</summary>
		private int CarriedItem =>
			pack.Count > 0 ? pack.Keys.First()
			: carried[(int)Good.Wood] > 0 ? ItemID.Wood
			: carried[(int)Good.Stone] > 0 ? ItemID.StoneBlock
			: carried[(int)Good.Food] > 0 ? ItemID.Apple : 0;

		private Job FindPickup(VillageState village)
		{
			Item nearest = null;
			var walk = new Roads.Walk(village);
			foreach (Item item in Main.ActiveItems) {
				if (!MayTake(item))
					continue;
				if (nearest != null && item.Distance(NPC.Center) >= nearest.Distance(NPC.Center))
					continue;

				// Only what lies in the open on village land.
				Point at = item.Center.ToTileCoordinates();
				if (!walk.IsBeside(at.X, at.Y))
					continue;
				nearest = item;
			}
			if (nearest == null)
				return null;

			Item prize = nearest;
			int type = prize.type;
			Point spot = prize.Center.ToTileCoordinates();
			return new Job {
				IsPickup = true,
				Place = Around(spot.X, spot.Y),
				Target = spot,
				Ticks = PickupTime,
				IsMoot = () => !IsLoose(prize),
				Finish = () => PickUp(prize, type)
			};
		}

		private void PickUp(Item item, int type)
		{
			if (!IsLoose(item) || item.type != type || item.Distance(NPC.Center) > 96)
				return;

			int count = Math.Min(item.stack, Capacity - Burden);
			if (count <= 0)
				return;
			if (Economy.GoodFor(item) is Good good)
				Carry(good, count * Economy.UnitsPerItem(good));
			else
				Carry(type, count);
			SoundEngine.PlaySound(SoundID.Grab with { Volume = 0.4f }, NPC.Center);

			item.stack -= count;
			if (item.stack <= 0)
				item.TurnToAir();
			if (Main.netMode == NetmodeID.Server)
				NetMessage.SendData(MessageID.SyncItem, -1, -1, null, item.whoAmI);
		}

		/// <summary>The middle of a building, clear of its doors.</summary>
		protected static Rectangle Middle(Rectangle area) => new(area.Center.X - 2, area.Y, 5, area.Height);

		/// <summary>Within arm's reach of a spot on the surface.</summary>
		protected static Rectangle Around(int x, int y) => new(x - 1, y - 6, 3, 10);

		/// <summary>Says what this villager is up to, in their own words.</summary>
		public virtual string DescribeActivity()
		{
			string key = Activity is Activity.Working or Activity.Traveling ? job?.Says ?? $"{Activity}.{Name}" : Activity.ToString();
			return VillageSystem.Text($"Activities.{key}");
		}
	}
}
