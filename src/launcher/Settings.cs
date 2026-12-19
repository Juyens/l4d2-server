using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace L4D2Launcher
{
    internal static class Paths
    {
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static readonly string Files = Path.Combine(Root, "files");
        public static readonly string Overlay = Path.Combine(Files, "overlay");
        public static readonly string CompetitiveOverlay = Path.Combine(Files, "overlay_competitive");
        public static readonly string SteamCmd = Path.Combine(Files, @"steamcmd\steamcmd.exe");
        public static readonly string PlayitDaemon = Path.Combine(Files, @"playit\playitd.exe");
        public static readonly string Server = Path.Combine(Root, "server");
        public static readonly string Game = Path.Combine(Server, "left4dead2");
        public static readonly string Srcds = Path.Combine(Server, "srcds.exe");
        public static readonly string Config = Path.Combine(Root, "config");
        public static readonly string SettingsFile = Path.Combine(Config, "settings.json");
        public static readonly string PlayitSecret = Path.Combine(Config, "playit.toml");
        public static readonly string PlayitLog = Path.Combine(Config, "playit.log");
    }

    public sealed class Settings
    {
        public const int MaxClients = 31;
        public const int MaxVersusTeam = 15;
        // Above 4 players ZoneMod runs with limits scaled by the launcher.
        public const int OfficialCompetitiveTeam = 4;
        public const string Competitive = "zonemod";
        // srcds runs at about 64 frames per second on Windows, so the usual 100 ticks would stutter.
        public const int CompetitiveTickrate = 60;
        public const int MaxCoopTeam = 20;

        public string Mode { get; set; }
        public int TeamSize { get; set; }
        public int Spectators { get; set; }
        public bool FillWithBots { get; set; }
        public bool HardInfectedAi { get; set; }
        public string Map { get; set; }
        public string Difficulty { get; set; }
        public string ServerName { get; set; }
        public string Password { get; set; }
        public int Port { get; set; }
        public bool UsePlayit { get; set; }
        public bool DisableVac { get; set; }

        public Settings()
        {
            Mode = "coop";
            TeamSize = 8;
            Spectators = 1;
            Map = "c1m1_hotel";
            Difficulty = "Normal";
            ServerName = "L4D2 with friends";
            Password = "";
            Port = 27015;
            UsePlayit = true;
        }

        public bool IsVersus
        {
            get { return Mode == "versus" || IsCompetitive; }
        }

        public bool IsCompetitive
        {
            get { return Mode == Competitive; }
        }

        public bool IsBigCompetitive
        {
            get { return IsCompetitive && TeamSize > OfficialCompetitiveTeam; }
        }

        // The mode the game itself runs.
        public string GameMode
        {
            get { return GameModeOf(Mode); }
        }

        // The ZoneMod variant for the team size.
        public string CompetitiveConfig
        {
            get { return IsBigCompetitive ? "zmbig" : TeamSize == 4 ? "zonemod" : "zm" + TeamSize + "v" + TeamSize; }
        }

        public static string GameModeOf(string mode)
        {
            return mode == Competitive ? "versus" : mode;
        }

        public static int MaxTeamOf(string mode)
        {
            return mode == "versus" || mode == Competitive ? MaxVersusTeam : MaxCoopTeam;
        }

        public int MaxTeam
        {
            get { return MaxTeamOf(Mode); }
        }

        // Human slots: bots are not counted here, but they share the 31 engine clients.
        public int PlayerSlots
        {
            get { return Math.Min(MaxClients, (IsVersus ? TeamSize * 2 : TeamSize) + Spectators); }
        }

        public void Normalize()
        {
            if (Mode != "versus" && Mode != "realism" && Mode != Competitive)
            {
                Mode = "coop";
            }
            TeamSize = Math.Max(1, Math.Min(MaxTeam, TeamSize));
            Spectators = Math.Max(0, Math.Min(8, Spectators));
            if (Port < 1024 || Port > 65535)
            {
                Port = 27015;
            }
            Map = CleanMap(Map);
            ServerName = CleanText(ServerName);
            Password = CleanText(Password).Replace(" ", "");
            if (Difficulty != "Easy" && Difficulty != "Hard" && Difficulty != "Impossible")
            {
                Difficulty = "Normal";
            }
        }

        public string CleanedMap()
        {
            return CleanMap(Map);
        }

        public static bool IsMapName(string value)
        {
            return CleanMap(value) == value;
        }

        // Map names end up on the server command line.
        private static string CleanMap(string value)
        {
            var sb = new StringBuilder();
            foreach (char c in value ?? "")
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }
            return sb.Length == 0 ? "c1m1_hotel" : sb.ToString();
        }

        // Quotes, semicolons and line breaks would let a value run as a console command.
        private static string CleanText(string value)
        {
            var sb = new StringBuilder();
            foreach (char c in value ?? "")
            {
                if (c != '"' && c != ';' && !char.IsControl(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Trim();
        }

        public static Settings Load()
        {
            Settings settings = null;
            try
            {
                if (File.Exists(Paths.SettingsFile))
                {
                    settings = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(Paths.SettingsFile));
                }
            }
            catch (Exception)
            {
                // A damaged settings file falls back to defaults.
            }
            settings = settings ?? new Settings();
            settings.Normalize();
            return settings;
        }

        public void Save()
        {
            Normalize();
            Directory.CreateDirectory(Paths.Config);
            File.WriteAllText(Paths.SettingsFile, new JavaScriptSerializer().Serialize(this));
        }
    }
}
