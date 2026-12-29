using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DivinityModManager.Util
{
	/// <summary>
	/// Copies all the paks of a mod as one unit. Mods over 1 GB are split into Name.pak, Name_1.pak, etc, and only work if
	/// every part is from the same version, so existing files are left alone unless every new part was copied successfully.
	/// </summary>
	public static class ModPakCopier
	{
		private const string TempExtension = ".dmmcopy";
		private const string BackupExtension = ".dmmold";
		private const int BufferSize = 1024 * 1024;

		/// <param name="onBytesCopied">Called with the number of bytes written since the last call.</param>
		public static async Task CopyAsync(IReadOnlyList<string> sourcePaks, string destinationFolder, Action<long> onBytesCopied, CancellationToken token)
		{
			var targets = sourcePaks.Select(x => Path.Combine(destinationFolder, Path.GetFileName(x))).ToList();
			try
			{
				foreach (var target in targets) ThrowIfNotReplaceable(target);
				for (int i = 0; i < sourcePaks.Count; i++)
				{
					await CopyFileAsync(sourcePaks[i], targets[i] + TempExtension, onBytesCopied, token).ConfigureAwait(false);
				}
				token.ThrowIfCancellationRequested();
				ReplaceAll(targets);
			}
			finally
			{
				foreach (var target in targets) TryDelete(target + TempExtension);
			}
		}

		private static async Task CopyFileAsync(string source, string destination, Action<long> onBytesCopied, CancellationToken token)
		{
			using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
			{
				using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
				{
					// Fails right away if there isn't enough disk space
					output.SetLength(input.Length);

					var buffer = new byte[BufferSize];
					long total = 0;
					int read;
					while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
					{
						await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
						total += read;
						onBytesCopied?.Invoke(read);
					}
					if (total != input.Length) throw new IOException($"Only {total} of {input.Length} bytes of '{source}' were copied.");
				}
			}
			// Updates are detected by comparing file dates, so the copy needs to keep the original's
			File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(source));
		}

		private static void ThrowIfNotReplaceable(string path)
		{
			if (!File.Exists(path)) return;
			if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
			{
				throw new UnauthorizedAccessException($"'{Path.GetFileName(path)}' is read-only.");
			}
			using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
		}

		private static void ReplaceAll(List<string> targets)
		{
			var backedUp = new List<string>();
			var placed = new List<string>();
			try
			{
				foreach (var target in targets)
				{
					if (File.Exists(target))
					{
						TryDelete(target + BackupExtension);
						File.Move(target, target + BackupExtension);
						backedUp.Add(target);
					}
					File.Move(target + TempExtension, target);
					placed.Add(target);
				}
			}
			catch
			{
				foreach (var target in placed) TryDelete(target);
				foreach (var target in backedUp) File.Move(target + BackupExtension, target);
				throw;
			}
			foreach (var target in backedUp) TryDelete(target + BackupExtension);
		}

		private static void TryDelete(string path)
		{
			try
			{
				File.Delete(path);
			}
			catch (Exception ex)
			{
				DivinityApp.Log($"Error deleting '{path}':\n{ex}");
			}
		}
	}
}
