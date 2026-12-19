using System;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;

namespace L4D2Launcher
{
    // The host's own copy of the game. Steam counts a running srcds as Left 4 Dead 2, so it
    // refuses to open the game after the server: the game has to be open first.
    internal static class GameClient
    {
        private const string c_steamKey = @"HKEY_CURRENT_USER\Software\Valve\Steam";
        private const string c_appId = "550";

        public static bool IsInstalled
        {
            get
            {
                return SteamExe != null && Convert.ToInt32(Registry.GetValue(c_steamKey + @"\Apps\" + c_appId, "Installed", 0) ?? 0) == 1;
            }
        }

        public static bool IsRunning
        {
            get { return Process.GetProcessesByName("left4dead2").Length > 0; }
        }

        private static string SteamExe
        {
            get { return Registry.GetValue(c_steamKey, "SteamExe", null) as string; }
        }

        // Opens the game and waits until it has taken its ports. It uses 27015 by default,
        // the one the server needs, so it gets another one.
        public static void Open(int serverPort, Func<bool> cancelled)
        {
            int port = serverPort == 27100 ? 27101 : 27100;
            Process.Start(new ProcessStartInfo(SteamExe, "-applaunch " + c_appId + " -port " + port) { UseShellExecute = false });
            DateTime deadline = DateTime.UtcNow.AddMinutes(3);
            while (!cancelled())
            {
                if (IsRunning && GameServer.IsPortBusy(port))
                {
                    return;
                }
                if (DateTime.UtcNow > deadline)
                {
                    throw new InvalidOperationException("Left 4 Dead 2 did not open. Check Steam and press Start server again.");
                }
                Thread.Sleep(1000);
            }
        }
    }
}
