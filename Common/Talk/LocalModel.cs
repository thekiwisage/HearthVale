using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Terraria.ModLoader;

namespace HearthVale.Common.Talk
{
	/// <summary>
	/// A small language model running on this computer. Runs llama.cpp's server in the background while a world is open
	/// and talks to it over the loopback address, so nothing said ever leaves the computer.
	/// </summary>
	public static class LocalModel
	{
		// Shared by two conversations, so that sorting and speaking each keep what they have already read.
		private const int ContextSize = 8192;
		// Video memory in MiB to leave for the game. Whatever does not fit runs on the processor.
		private const int MemoryToLeave = 1536;
		// After this long without a word it lets go of its memory, and takes it back when spoken to.
		private const int SleepAfterSeconds = 900;
		// In tokens, about four letters each.
		private const int LongestReply = 45;
		private static TimeSpan loadTime = TimeSpan.FromSeconds(60);
		private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(30);

		private static readonly HttpClient Client = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(2) }) { Timeout = Timeout.InfiniteTimeSpan };

		private static readonly object Gate = new();
		private static Process process;
		private static IntPtr job;
		private static string address, key;
		// Read by the game without waiting for a launch to finish.
		private static volatile bool isStarting;
		private static long? lastLaunch, lastAnswer;
		private const int RelaunchDelay = 60_000;

#if DEBUG
		/// <summary>Where a stand-in listens during tests.</summary>
		public static void UseForTest(string at) => (address, key, loadTime) = (at, "test", TimeSpan.FromSeconds(5));
