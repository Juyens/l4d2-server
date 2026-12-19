using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace L4D2Launcher
{
    internal sealed class Campaign
    {
        public string Title;
        public string File;
        // Null when the campaign did not come from the Steam Workshop.
        public string WorkshopId;
        // Map names by game mode, in playing order.
        public readonly Dictionary<string, List<string>> Maps = new Dictionary<string, List<string>>();

        public string WorkshopUrl
        {
            get { return WorkshopId == null ? null : "https://steamcommunity.com/sharedfiles/filedetails/?id=" + WorkshopId; }
        }

        // The first map for the mode, or null when the campaign does not support it.
        public string FirstMap(string mode)
        {
            List<string> maps;
            return Maps.TryGetValue(mode == "realism" ? "coop" : mode, out maps) ? maps[0] : null;
        }

        public bool Contains(string map)
        {
            return Maps.Values.Any(maps => maps.Contains(map, StringComparer.OrdinalIgnoreCase));
        }
    }

    // Finds the campaigns the host is subscribed to in the game and lends them to the server.
    internal static class CustomMaps
    {
        public const string BrowseUrl = "https://steamcommunity.com/workshop/browse/?appid=550&requiredtags%5B%5D=Campaigns";
        private const string c_prefix = "launcher_";
        private static readonly object c_lock = new object();
        private static readonly Dictionary<string, List<Campaign>> c_cache = new Dictionary<string, List<Campaign>>();

        private static string ServerAddons
        {
            get { return Path.Combine(Paths.Game, "addons"); }
        }

        public static List<Campaign> Scan()
        {
            var found = new List<Campaign>();
            lock (c_lock)
            {
                foreach (string folder in GameAddons().Concat(new[] { ServerAddons }).Where(Directory.Exists))
                {
                    foreach (FileInfo file in new DirectoryInfo(folder).GetFiles("*.vpk"))
                    {
                        if (file.Name.StartsWith(c_prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        string key = file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
                        List<Campaign> campaigns;
                        if (!c_cache.TryGetValue(key, out campaigns))
                        {
                            campaigns = Read(file.FullName);
                            c_cache[key] = campaigns;
                        }
                        found.AddRange(campaigns.Where(c => !found.Any(f => f.Title == c.Title)));
                    }
                }
            }
            return found.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static Campaign Find(string map)
        {
            return Scan().FirstOrDefault(c => c.Contains(map));
        }

        // Puts the campaign that holds the map in the server. Returns true when a file was added.
        public static bool Prepare(string map, bool removesOthers)
        {
            Campaign campaign = Find(map);
            bool isLent = campaign != null && !Path.GetDirectoryName(campaign.File).Equals(ServerAddons, StringComparison.OrdinalIgnoreCase);
            string target = isLent ? Path.Combine(ServerAddons, c_prefix + Path.GetFileName(campaign.File)) : null;
            if (removesOthers && Directory.Exists(ServerAddons))
            {
                // Campaigns can override each other's files, so only the one in use stays.
                foreach (string old in Directory.GetFiles(ServerAddons, c_prefix + "*.vpk"))
                {
                    if (!old.Equals(target, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(old);
                    }
                }
            }
            if (!isLent)
            {
                return false;
            }
            var source = new FileInfo(campaign.File);
            var existing = new FileInfo(target);
            if (existing.Exists && existing.Length == source.Length && existing.LastWriteTimeUtc == source.LastWriteTimeUtc)
            {
                return false;
            }
            Directory.CreateDirectory(ServerAddons);
            existing.Delete();
            // A hard link is instant and takes no space, but only works within one drive.
            if (!CreateHardLink(target, campaign.File, IntPtr.Zero))
            {
                File.Copy(campaign.File, target);
            }
            return true;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(string link, string target, IntPtr security);

        private static IEnumerable<string> GameAddons()
        {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam == null)
            {
                yield break;
            }
            var libraries = new List<string> { steam };
            try
            {
                string text = File.ReadAllText(Path.Combine(steam, @"steamapps\libraryfolders.vdf"));
                foreach (Match match in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
                }
            }
            catch (IOException)
            {
                // Only the main library is known then.
            }
            foreach (string library in libraries.Select(l => Path.GetFullPath(l)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string addons = Path.Combine(library, @"steamapps\common\Left 4 Dead 2\left4dead2\addons");
                yield return Path.Combine(addons, "workshop");
                yield return addons;
            }
        }

        private static List<Campaign> Read(string path)
        {
            var campaigns = new List<Campaign>();
            try
            {
                var missions = new List<string>();
                var maps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ReadPackage(path, missions, maps);
                string name = Path.GetFileNameWithoutExtension(path);
                bool isWorkshop = Path.GetFileName(Path.GetDirectoryName(path)).Equals("workshop", StringComparison.OrdinalIgnoreCase)
                    && Regex.IsMatch(name, "^[0-9]+$");
                foreach (string mission in missions)
                {
                    Campaign campaign = ParseMission(mission, maps);
                    if (campaign != null)
                    {
                        campaign.File = path;
                        campaign.WorkshopId = isWorkshop ? name : null;
                        campaigns.Add(campaign);
                    }
                }
            }
            catch (Exception)
            {
                // A broken or half downloaded package is skipped.
            }
            return campaigns;
        }

        // Collects the mission files and the names of the maps inside a VPK package.
        private static void ReadPackage(string path, List<string> missions, HashSet<string> maps)
        {
            using (var reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
            {
                if (reader.ReadUInt32() != 0x55aa1234)
                {
                    return;
                }
                uint version = reader.ReadUInt32();
                int treeSize = reader.ReadInt32();
                int headerSize = version == 2 ? 28 : 12;
                reader.BaseStream.Position = headerSize;
                using (var tree = new BinaryReader(new MemoryStream(reader.ReadBytes(treeSize))))
                {
                    string extension;
                    while ((extension = ReadText(tree)).Length > 0)
                    {
                        string folder;
                        while ((folder = ReadText(tree)).Length > 0)
                        {
                            string name;
                            while ((name = ReadText(tree)).Length > 0)
                            {
                                tree.ReadUInt32();
                                int preloadSize = tree.ReadUInt16();
                                int archive = tree.ReadUInt16();
                                uint offset = tree.ReadUInt32();
                                int length = tree.ReadInt32();
                                tree.ReadUInt16();
                                byte[] preload = tree.ReadBytes(preloadSize);
                                if (extension == "bsp" && folder == "maps")
                                {
                                    maps.Add(name);
                                }
                                // 0x7fff: the data is in this same file. Real mission files are a few KB.
                                else if (extension == "txt" && folder == "missions" && archive == 0x7fff && length < 1000000)
                                {
                                    reader.BaseStream.Position = headerSize + treeSize + offset;
                                    missions.Add(Encoding.UTF8.GetString(preload.Concat(reader.ReadBytes(length)).ToArray()));
                                }
                            }
                        }
                    }
                }
            }
        }

        private static string ReadText(BinaryReader reader)
        {
            var bytes = new List<byte>();
            byte value;
            while ((value = reader.ReadByte()) != 0)
            {
                bytes.Add(value);
            }
            return Encoding.UTF8.GetString(bytes.ToArray()).ToLowerInvariant();
        }

        // Mission files are Valve KeyValues: mission { DisplayTitle "x" modes { coop { 1 { Map "x" } } } }
        private static Campaign ParseMission(string text, HashSet<string> maps)
        {
            var campaign = new Campaign();
            var path = new List<string>();
            string key = null;
            foreach (Match token in Regex.Matches(text, "//[^\\n]*|\"([^\"]*)\"|([{}])|\\[[^\\]]*\\]|([^\\s{}\"]+)"))
            {
                if (token.Value.StartsWith("//") || token.Value.StartsWith("["))
                {
                    continue;
                }
                if (token.Value == "{")
                {
                    path.Add((key ?? "").ToLowerInvariant());
                    key = null;
                }
                else if (token.Value == "}")
                {
                    if (path.Count > 0)
                    {
                        path.RemoveAt(path.Count - 1);
                    }
                    key = null;
                }
                else if (key == null)
                {
                    key = token.Value.Trim('"');
                }
                else
                {
                    string value = token.Value.Trim('"').Trim();
                    if (path.Count == 1 && key.Equals("DisplayTitle", StringComparison.OrdinalIgnoreCase))
                    {
                        campaign.Title = value;
                    }
                    else if (path.Count == 4 && path[1] == "modes" && key.Equals("Map", StringComparison.OrdinalIgnoreCase))
                    {
                        List<string> list;
                        if (!campaign.Maps.TryGetValue(path[2], out list))
                        {
                            list = new List<string>();
                            campaign.Maps[path[2]] = list;
                        }
                        list.Add(value.ToLowerInvariant());
                    }
                    key = null;
                }
            }
            // Packages may also carry edited missions of the official campaigns, without their maps.
            foreach (string mode in campaign.Maps.Keys.ToList())
            {
                if (!maps.Contains(campaign.Maps[mode][0]) || !Settings.IsMapName(campaign.Maps[mode][0]))
                {
                    campaign.Maps.Remove(mode);
                }
            }
            if (!campaign.Maps.ContainsKey("coop") && !campaign.Maps.ContainsKey("versus"))
            {
                return null;
            }
            if (string.IsNullOrEmpty(campaign.Title) || campaign.Title.StartsWith("#"))
            {
                campaign.Title = campaign.Maps.Values.First()[0];
            }
            return campaign;
        }
    }
}
