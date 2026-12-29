using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SteamWorkshopUpdater
{
	/// <summary>
	/// Has the running Steam client download updates for subscribed Workshop items, without launching the game.
	/// Usage: SteamWorkshopUpdater.exe [app id]
	///
	/// Progress is written to stdout, one message per line, with tab separated fields:
	///   CHECKING  [count]
	///   ITEM      [id] [title]
	///   PROGRESS  [id] [bytes done] [bytes total]
	///   RESULT    [id] [updated|unconfirmed|failed] [title] [detail]
	///   ERROR     [message]
	///   DONE
	/// Closing stdin cancels, which also happens if the program that started this one goes away.
	/// </summary>
	internal static class Program
	{
		private const int MaxAttempts = 3;
		private static readonly TimeSpan StallTimeout = TimeSpan.FromMinutes(10);
		private static readonly ManualResetEvent Cancelled = new ManualResetEvent(false);

		private class PublishedItem
		{
			public string Title;
			public uint UpdatedTime;
		}

		private static int Main(string[] args)
		{
			Console.OutputEncoding = new UTF8Encoding(false);
			if (args.Length != 1 || !uint.TryParse(args[0], out uint appId))
			{
				Send("ERROR", "Expected a Steam app ID.");
				return 2;
			}

			var stdinWatcher = new Thread(() =>
			{
				while (Console.In.Read() != -1) { }
				Cancelled.Set();
			}) { IsBackground = true };
			stdinWatcher.Start();

			bool connected = false;
			try
			{
				string dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "steam_api64.dll");
				string problem = SteamWorkshop.Connect(dllPath, appId);
				if (problem != null)
				{
					Send("ERROR", problem);
					return 1;
				}
				connected = true;
				UpdateAll();
				if (Cancelled.WaitOne(0)) return 3;
				Send("DONE");
				return 0;
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine(ex);
				Send("ERROR", ex.Message);
				return 1;
			}
			finally
			{
				if (connected) SteamWorkshop.Disconnect();
			}
		}

		private static void UpdateAll()
		{
			var ids = SteamWorkshop.GetSubscribed();
			Send("CHECKING", ids.Length);
			var published = GetPublishedItems(ids);

			foreach (var id in ids)
			{
				if (Cancelled.WaitOne(0)) return;

				bool isPublic = published.TryGetValue(id, out var item);
				uint installedTime = SteamWorkshop.GetInstalledTime(id);
				uint publishedTime = isPublic ? item.UpdatedTime : 0;
				bool outdated = SteamWorkshop.NeedsUpdate(id) || installedTime == 0 || publishedTime > installedTime;

				// Hidden and friends-only items have no public date, so Steam has to be asked about them.
				if (!outdated && isPublic) continue;

				string title = isPublic ? item.Title : id.ToString();
				Send("ITEM", id, title);
				string status = Update(id, installedTime, publishedTime, out string detail);
				if (status == "cancelled") return;
				if (status == "failed" && !outdated)
				{
					// Most likely removed from the Workshop. The installed version still works.
					Console.Error.WriteLine($"Could not check {id}: {detail}");
					continue;
				}
				if (status != "current") Send("RESULT", id, status, title, detail);
			}
		}

		private static string Update(ulong id, uint installedTime, uint publishedTime, out string detail)
		{
			detail = "";
			int code = 0;
			uint newTime = installedTime;

			for (int attempt = 1; attempt <= MaxAttempts; attempt++)
			{
				if (attempt > 1 && Cancelled.WaitOne(3000)) return "cancelled";
				if (!SteamWorkshop.Download(id))
				{
					detail = "Steam refused the download request.";
					return "failed";
				}

				code = 0;
				string lastSeen = null;
				var lastChange = DateTime.UtcNow;
				while (code == 0)
				{
					if (Cancelled.WaitOne(250)) return "cancelled";
					code = SteamWorkshop.Poll(id);
					ulong done = SteamWorkshop.GetProgress(id, out ulong total);

					// Large mods can take a long time, so only a stalled download counts as a timeout.
					string seen = $"{done}/{total}/{SteamWorkshop.GetState(id)}";
					if (seen != lastSeen)
					{
						lastSeen = seen;
						lastChange = DateTime.UtcNow;
						if (total > 0) Send("PROGRESS", id, done, total);
					}
					else if (code == 0 && DateTime.UtcNow - lastChange > StallTimeout)
					{
						detail = $"No download progress for {StallTimeout.TotalMinutes:0} minutes.";
						return "failed";
					}
				}

				newTime = SteamWorkshop.GetInstalledTime(id);
				if (code == 1 && newTime > 0 && newTime >= publishedTime)
				{
					return newTime > installedTime ? "updated" : "current";
				}
			}

			if (code != 1)
			{
				detail = $"Steam error code {code}.";
				return "failed";
			}
			// Either only the item's page was edited, or Steam hasn't picked up the new file yet.
			return newTime > installedTime ? "updated" : "unconfirmed";
		}

		/// <summary>Asks Steam's public web API, which needs no key, when each item was last updated.</summary>
		private static Dictionary<ulong, PublishedItem> GetPublishedItems(ulong[] ids)
		{
			var results = new Dictionary<ulong, PublishedItem>();
			ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
			using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
			{
				for (int start = 0; start < ids.Length && !Cancelled.WaitOne(0); start += 100)
				{
					var batch = ids.Skip(start).Take(100).ToList();
					var form = new Dictionary<string, string> { ["itemcount"] = batch.Count.ToString() };
					for (int i = 0; i < batch.Count; i++) form[$"publishedfileids[{i}]"] = batch[i].ToString();
					try
					{
						using (var response = client.PostAsync("https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/",
							new FormUrlEncodedContent(form)).GetAwaiter().GetResult())
						{
							response.EnsureSuccessStatusCode();
							ReadPublishedItems(response.Content.ReadAsStringAsync().GetAwaiter().GetResult(), results);
						}
					}
					catch (Exception ex)
					{
						// Without dates, Steam is asked about every item instead.
						Console.Error.WriteLine($"Could not look up update dates: {ex}");
					}
				}
			}
			return results;
		}

		private static void ReadPublishedItems(string json, Dictionary<ulong, PublishedItem> results)
		{
			var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
			var root = (Dictionary<string, object>)serializer.DeserializeObject(json);
			var response = (Dictionary<string, object>)root["response"];
			foreach (var entry in ((object[])response["publishedfiledetails"]).Cast<Dictionary<string, object>>())
			{
				if (Convert.ToInt32(entry["result"]) != 1) continue;
				results[Convert.ToUInt64(entry["publishedfileid"])] = new PublishedItem
				{
					Title = Convert.ToString(entry["title"]),
					UpdatedTime = Convert.ToUInt32(entry["time_updated"])
				};
			}
		}

		private static void Send(params object[] fields)
		{
			Console.Out.WriteLine(string.Join("\t", fields.Select(x =>
				Convert.ToString(x).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '))));
			Console.Out.Flush();
		}
	}
}
