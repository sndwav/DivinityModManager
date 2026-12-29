using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DivinityModManager.Util
{
	public class SteamWorkshopUpdateResult
	{
		/// <summary>Set if the update as a whole failed, such as Steam not running.</summary>
		public string Error { get; set; }
		/// <summary>Titles of mods Steam downloaded a new version of.</summary>
		public List<string> Updated { get; } = new List<string>();
		/// <summary>Titles of mods with a newer date on the Workshop, which Steam says are up to date.</summary>
		public List<string> Unconfirmed { get; } = new List<string>();
		/// <summary>Mods that failed to download, with the reason.</summary>
		public List<string> Failed { get; } = new List<string>();
	}

	/// <summary>Runs SteamWorkshopUpdater.exe, which has Steam download Workshop updates. See its Program.cs for the messages it sends.</summary>
	public static class SteamWorkshopUpdateRunner
	{
		/// <param name="onProgress">Called from a background thread with the text to display and the progress of the current download, from 0 to 1.</param>
		public static async Task<SteamWorkshopUpdateResult> RunAsync(string appId, Action<string, double> onProgress, CancellationToken token)
		{
			var result = new SteamWorkshopUpdateResult();
			string exePath = DivinityApp.GetAppDirectory("Tools", "SteamWorkshopUpdater.exe");
			if (!File.Exists(exePath))
			{
				result.Error = $"'{exePath}' is missing.";
				return result;
			}

			var startInfo = new ProcessStartInfo(exePath, appId)
			{
				WorkingDirectory = Path.GetDirectoryName(exePath),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				StandardOutputEncoding = Encoding.UTF8
			};
			// Steam reads the app ID from these when it didn't start the program itself
			startInfo.EnvironmentVariables["SteamAppId"] = appId;
			startInfo.EnvironmentVariables["SteamGameId"] = appId;

			bool finished = false;
			string currentTitle = "";

			void onOutput(string line)
			{
				var fields = line.Split('\t');
				switch (fields[0])
				{
					case "CHECKING":
						onProgress($"Checking {fields[1]} Workshop mod(s)...", 0d);
						break;
					case "ITEM":
						currentTitle = fields[2];
						onProgress($"Checking '{currentTitle}'...", 0d);
						break;
					case "PROGRESS":
						double done = double.Parse(fields[2], CultureInfo.InvariantCulture);
						double total = double.Parse(fields[3], CultureInfo.InvariantCulture);
						onProgress($"Downloading '{currentTitle}' ({done / 1048576:N0} of {total / 1048576:N0} MB)...", Math.Min(1d, done / total));
						break;
					case "RESULT":
						if (fields[2] == "updated") result.Updated.Add(fields[3]);
						else if (fields[2] == "unconfirmed") result.Unconfirmed.Add(fields[3]);
						else result.Failed.Add($"{fields[3]}: {fields[4]}");
						break;
					case "ERROR":
						result.Error = fields[1];
						break;
					case "DONE":
						finished = true;
						break;
				}
			}

			using (var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true })
			{
				var exited = new TaskCompletionSource<bool>();
				process.Exited += (o, e) => exited.TrySetResult(true);
				process.OutputDataReceived += (o, e) =>
				{
					if (String.IsNullOrEmpty(e.Data)) return;
					try
					{
						if (!e.Data.StartsWith("PROGRESS")) DivinityApp.Log($"[SteamWorkshopUpdater] {e.Data}");
						onOutput(e.Data);
					}
					catch (Exception ex)
					{
						DivinityApp.Log($"Error reading message '{e.Data}':\n{ex}");
					}
				};
				process.ErrorDataReceived += (o, e) =>
				{
					if (!String.IsNullOrEmpty(e.Data)) DivinityApp.Log($"[SteamWorkshopUpdater] {e.Data}");
				};

				process.Start();
				process.BeginOutputReadLine();
				process.BeginErrorReadLine();

				// Closing its input tells the updater to disconnect from Steam and exit
				using (token.Register(() => process.StandardInput.Close()))
				{
					await exited.Task.ConfigureAwait(false);
				}
				// Waits for the remaining output to be read
				await Task.Run(() => process.WaitForExit()).ConfigureAwait(false);

				token.ThrowIfCancellationRequested();
				if (!finished && String.IsNullOrEmpty(result.Error))
				{
					result.Error = $"The Steam updater stopped unexpectedly (exit code {process.ExitCode}).";
				}
			}
			return result;
		}
	}
}