#endif

		/// <summary>Where the program and the model are looked for.</summary>
		public static string Folder => ModContent.GetInstance<TalkConfig>()?.ModelFolder is { Length: > 0 } chosen ? chosen
			: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Hearthvale");

		public static bool IsStarting => isStarting;

		public static bool IsRunning
		{
			get {
				if (isStarting)
					return false;
				lock (Gate)
					return address != null && (process == null || !process.HasExited);
			}
		}

		/// <summary>Starts the program if it and a model are there. Returns at once; loading goes on in the background.</summary>
		public static void Start(Action<string> log)
		{
			if (isStarting)
				return;
			isStarting = true;
			Task.Run(() => {
				try {
					lock (Gate) {
						if (process != null && process.HasExited) {
							log($"The language model ended with code {process.ExitCode}.");
							process.Dispose();
							process = null;
							address = key = null;
						}
						// One that cannot run is not worth trying again at every word.
						if (address == null && !(Environment.TickCount64 - lastLaunch < RelaunchDelay)) {
							lastLaunch = Environment.TickCount64;
							Launch(log);
						}
					}
				}
				catch (Exception e) {
					log($"The language model could not be started: {e.Message}");
				}
				finally {
					isStarting = false;
				}
			});
		}

		private static void Launch(Action<string> log)
		{
			if (!Directory.Exists(Folder))
				return;
			var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
			string program = Directory.EnumerateFiles(Folder, OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server", options).FirstOrDefault();
			// Files for pictures and for drafting carry these prefixes.
			string model = Directory.EnumerateFiles(Folder, "*.gguf", options)
				.Where(f => !Path.GetFileName(f).StartsWith("mmproj") && !Path.GetFileName(f).StartsWith("mtp"))
				.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
			if (program == null || model == null)
				return;

			int port = FreePort();
			string secret = Guid.NewGuid().ToString("N");
			var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(program) };
			foreach (string argument in new[] {
				"--model", model, "--host", "127.0.0.1", "--port", port.ToString(), "--ctx-size", ContextSize.ToString(), "--parallel", "2",
				"--fit-target", MemoryToLeave.ToString(), "--sleep-idle-seconds", SleepAfterSeconds.ToString(), "--no-webui", "--log-disable",
				// Left alone, it may fill gigabytes of memory with old conversations.
				"--cache-ram", "0", "--ctx-checkpoints", "4" })
				info.ArgumentList.Add(argument);
			// Keeps web pages and other programs on this computer from using it.
			info.Environment["LLAMA_API_KEY"] = secret;
			process = Process.Start(info);
			TieToGame(process);
			(address, key) = ($"http://127.0.0.1:{port}", secret);
			log($"Started the language model {Path.GetFileName(model)}.");
		}

		/// <param name="wait">Wait until it is gone, as when the mod itself is about to go.</param>
		public static void Stop(bool wait = false)
		{
			// Starting may still be under way.
			Task stopping = Task.Run(() => {
				lock (Gate) {
					try {
						if (process != null && !process.HasExited)
							process.Kill();
					}
					catch (InvalidOperationException) {
						// It ended by itself.
					}
					process?.Dispose();
					process = null;
					address = key = null;
					lastLaunch = lastAnswer = null;
				}
			});
			if (wait)
				stopping.Wait(TimeSpan.FromSeconds(5));
		}

		private static int FreePort()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			int port = ((IPEndPoint)listener.LocalEndpoint).Port;
			listener.Stop();
			return port;
		}

		/// <summary>Asks which of a few words fits a text best. Throws if there is no usable answer in time.</summary>
		public static async Task<string> Sort(string instructions, string text, IReadOnlyList<string> choices, CancellationToken cancel)
		{
			var request = Question(instructions, new[] { (true, text) });
			request["max_tokens"] = 12;
			request["temperature"] = 0;
			// A short list to pick from. Describing whole replies this way can stall the program.
			request["grammar"] = "root ::= " + string.Join(" | ", choices.Select(c => $"\"{c}\""));
			string choice = (await Complete(request, cancel)).Text.Trim();
			return choices.Contains(choice) ? choice : throw new InvalidOperationException($"It answered \"{choice}\".");
		}

		/// <summary>Asks for the next thing to say. Throws if there is no usable answer in time.</summary>
		public static async Task<string> Speak(string character, IReadOnlyList<(bool IsPlayer, string Text)> talk, CancellationToken cancel)
		{
			var request = Question(character, talk);
			request["max_tokens"] = LongestReply;
			request["temperature"] = 0.6;
			request["top_p"] = 0.9;
			(string text, bool isCutOff) = await Complete(request, cancel);
			int end = isCutOff ? text.LastIndexOfAny(new[] { '.', '!', '?' }) : -1;
			text = end > 0 ? text[..(end + 1)] : text;
			return string.IsNullOrWhiteSpace(text) ? throw new InvalidOperationException("It said nothing.") : text;
		}

		private static Dictionary<string, object> Question(string instructions, IEnumerable<(bool IsPlayer, string Text)> talk)
		{
			var messages = new List<object> { new { role = "system", content = instructions } };
			messages.AddRange(talk.Select(t => new { role = t.IsPlayer ? "user" : "assistant", content = t.Text }));
			return new Dictionary<string, object> { ["messages"] = messages, ["chat_template_kwargs"] = new { enable_thinking = false } };
		}

		private static async Task<(string Text, bool IsCutOff)> Complete(Dictionary<string, object> question, CancellationToken cancel)
		{
			await WaitUntilLoaded(cancel);
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			// Waking up means loading the model again.
			bool isAwake = Environment.TickCount64 - lastAnswer < (SleepAfterSeconds - 30) * 1000L;
			limit.CancelAfter(isAwake ? AnswerTime : AnswerTime + loadTime);
			using HttpRequestMessage request = Request(HttpMethod.Post, "/v1/chat/completions");
			request.Content = new StringContent(JsonSerializer.Serialize(question), Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await Client.SendAsync(request, limit.Token);
			response.EnsureSuccessStatusCode();
			using JsonDocument answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));
			JsonElement choice = answer.RootElement.GetProperty("choices")[0];
			lastAnswer = Environment.TickCount64;
			return (choice.GetProperty("message").GetProperty("content").GetString() ?? "", choice.TryGetProperty("finish_reason", out JsonElement reason) && reason.GetString() == "length");
		}
		private static HttpRequestMessage Request(HttpMethod method, string path)
		{
			(string at, string secret) = (address, key);
			if (at == null)
				throw new InvalidOperationException("The language model is not running.");
			var request = new HttpRequestMessage(method, at + path);
			request.Headers.Add("Authorization", "Bearer " + secret);
			// The game shows an error in the chat whenever a connection kept for later is dropped.
			request.Headers.ConnectionClose = true;
			return request;
		}

		private static async Task WaitUntilLoaded(CancellationToken cancel)
		{
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			limit.CancelAfter(loadTime);
			while (true) {
				if (!IsRunning)
					throw new InvalidOperationException("The language model is not running.");
				// Knocking before anyone is listening would show up as an error too.
				if (address is string at && !IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == new Uri(at).Port)) {
					await Task.Delay(300, limit.Token);
					continue;
				}
				try {
					using HttpRequestMessage request = Request(HttpMethod.Get, "/health");
					using HttpResponseMessage response = await Client.SendAsync(request, limit.Token);
					if (response.IsSuccessStatusCode)
						return;
				}
				catch (HttpRequestException) {
					// Not listening yet.
				}
				await Task.Delay(300, limit.Token);
			}
		}

		// Windows ends everything in a job when its last handle closes, which happens even if the game crashes.
		private const int ExtendedLimits = 9, LimitsSize = 144, FlagsOffset = 16, KillOnClose = 0x2000;

		private static void TieToGame(Process started)
		{
			if (!OperatingSystem.IsWindows()) {
				// Elsewhere, a small script waits for either to go.
				var watcher = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, CreateNoWindow = true };
				foreach (string argument in new[] { "-c", "while kill -0 $1 2>/dev/null && kill -0 $2 2>/dev/null; do sleep 5; done; kill -9 $2 2>/dev/null", "sh", Environment.ProcessId.ToString(), started.Id.ToString() })
					watcher.ArgumentList.Add(argument);
				Process.Start(watcher)?.Dispose();
				return;
			}
			if (!Environment.Is64BitProcess)
				return;
			if (job == IntPtr.Zero) {
				job = CreateJobObject(IntPtr.Zero, null);
				var limits = new byte[LimitsSize];
				BitConverter.GetBytes(KillOnClose).CopyTo(limits, FlagsOffset);
				SetInformationJobObject(job, ExtendedLimits, limits, limits.Length);
			}
			AssignProcessToJobObject(job, started.Handle);
		}

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr CreateJobObject(IntPtr security, string name);

		[DllImport("kernel32.dll")]
		private static extern bool SetInformationJobObject(IntPtr job, int kind, byte[] information, int length);

		[DllImport("kernel32.dll")]
		private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
	}
}