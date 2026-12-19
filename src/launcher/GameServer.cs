using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace L4D2Launcher
{
    // Installs, starts and stops the dedicated server.
    internal sealed class GameServer
    {
        private static readonly string s_consoleLog = Path.Combine(Paths.Game, "console.log");

        private Process m_process;
        private string m_rconPassword;
        private int m_port;

        public bool IsRunning
        {
            get
            {
                Process process = m_process;
                try
                {
                    return process != null && !process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    // Stopped and disposed by another thread.
                    return false;
                }
            }
        }

        // Official maps are loose files in the base game and its DLC folders.
        public static bool HasMap(string map)
        {
            return Directory.GetDirectories(Paths.Server, "left4dead2*")
                .Any(folder => File.Exists(Path.Combine(folder, "maps", map + ".bsp")));
        }

        // SteamCMD preallocates the files, so only its manifest tells a finished download apart.
        public static bool IsInstalled
        {
            get
            {
                string manifest = Path.Combine(Paths.Server, @"steamapps\appmanifest_222860.acf");
                return File.Exists(Paths.Srcds) && File.Exists(manifest)
                    && Regex.IsMatch(File.ReadAllText(manifest), "\"StateFlags\"\\s+\"4\"");
            }
        }

        // Runs SteamCMD in its own window, which shows the progress. Blocks until it ends.
        public static void Install(Func<bool> cancelled)
        {
            // The first run updates SteamCMD itself and often fails with "Missing configuration".
            for (int attempt = 0; attempt < 10 && !cancelled(); ++attempt)
            {
                var info = new ProcessStartInfo(Paths.SteamCmd,
                    "+force_install_dir \"" + Paths.Server + "\" +login anonymous +app_update 222860 +quit")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(Paths.SteamCmd)
                };
                using (Process process = Process.Start(info))
                {
                    while (!process.WaitForExit(500))
                    {
                        if (cancelled())
                        {
                            process.Kill();
                            return;
                        }
                    }
                    if (process.ExitCode == 0 && IsInstalled)
                    {
                        return;
                    }
                }
            }
            if (!cancelled())
            {
                throw new InvalidOperationException(
                    "SteamCMD could not finish the download. Check the connection and the free disk space (10 GB), then try again.");
            }
        }

        public static bool IsPortBusy(int port)
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e => e.Port == port);
        }

        // hostPlays: the host joins from this PC. Steam counts srcds as Left 4 Dead 2 on the
        // same account, so it rejects the host's ticket a few seconds after joining ("No Steam
        // logon", failure code 8). -insecure skips that check; it also turns VAC off.
        public void Start(Settings settings, bool hostPlays)
        {
            var random = new byte[12];
            using (var generator = RandomNumberGenerator.Create())
            {
                generator.GetBytes(random);
            }
            m_rconPassword = BitConverter.ToString(random).Replace("-", "");
            m_port = settings.Port;
            ServerConfig.Apply(settings, m_rconPassword);

            TryDeleteConsoleLog();
            string args = "-console -condebug -game left4dead2 -port " + settings.Port
                + " -maxplayers " + Settings.MaxClients + " +sv_setmax " + Settings.MaxClients
                + (settings.IsCompetitive ? " -tickrate " + Settings.CompetitiveTickrate : "")
                + (hostPlays ? " -insecure" : "")
                + " +mp_gamemode " + settings.GameMode + " +map \"" + settings.Map + " " + settings.GameMode + "\"";
            m_process = Process.Start(new ProcessStartInfo(Paths.Srcds, args)
            {
                UseShellExecute = false,
                WorkingDirectory = Paths.Server
            });
        }

        // The last lines of the server's own window, to show why it does not start.
        public static string ConsoleTail()
        {
            try
            {
                using (var stream = new FileStream(s_consoleLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    stream.Seek(-Math.Min(stream.Length, 4096), SeekOrigin.End);
                    string[] lines = new StreamReader(stream).ReadToEnd().Split('\n')
                        .Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
                    return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 8)).Select(line => "  " + line));
                }
            }
            catch (IOException)
            {
                return "  (it wrote nothing)";
            }
        }

        private static void TryDeleteConsoleLog()
        {
            try
            {
                File.Delete(s_consoleLog);
            }
            catch (IOException)
            {
                // Another program has it open: the new lines go after the old ones.
            }
        }

        public string Command(string command)
        {
            return RconClient.Send(m_port, m_rconPassword, command);
        }

        public void Stop()
        {
            if (m_process == null)
            {
                return;
            }
            try
            {
                if (!m_process.HasExited)
                {
                    try
                    {
                        Command("quit");
                    }
                    catch (Exception)
                    {
                        // The connection drops when the server quits, and it may not be up yet.
                    }
                    if (!m_process.WaitForExit(6000))
                    {
                        m_process.Kill();
                        m_process.WaitForExit(3000);
                    }
                }
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
            m_process.Dispose();
            m_process = null;
        }
    }
}
