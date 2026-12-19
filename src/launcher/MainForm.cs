using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace L4D2Launcher
{
    internal sealed class MainForm : Form
    {
        private sealed class Choice
        {
            public readonly string Value;
            private readonly string m_label;

            public Choice(string value, string label)
            {
                Value = value;
                m_label = label;
            }

            public override string ToString()
            {
                return m_label;
            }
        }

        private static readonly Choice[] c_modes =
        {
            new Choice("coop", "Campaign (co-op)"),
            new Choice("realism", "Campaign (realism)"),
            new Choice("versus", "Versus"),
            new Choice(Settings.Competitive, "Competitive (ZoneMod)")
        };

        private static readonly Choice[] c_difficulties =
        {
            new Choice("Easy", "Easy"),
            new Choice("Normal", "Normal"),
            new Choice("Hard", "Advanced"),
            new Choice("Impossible", "Expert")
        };

        private static readonly Choice[] c_maps =
        {
            new Choice("c1m1_hotel", "Dead Center"),
            new Choice("c2m1_highway", "Dark Carnival"),
            new Choice("c3m1_plankcountry", "Swamp Fever"),
            new Choice("c4m1_milltown_a", "Hard Rain"),
            new Choice("c5m1_waterfront", "The Parish"),
            new Choice("c6m1_riverbank", "The Passing"),
            new Choice("c7m1_docks", "The Sacrifice"),
            new Choice("c8m1_apartment", "No Mercy"),
            new Choice("c9m1_alleys", "Crash Course"),
            new Choice("c10m1_caves", "Death Toll"),
            new Choice("c11m1_greenhouse", "Dead Air"),
            new Choice("c12m1_hilltop", "Blood Harvest"),
            new Choice("c13m1_alpinecreek", "Cold Stream"),
            new Choice("c14m1_junkyard", "The Last Stand")
        };

        private readonly Settings m_settings = Settings.Load();
        private readonly GameServer m_server = new GameServer();
        private readonly Playit m_playit = new Playit();
        private readonly System.Windows.Forms.Timer m_timer = new System.Windows.Forms.Timer();

        private readonly ComboBox m_mode = new ComboBox();
        private readonly NumericUpDown m_teamSize = new NumericUpDown();
        private readonly NumericUpDown m_spectators = new NumericUpDown();
        private readonly CheckBox m_fill = new CheckBox();
        private readonly CheckBox m_hardAi = new CheckBox();
        private readonly CheckBox m_disableVac = new CheckBox();
        private readonly ComboBox m_map = new ComboBox();
        private readonly LinkLabel m_getMaps = new LinkLabel();
        private List<Campaign> m_campaigns = new List<Campaign>();
        // Team size to go back to after a mode with a lower limit; 0 when there is none.
        private int m_largerTeam;
        private readonly ComboBox m_difficulty = new ComboBox();
        private readonly TextBox m_name = new TextBox();
        private readonly TextBox m_password = new TextBox();
        private readonly NumericUpDown m_port = new NumericUpDown();
        private readonly CheckBox m_usePlayit = new CheckBox();
        private readonly Label m_summary = new Label();
        private readonly Label m_playitStatus = new Label();
        private readonly Button m_link = new Button();
        private readonly Button m_tunnels = new Button();
        private readonly TextBox m_address = new TextBox();
        private readonly Button m_copy = new Button();
        private readonly Button m_start = new Button();
        private readonly Button m_changeMap = new Button();
        private readonly TextBox m_command = new TextBox();
        private readonly Button m_send = new Button();
        private readonly TextBox m_log = new TextBox();
        private readonly GroupBox m_options = new GroupBox();

        private bool m_isBusy;
        private bool m_wasRunning;
        private bool m_isPolling;
        private int m_ticks;
        private volatile bool m_isClosing;
        private volatile bool m_isLinking;
        // Set while no start, download or stop is running in the background.
        private readonly ManualResetEvent m_workerIdle = new ManualResetEvent(true);

        public MainForm(bool autoStart)
        {
            Text = "L4D2 Server";
            Icon = new Icon(GetType().Assembly.GetManifestResourceStream("app.ico"));
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7f, 15f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 640);

            BuildOptions();
            BuildPlayit();
            BuildControls();
            LoadSettings();
            UpdateState();

            // Back from the Workshop there may be new campaigns.
            Activated += delegate { ScanMaps(); };
            m_timer.Interval = 1000;
            m_timer.Tick += delegate { OnTick(); };
            m_timer.Start();
            Shown += delegate
            {
                WarnAboutPath();
                ScanMaps();
                if (autoStart)
                {
                    StartServer(false);
                }
            };
        }

        private void BuildOptions()
        {
            m_options.Text = "Game";
            m_options.SetBounds(12, 8, 536, 236);
            Controls.Add(m_options);

            AddRow(m_options, "Mode", m_mode, 24);
            m_mode.DropDownStyle = ComboBoxStyle.DropDownList;
            m_mode.Items.AddRange(c_modes);
            AddRow(m_options, "Players per team", m_teamSize, 53);
            m_teamSize.Minimum = 1;
            AddRow(m_options, "Map", m_map, 82);
            m_map.Items.AddRange(c_maps);
            m_map.DropDownWidth = 300;
            m_map.MaxDropDownItems = 25;
            m_getMaps.Text = "Get custom campaigns";
            m_getMaps.AutoSize = true;
            m_getMaps.Location = new Point(350, 143);
            m_options.Controls.Add(m_getMaps);
            m_getMaps.LinkClicked += delegate
            {
                OpenUrl(CustomMaps.BrowseUrl);
                Log("Subscribe to a campaign, open Left 4 Dead 2 so it downloads, and it shows up in the Map list.");
            };
            m_map.TextChanged += delegate { UpdateSummary(); };
            AddRow(m_options, "Difficulty", m_difficulty, 111);
            m_difficulty.DropDownStyle = ComboBoxStyle.DropDownList;
            m_difficulty.Items.AddRange(c_difficulties);
            AddRow(m_options, "Server name", m_name, 140);
            AddRow(m_options, "Password (optional)", m_password, 169);

            AddLabel(m_options, "Spectator slots", 350, 56);
            m_spectators.SetBounds(464, 53, 56, 23);
            m_spectators.Maximum = 8;
            m_options.Controls.Add(m_spectators);
            AddLabel(m_options, "Port", 350, 85);
            m_port.SetBounds(444, 82, 76, 23);
            m_port.Minimum = 1024;
            m_port.Maximum = 65535;
            m_options.Controls.Add(m_port);
            m_fill.Text = "Fill teams with bots";
            m_fill.SetBounds(350, 23, 175, 24);
            m_options.Controls.Add(m_fill);
            m_hardAi.Text = "Hard infected AI";
            m_hardAi.SetBounds(350, 110, 175, 24);
            m_options.Controls.Add(m_hardAi);
            m_disableVac.Text = "Turn VAC off";
            m_disableVac.SetBounds(350, 168, 175, 24);
            m_options.Controls.Add(m_disableVac);

            m_summary.SetBounds(12, 194, 512, 40);
            m_summary.ForeColor = SystemColors.GrayText;
            m_options.Controls.Add(m_summary);

            m_mode.SelectedIndexChanged += delegate { UpdateLimits(); };
            m_teamSize.ValueChanged += delegate { UpdateSummary(); };
            m_spectators.ValueChanged += delegate { UpdateSummary(); };
            m_fill.CheckedChanged += delegate { UpdateSummary(); };
        }

        private void BuildPlayit()
        {
            var box = new GroupBox { Text = "Internet access (playit.gg)" };
            box.SetBounds(12, 252, 536, 122);
            Controls.Add(box);

            m_usePlayit.Text = "Share through playit";
            m_usePlayit.SetBounds(14, 22, 170, 24);
            box.Controls.Add(m_usePlayit);
            m_link.SetBounds(290, 20, 110, 27);
            box.Controls.Add(m_link);
            m_tunnels.SetBounds(408, 20, 112, 27);
            box.Controls.Add(m_tunnels);
            m_playitStatus.SetBounds(12, 52, 512, 32);
            box.Controls.Add(m_playitStatus);
            AddLabel(box, "Friends type", 12, 91);
            m_address.SetBounds(100, 88, 300, 23);
            m_address.ReadOnly = true;
            box.Controls.Add(m_address);
            m_copy.Text = "Copy";
            m_copy.SetBounds(408, 86, 112, 27);
            box.Controls.Add(m_copy);

            m_usePlayit.CheckedChanged += delegate
            {
                SyncAgent();
                UpdateState();
            };
            m_link.Click += delegate { LinkOrUnlink(); };
            m_tunnels.Click += delegate { OpenUrl(m_address.Text.Length > 0 ? Playit.AccountUrl : Playit.NewTunnelUrl()); };
            m_copy.Click += delegate
            {
                if (m_address.Text.Length > 0)
                {
                    Clipboard.SetText(Invitation());
                }
            };
        }

        private void BuildControls()
        {
            m_start.SetBounds(12, 384, 260, 40);
            m_start.Font = new Font(Font, FontStyle.Bold);
            Controls.Add(m_start);
            m_changeMap.Text = "Change map now";
            m_changeMap.SetBounds(288, 384, 260, 40);
            Controls.Add(m_changeMap);

            m_log.SetBounds(12, 434, 536, 164);
            m_log.Multiline = true;
            m_log.ReadOnly = true;
            m_log.ScrollBars = ScrollBars.Vertical;
            m_log.BackColor = SystemColors.Window;
            Controls.Add(m_log);
            m_command.SetBounds(12, 606, 430, 23);
            Controls.Add(m_command);
            m_send.Text = "Send";
            m_send.SetBounds(450, 604, 98, 27);
            Controls.Add(m_send);

            m_start.Click += delegate
            {
                if (m_server.IsRunning)
                {
                    StopServer();
                }
                else
                {
                    StartServer(true);
                }
            };
            m_changeMap.Click += delegate { ChangeMap(); };
            m_send.Click += delegate { SendTypedCommand(); };
            m_command.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendTypedCommand();
                }
            };
        }

        private static void AddLabel(Control parent, string text, int x, int y)
        {
            parent.Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y) });
        }

        private static void AddRow(Control parent, string text, Control control, int y)
        {
            AddLabel(parent, text, 12, y + 3);
            control.SetBounds(150, y, 185, 23);
            parent.Controls.Add(control);
        }

        private static void Select(ComboBox box, string value)
        {
            box.SelectedItem = box.Items.Cast<Choice>().FirstOrDefault(c => c.Value == value);
        }

        private string SelectedMap()
        {
            var choice = m_map.SelectedItem as Choice;
            if (choice != null && choice.ToString() == m_map.Text)
            {
                return choice.Value;
            }
            Choice typed = m_map.Items.Cast<Choice>().FirstOrDefault(c => c.ToString().Equals(m_map.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            // Anything else is taken as a map name.
            return typed != null ? typed.Value : new Settings { Map = m_map.Text }.CleanedMap().ToLowerInvariant();
        }

        private string SelectedMode()
        {
            return ((Choice)m_mode.SelectedItem).Value;
        }

        private Campaign SelectedCampaign()
        {
            string map = SelectedMap();
            return m_campaigns.FirstOrDefault(c => c.Contains(map));
        }

        private void ScanMaps()
        {
            List<Campaign> campaigns = null;
            RunInBackground(
                delegate { campaigns = CustomMaps.Scan(); },
                delegate(Exception error)
                {
                    if (error == null && !m_map.DroppedDown && !campaigns.Select(c => c.File + c.Title).SequenceEqual(m_campaigns.Select(c => c.File + c.Title)))
                    {
                        m_campaigns = campaigns;
                        FillMaps();
                    }
                });
        }

        // Lists the official campaigns and the custom ones that support the selected mode.
        private void FillMaps()
        {
            string map = SelectedMap();
            string mode = Settings.GameModeOf(SelectedMode());
            Campaign campaign = SelectedCampaign();
            m_map.BeginUpdate();
            m_map.Items.Clear();
            m_map.Items.AddRange(c_maps);
            foreach (Campaign custom in m_campaigns.Where(c => c.FirstMap(mode) != null))
            {
                m_map.Items.Add(new Choice(custom.FirstMap(mode), custom.Title + " (custom)"));
            }
            m_map.EndUpdate();
            Select(m_map, map);
            if (m_map.SelectedItem == null)
            {
                if (campaign != null && campaign.FirstMap(mode) == null)
                {
                    m_map.SelectedIndex = 0;
                }
                else
                {
                    m_map.Text = map;
                }
            }
            UpdateSummary();
        }

        // What friends need, ready to paste in a chat. They cannot join a custom campaign without its files.
        private string Invitation()
        {
            string map = m_server.IsRunning ? m_settings.Map : SelectedMap();
            Campaign campaign = m_campaigns.FirstOrDefault(c => c.Contains(map));
            if (campaign == null || campaign.WorkshopUrl == null)
            {
                return m_address.Text;
            }
            return "Custom campaign: " + campaign.Title + "\r\n"
                + "1. Subscribe, then open Left 4 Dead 2 and wait for the download: " + campaign.WorkshopUrl + "\r\n"
                + "2. In the game console: " + m_address.Text;
        }

        private void ChangeMap()
        {
            string map = SelectedMap();
            string reply = null;
            m_isBusy = true;
            UpdateState();
            Log("Changing to " + map + "...");
            RunServerWork(
                delegate
                {
                    if (CustomMaps.Prepare(map, false))
                    {
                        // The running server only looks for new packages when told to.
                        m_server.Command("update_addon_paths");
                        m_server.Command("mission_reload");
                    }
                    CheckMap(map);
                    reply = m_server.Command("changelevel " + map);
                },
                delegate(Exception error)
                {
                    m_isBusy = false;
                    string text = error != null ? error.Message : reply.Trim();
                    if (text.Length > 0)
                    {
                        Log(text);
                    }
                    if (error == null)
                    {
                        m_settings.Map = map;
                    }
                    UpdateState();
                });
        }

        private static void CheckMap(string map)
        {
            if (!GameServer.HasMap(map) && CustomMaps.Find(map) == null)
            {
                throw new InvalidOperationException("Map " + map + " is not on this PC. Subscribe to it in the Workshop and open the game once so it downloads.");
            }
        }

        private void LoadSettings()
        {
            Select(m_mode, m_settings.Mode);
            UpdateLimits();
            m_teamSize.Value = m_settings.TeamSize;
            m_spectators.Value = m_settings.Spectators;
            m_fill.Checked = m_settings.FillWithBots;
            m_hardAi.Checked = m_settings.HardInfectedAi;
            m_disableVac.Checked = m_settings.DisableVac;
            m_port.Value = m_settings.Port;
            Select(m_map, m_settings.Map);
            if (m_map.SelectedItem == null)
            {
                m_map.Text = m_settings.Map;
            }
            Select(m_difficulty, m_settings.Difficulty);
            m_name.Text = m_settings.ServerName;
            m_password.Text = m_settings.Password;
            m_usePlayit.Checked = m_settings.UsePlayit;
            UpdateSummary();
        }

        private void ReadSettings()
        {
            m_settings.Mode = ((Choice)m_mode.SelectedItem).Value;
            m_settings.TeamSize = (int)m_teamSize.Value;
            m_settings.Spectators = (int)m_spectators.Value;
            m_settings.FillWithBots = m_fill.Checked;
            m_settings.HardInfectedAi = m_hardAi.Checked;
            m_settings.DisableVac = m_disableVac.Checked;
            m_settings.Port = (int)m_port.Value;
            m_settings.Map = SelectedMap();
            m_settings.Difficulty = ((Choice)m_difficulty.SelectedItem).Value;
            m_settings.ServerName = m_name.Text;
            m_settings.Password = m_password.Text;
            m_settings.UsePlayit = m_usePlayit.Checked;
            m_settings.Normalize();
        }

        private void UpdateLimits()
        {
            int team = (int)m_teamSize.Value;
            int limit = Settings.MaxTeamOf(SelectedMode());
            m_teamSize.Maximum = limit;
            if (team > limit)
            {
                m_largerTeam = team;
            }
            else if (m_largerTeam > 0 && m_largerTeam <= limit)
            {
                m_teamSize.Value = m_largerTeam;
                m_largerTeam = 0;
            }
            UpdateModeOptions();
            FillMaps();
            UpdateSummary();
        }

        // ZoneMod brings its own rules, so the options it would override are off.
        private void UpdateModeOptions()
        {
            string mode = SelectedMode();
            bool isCompetitive = mode == Settings.Competitive;
            m_fill.Enabled = !m_server.IsRunning && !isCompetitive;
            m_difficulty.Enabled = !m_server.IsRunning && !isCompetitive;
            m_hardAi.Enabled = !m_server.IsRunning && !isCompetitive && mode != "versus";
            m_disableVac.Enabled = !m_server.IsRunning;
        }

        private void UpdateSummary()
        {
            if (m_mode.SelectedItem == null)
            {
                return;
            }
            int size = (int)m_teamSize.Value;
            if (SelectedMode() == Settings.Competitive)
            {
                m_summary.Text = size + " vs " + size + " with ZoneMod rules. Everyone types !ready in chat to start."
                    + (size > Settings.OfficialCompetitiveTeam
                        ? "\r\nUnofficial size: limits scale from 4 vs 4. Blocks skins and weapon mods."
                        : "\r\nThe server blocks custom skins, sounds and weapon mods.");
            }
            else if (SelectedMode() == "versus")
            {
                bool isLarge = size * 2 + (int)m_spectators.Value > 24;
                m_summary.Text = size + " vs " + size + ". In game: !infected and !join switch teams."
                    + (isLarge ? "\r\nClose to the 31 slot engine limit, so expect less stability." : "")
                    + (m_fill.Checked && size > 8 ? "\r\nBots take slots: late players may not be able to join." : "");
            }
            else
            {
                m_summary.Text = size + " survivors. Infected and Tank health scale with the number of survivors.";
            }
            Campaign campaign = SelectedCampaign();
            if (campaign != null && campaign.WorkshopUrl != null)
            {
                m_summary.Text = m_summary.Text.Split('\r')[0] + "\r\nFriends need this campaign: Copy adds its Workshop link.";
            }
        }

        private void WarnAboutPath()
        {
            if (Paths.Root.Any(c => c > 127))
            {
                Log("Warning: this folder path has accents or special characters. Move it to something like C:\\L4D2-Server if the server fails.");
            }
        }

        private void UpdateState()
        {
            bool isRunning = m_server.IsRunning;
            m_start.Enabled = !m_isBusy;
            m_start.Text = isRunning ? "Stop server" : GameServer.IsInstalled ? "Start server" : "Download and start server";
            m_options.Enabled = !m_isBusy;
            foreach (Control control in new Control[] { m_mode, m_teamSize, m_spectators, m_fill, m_difficulty, m_name, m_password, m_port })
            {
                control.Enabled = !isRunning;
            }
            UpdateModeOptions();
            m_changeMap.Enabled = isRunning && !m_isBusy;
            m_command.Enabled = isRunning;
            m_send.Enabled = isRunning;
            m_link.Text = m_isLinking ? "Cancel" : Playit.IsLinked ? "Unlink" : "Link playit";
            m_link.Enabled = !isRunning && !m_isBusy;
            UpdateTunnelButton();
            if (!m_usePlayit.Checked)
            {
                m_playitStatus.Text = "Off: only players on your network can join.";
            }
            else if (!m_isLinking && !Playit.IsLinked)
            {
                m_playitStatus.Text = "Not linked. Press Link playit and approve it in the browser.";
            }
        }

        private void UpdateTunnelButton()
        {
            m_tunnels.Text = m_address.Text.Length > 0 ? "Open tunnels" : "Create tunnel";
            m_tunnels.Enabled = Playit.IsLinked && !m_isLinking;
            m_copy.Enabled = m_address.Text.Length > 0;
        }

        private void OnTick()
        {
            ++m_ticks;
            if (m_wasRunning && !m_isBusy && !m_server.IsRunning)
            {
                m_wasRunning = false;
                m_server.Stop();
                Log("The server has closed. Its last lines:\n" + GameServer.ConsoleTail());
                UpdateState();
            }
            if (m_ticks % 5 == 1)
            {
                SyncAgent();
            }
            if (m_ticks % 5 == 1 && m_usePlayit.Checked && Playit.IsLinked && !m_isLinking)
            {
                PollTunnel();
            }
        }

        // The agent runs whenever the launcher is linked, not only with the server:
        // the website needs it online to create the tunnel.
        private void SyncAgent()
        {
            bool isWanted = m_usePlayit.Checked && Playit.IsLinked && !m_isClosing;
            if (isWanted && !m_playit.IsRunning)
            {
                try
                {
                    m_playit.Start();
                }
                catch (Exception error)
                {
                    Log("Could not start the playit agent: " + error.Message);
                }
            }
            else if (!isWanted && m_playit.IsRunning)
            {
                m_playit.Stop();
            }
        }

        private string ConnectCommand(string address)
        {
            return (m_settings.Password.Length > 0 ? "password " + m_settings.Password + "; " : "") + "connect " + address;
        }

        private void PollTunnel()
        {
            if (m_isPolling)
            {
                return;
            }
            m_isPolling = true;
            int port = (int)m_port.Value;
            PlayitStatus status = null;
            RunInBackground(
                delegate { status = Playit.FindTunnel(port); },
                delegate(Exception error)
                {
                    m_isPolling = false;
                    if (!m_usePlayit.Checked)
                    {
                        return;
                    }
                    var playitError = error as PlayitException;
                    if (playitError != null && playitError.KeyRejected)
                    {
                        m_playitStatus.Text = "playit no longer accepts this link. Press Unlink and link again.";
                    }
                    else if (error != null)
                    {
                        m_playitStatus.Text = error.Message;
                    }
                    else if (status.Address == null)
                    {
                        m_address.Text = "";
                        m_playitStatus.Text = status.Message;
                    }
                    else
                    {
                        m_address.Text = ConnectCommand(status.Address);
                        m_playitStatus.Text = m_server.IsRunning && m_playit.IsRunning ? "Tunnel online." : "Tunnel ready. Start the server.";
                    }
                    UpdateTunnelButton();
                });
        }

        private void LinkOrUnlink()
        {
            if (m_isLinking)
            {
                m_isLinking = false;
                return;
            }
            if (Playit.IsLinked)
            {
                if (MessageBox.Show(this, "Remove the playit key from this folder?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes)
                {
                    m_playit.Stop();
                    Playit.Unlink();
                    m_address.Text = "";
                    UpdateState();
                }
                return;
            }

            string code = Playit.NewClaimCode();
            bool isLinked = false;
            m_isLinking = true;
            m_playitStatus.Text = "Waiting for you to approve it in the browser...";
            UpdateState();
            OpenUrl(Playit.ClaimUrl(code));
            RunInBackground(
                delegate { isLinked = Playit.Link(code, () => !m_isLinking || m_isClosing); },
                delegate(Exception error)
                {
                    m_isLinking = false;
                    UpdateState();
                    if (error != null)
                    {
                        Log(error.Message);
                    }
                    else if (isLinked)
                    {
                        SyncAgent();
                        m_playitStatus.Text = "Linked. Looking for the tunnel...";
                        Log("playit linked. If you have no tunnel yet, press Create tunnel: type Left 4 Dead 2, local port " + m_port.Value + ".");
                        PollTunnel();
                    }
                });
        }

        private void StartServer(bool asksToPlay)
        {
            if (m_isBusy || m_server.IsRunning)
            {
                return;
            }
            ReadSettings();
            m_settings.Save();
            if (GameServer.IsPortBusy(m_settings.Port))
            {
                if (GameClient.IsRunning)
                {
                    Log("Left 4 Dead 2 is using port " + m_settings.Port + ". Close the game and press Start server: the launcher opens it on another port.");
                    return;
                }
                Log("Port " + m_settings.Port + " is in use. Close the other server or the game, or choose another port.");
                return;
            }

            bool opensGame = false;
            if (asksToPlay && GameClient.IsInstalled && !GameClient.IsRunning)
            {
                DialogResult answer = MessageBox.Show(this,
                    "Will you play on this PC too?\n\nSteam cannot open Left 4 Dead 2 while the server is running, so the launcher opens the game first.",
                    Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel)
                {
                    return;
                }
                opensGame = answer == DialogResult.Yes;
            }

            m_isBusy = true;
            bool needsInstall = !GameServer.IsInstalled;
            Log(needsInstall ? "Downloading the server from Steam (about 5 GB). Leave the SteamCMD window open; if it stays stuck, close it and it resumes." : opensGame ? "Opening Left 4 Dead 2. The server starts when the game has loaded..." : "Starting the server...");
            UpdateState();
            RunServerWork(
                delegate
                {
                    if (needsInstall)
                    {
                        GameServer.Install(() => m_isClosing);
                    }
                    CustomMaps.Prepare(m_settings.Map, true);
                    CheckMap(m_settings.Map);
                    if (opensGame && !m_isClosing)
                    {
                        GameClient.Open(m_settings.Port, () => m_isClosing);
                    }
                    if (!m_isClosing)
                    {
                        m_server.Start(m_settings);
                    }
                },
                delegate(Exception error)
                {
                    m_isBusy = false;
                    if (error != null)
                    {
                        Log(error.Message);
                    }
                    else
                    {
                        m_wasRunning = true;
                        Log("Server starting: " + m_settings.Mode + ", " + m_settings.PlayerSlots + " player slots, map " + m_settings.Map + ".");
                        AnnounceWhenReady();
                        SyncAgent();
                    }
                    UpdateState();
                });
        }

        // Loads the ZoneMod rules right away, so the map does not restart on the first player.
        private void LoadMatch()
        {
            for (int i = 0; i < 40 && m_server.IsRunning; ++i)
            {
                try
                {
                    // The server does not answer while it swaps its plugins.
                    if (m_server.Command("l4d_ready_cfg_name").IndexOf("zonemod", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        // The map restarts a few seconds after the rules are in.
                        Thread.Sleep(10000);
                        m_server.Command("status");
                        return;
                    }
                    if (i % 10 == 0)
                    {
                        m_server.Command("sm_forcematch " + m_settings.CompetitiveConfig);
                    }
                }
                catch (Exception)
                {
                    // Still loading.
                }
                Thread.Sleep(2000);
            }
        }

        // The first start of a map takes a while; RCON answers once the server accepts players.
        private void AnnounceWhenReady()
        {
            bool isReady = false;
            RunInBackground(
                delegate
                {
                    DateTime warning = DateTime.UtcNow.AddSeconds(90);
                    while (!isReady && m_server.IsRunning)
                    {
                        if (DateTime.UtcNow > warning)
                        {
                            warning = DateTime.MaxValue;
                            LogFromWorker("The server is taking long, still waiting. Its last lines:\n" + GameServer.ConsoleTail());
                        }
                        Thread.Sleep(2000);
                        try
                        {
                            m_server.Command("status");
                            isReady = true;
                        }
                        catch (Exception)
                        {
                            // Still loading.
                        }
                    }
                    if (isReady && m_settings.IsCompetitive)
                    {
                        LoadMatch();
                    }
                },
                delegate
                {
                    if (isReady)
                    {
                        // srcds ignores packets that come from 127.0.0.1 itself.
                        Log("Server ready. From this PC, join with: " + ConnectCommand(RconClient.LocalAddress() + ":" + m_settings.Port));
                        if (GameClient.IsRunning && !m_settings.DisableVac)
                        {
                            Log("If the server drops you with \"No Steam logon\", stop it, tick Turn VAC off and start it again.");
                        }
                    }
                });
        }

        private void StopServer()
        {
            m_isBusy = true;
            m_wasRunning = false;
            Log("Stopping...");
            UpdateState();
            RunServerWork(
                delegate
                {
                    m_server.Stop();
                },
                delegate
                {
                    m_isBusy = false;
                    Log("Server stopped.");
                    UpdateState();
                });
        }

        private void SendTypedCommand()
        {
            string command = m_command.Text.Trim();
            if (command.Length > 0)
            {
                m_command.Clear();
                SendCommand(command);
            }
        }

        private void SendCommand(string command)
        {
            string reply = null;
            Log("> " + command);
            RunInBackground(
                delegate { reply = m_server.Command(command); },
                delegate(Exception error)
                {
                    string text = error != null ? error.Message : reply.Trim();
                    if (text.Length > 0)
                    {
                        Log(text);
                    }
                });
        }

        private void LogFromWorker(string text)
        {
            try
            {
                BeginInvoke(new Action(delegate { Log(text); }));
            }
            catch (InvalidOperationException)
            {
                // The window closed meanwhile.
            }
        }

        private void Log(string text)
        {
            m_log.AppendText(text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n");
        }

        private static void OpenUrl(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        // Runs work off the UI thread, then done on it with the exception or null.
        private void RunInBackground(Action work, Action<Exception> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Exception error = null;
                try
                {
                    work();
                }
                catch (Exception caught)
                {
                    error = caught;
                }
                try
                {
                    BeginInvoke(done, error);
                }
                catch (InvalidOperationException)
                {
                    // The window closed meanwhile.
                }
            });
        }

        // Closing the window waits for this kind of work, so nothing is left half started.
        private void RunServerWork(Action work, Action<Exception> done)
        {
            m_workerIdle.Reset();
            RunInBackground(
                delegate
                {
                    try
                    {
                        work();
                    }
                    finally
                    {
                        m_workerIdle.Set();
                    }
                },
                done);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (m_server.IsRunning && e.CloseReason == CloseReason.UserClosing
                && MessageBox.Show(this, "Closing stops the server for everyone. Close it?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            m_isClosing = true;
            m_timer.Stop();
            m_workerIdle.WaitOne(20000);
            m_playit.Stop();
            m_server.Stop();
            ReadSettings();
            m_settings.Save();
            base.OnFormClosing(e);
        }
    }
}
