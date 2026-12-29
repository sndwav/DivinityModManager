using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SteamWorkshopUpdater
{
	/// <summary>The parts of Valve's flat Steamworks API needed to update Workshop items.</summary>
	internal static class SteamWorkshop
	{
		private const string Lib = "steam_api64";
		private const int DownloadItemResultId = 3406;

		[StructLayout(LayoutKind.Sequential, Pack = 8)]
		private struct CallbackMsg { public int User; public int Id; public IntPtr Param; public int Size; }

		[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern IntPtr LoadLibraryW(string path);

		[DllImport(Lib)] private static extern int SteamAPI_InitFlat(byte[] errMsg);
		[DllImport(Lib)] private static extern void SteamAPI_Shutdown();
		[DllImport(Lib)] private static extern int SteamAPI_GetHSteamPipe();
		[DllImport(Lib)] private static extern void SteamAPI_ManualDispatch_Init();
		[DllImport(Lib)] private static extern void SteamAPI_ManualDispatch_RunFrame(int pipe);
		[DllImport(Lib)] [return: MarshalAs(UnmanagedType.I1)]
		private static extern bool SteamAPI_ManualDispatch_GetNextCallback(int pipe, out CallbackMsg msg);
		[DllImport(Lib)] private static extern void SteamAPI_ManualDispatch_FreeLastCallback(int pipe);

		[DllImport(Lib)] private static extern IntPtr SteamAPI_SteamUser_v023();
		[DllImport(Lib)] [return: MarshalAs(UnmanagedType.I1)]
		private static extern bool SteamAPI_ISteamUser_BLoggedOn(IntPtr self);

		[DllImport(Lib)] private static extern IntPtr SteamAPI_SteamUGC_v021();
		[DllImport(Lib)] private static extern uint SteamAPI_ISteamUGC_GetNumSubscribedItems(
			IntPtr self, [MarshalAs(UnmanagedType.I1)] bool includeDisabled);
		[DllImport(Lib)] private static extern uint SteamAPI_ISteamUGC_GetSubscribedItems(
			IntPtr self, [Out] ulong[] ids, uint max, [MarshalAs(UnmanagedType.I1)] bool includeDisabled);
		[DllImport(Lib)] private static extern uint SteamAPI_ISteamUGC_GetItemState(IntPtr self, ulong id);
		[DllImport(Lib)] [return: MarshalAs(UnmanagedType.I1)]
		private static extern bool SteamAPI_ISteamUGC_GetItemInstallInfo(
			IntPtr self, ulong id, out ulong size, [Out] byte[] folder, uint folderSize, out uint timestamp);
		[DllImport(Lib)] [return: MarshalAs(UnmanagedType.I1)]
		private static extern bool SteamAPI_ISteamUGC_GetItemDownloadInfo(
			IntPtr self, ulong id, out ulong done, out ulong total);
		[DllImport(Lib)] [return: MarshalAs(UnmanagedType.I1)]
		private static extern bool SteamAPI_ISteamUGC_DownloadItem(
			IntPtr self, ulong id, [MarshalAs(UnmanagedType.I1)] bool highPriority);

		private const uint StateNeedsUpdate = 8;

		private static IntPtr _ugc;
		private static int _pipe;
		private static uint _appId;

		/// <summary>Returns null on success, otherwise the reason it failed.</summary>
		public static string Connect(string dllPath, uint appId)
		{
			if (LoadLibraryW(dllPath) == IntPtr.Zero)
			{
				return $"Could not load steam_api64.dll (error {Marshal.GetLastWin32Error()}).";
			}
			var error = new byte[1024];
			if (SteamAPI_InitFlat(error) != 0)
			{
				return $"Could not connect to Steam. Make sure it's running and signed in to the account that owns the game. ({ReadText(error)})";
			}
			_appId = appId;
			SteamAPI_ManualDispatch_Init();
			_pipe = SteamAPI_GetHSteamPipe();
			_ugc = SteamAPI_SteamUGC_v021();
			if (_ugc == IntPtr.Zero) return "Steam did not provide its Workshop interface.";
			if (!SteamAPI_ISteamUser_BLoggedOn(SteamAPI_SteamUser_v023())) return "Steam is offline or not signed in.";
			return null;
		}

		public static void Disconnect() => SteamAPI_Shutdown();

		public static ulong[] GetSubscribed()
		{
			var ids = new ulong[SteamAPI_ISteamUGC_GetNumSubscribedItems(_ugc, false)];
			uint count = SteamAPI_ISteamUGC_GetSubscribedItems(_ugc, ids, (uint)ids.Length, false);
			Array.Resize(ref ids, (int)count);
			return ids;
		}

		public static uint GetState(ulong id) => SteamAPI_ISteamUGC_GetItemState(_ugc, id);

		public static bool NeedsUpdate(ulong id) => (GetState(id) & StateNeedsUpdate) != 0;

		/// <summary>Unix time of the version on disk, or 0 if it isn't installed.</summary>
		public static uint GetInstalledTime(ulong id)
		{
			var folder = new byte[4096];
			return SteamAPI_ISteamUGC_GetItemInstallInfo(_ugc, id, out _, folder, (uint)folder.Length, out uint time) ? time : 0;
		}

		public static bool Download(ulong id) => SteamAPI_ISteamUGC_DownloadItem(_ugc, id, true);

		/// <summary>Bytes downloaded so far. The total is 0 until Steam knows the size.</summary>
		public static ulong GetProgress(ulong id, out ulong total)
		{
			if (SteamAPI_ISteamUGC_GetItemDownloadInfo(_ugc, id, out ulong done, out total)) return done;
			total = 0;
			return 0;
		}

		/// <summary>
		/// Processes pending Steam events. Returns the result code of this item's download (1 = success), or 0 if it hasn't finished.
		/// </summary>
		public static int Poll(ulong id)
		{
			int result = 0;
			SteamAPI_ManualDispatch_RunFrame(_pipe);
			while (SteamAPI_ManualDispatch_GetNextCallback(_pipe, out CallbackMsg msg))
			{
				if (msg.Id == DownloadItemResultId
					&& (uint)Marshal.ReadInt32(msg.Param, 0) == _appId
					&& (ulong)Marshal.ReadInt64(msg.Param, 8) == id)
				{
					result = Marshal.ReadInt32(msg.Param, 16);
				}
				SteamAPI_ManualDispatch_FreeLastCallback(_pipe);
			}
			return result;
		}

		private static string ReadText(byte[] buffer)
		{
			int length = Array.IndexOf(buffer, (byte)0);
			return Encoding.UTF8.GetString(buffer, 0, length < 0 ? buffer.Length : length);
		}
	}
}
