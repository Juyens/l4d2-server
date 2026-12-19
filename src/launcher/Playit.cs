using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace L4D2Launcher
{
    internal sealed class PlayitException : Exception
    {
        public readonly bool KeyRejected;

        public PlayitException(string message, bool keyRejected = false)
            : base(message)
        {
            KeyRejected = keyRejected;
        }
    }

    internal sealed class PlayitStatus
    {
        public string Address;
        public string Message;
    }

    // Linking, tunnel lookup and the agent process. The key stays in config\playit.toml.
    internal sealed class Playit : IDisposable
    {
        public const string AccountUrl = "https://playit.gg/account/tunnels";
        private const string c_newTunnelUrl = "https://playit.gg/account/setup/new-tunnel";
        private const string c_api = "https://api.playit.gg";
        private const string c_version = "2.1.1";
        // Known after the first successful FindTunnel.
        private static volatile string s_agentId;
        private Process m_daemon;

        public static bool IsLinked
        {
            get { return ReadSecret() != null; }
        }

        public bool IsRunning
        {
            get { return m_daemon != null && !m_daemon.HasExited; }
        }

        public static string NewClaimCode()
        {
            var bytes = new byte[5];
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(bytes);
            }
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        public static string ClaimUrl(string code)
        {
            return "https://playit.gg/claim/" + code;
        }

        // The website's new tunnel page, preset to this agent when its ID is known.
        public static string NewTunnelUrl()
        {
            string agentId = s_agentId;
            return agentId == null ? c_newTunnelUrl : c_newTunnelUrl + "?agent_id=" + Uri.EscapeDataString(agentId);
        }

        // Blocks until the user approves the claim in the browser. Returns false when cancelled.
        public static bool Link(string code, Func<bool> cancelled)
        {
            var setup = new Dictionary<string, object>
            {
                { "code", code },
                // The website only lets the user assign tunnels to this type of agent.
                { "agent_type", "assignable" },
                { "version", "playit " + c_version }
            };
            DateTime deadline = DateTime.UtcNow.AddMinutes(10);
            while (true)
            {
                if (cancelled())
                {
                    return false;
                }
                if (DateTime.UtcNow > deadline)
                {
                    throw new PlayitException("Timed out waiting for the approval on playit.gg.");
                }
                string state = Call("/claim/setup", setup, null) as string;
                if (state == "UserAccepted")
                {
                    break;
                }
                if (state == "UserRejected")
                {
                    throw new PlayitException("The link was rejected on playit.gg.");
                }
                Thread.Sleep(2000);
            }

            var exchange = new Dictionary<string, object> { { "code", code } };
            var data = Call("/claim/exchange", exchange, null) as Dictionary<string, object>;
            string secret = data == null ? null : Get(data, "secret_key") as string;
            if (secret == null || !Regex.IsMatch(secret, "^[0-9a-fA-F]+$"))
            {
                throw new PlayitException("playit returned an unexpected key.");
            }
            Directory.CreateDirectory(Paths.Config);
            File.WriteAllText(Paths.PlayitSecret, "secret_key = \"" + secret + "\"\n");
            return true;
        }

        public static void Unlink()
        {
            File.Delete(Paths.PlayitSecret);
            s_agentId = null;
        }

        public void Start()
        {
            if (IsRunning)
            {
                return;
            }
            var info = new ProcessStartInfo(Paths.PlayitDaemon,
                "--ipc stdio --secret-path \"" + Paths.PlayitSecret + "\" --log-path \"" + Paths.PlayitLog + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true
            };
            m_daemon = Process.Start(info);
            // The pipe has to be drained or the agent blocks on it.
            m_daemon.OutputDataReceived += delegate { };
            m_daemon.BeginOutputReadLine();
        }

        // Closing stdin asks the agent to stop; it also stops by itself if the launcher dies.
        public void Stop()
        {
            if (m_daemon == null)
            {
                return;
            }
            try
            {
                if (!m_daemon.HasExited)
                {
                    m_daemon.StandardInput.Close();
                    if (!m_daemon.WaitForExit(4000))
                    {
                        m_daemon.Kill();
                    }
                }
            }
            catch (Exception)
            {
                // Already gone.
            }
            m_daemon.Dispose();
            m_daemon = null;
        }

        public void Dispose()
        {
            Stop();
        }

        // Finds the UDP tunnel of this agent that points to the server port.
        public static PlayitStatus FindTunnel(int port)
        {
            var data = Call("/v1/agents/rundata", new Dictionary<string, object>(), ReadSecret()) as Dictionary<string, object>;
            if (data == null)
            {
                throw new PlayitException("playit sent an unexpected answer.");
            }
            s_agentId = Get(data, "agent_id") as string;

            string other = null;
            foreach (Dictionary<string, object> tunnel in Items(data, "tunnels"))
            {
                string proto = Get(tunnel, "port_type") as string;
                if (proto == "tcp")
                {
                    continue;
                }
                string disabled = Get(tunnel, "disabled_reason") as string;
                string address = Get(tunnel, "display_address") as string ?? "";
                // Without a local port the agent falls back to the public one.
                string localPort = AgentField(tunnel, "local_port") ?? address.Substring(address.LastIndexOf(':') + 1);
                if (localPort != port.ToString())
                {
                    other = "The playit tunnel points to local port " + localPort + ", but the server uses " + port + ".";
                    continue;
                }
                if (disabled != null)
                {
                    other = "The playit tunnel is disabled: " + disabled;
                    continue;
                }
                // srcds drops packets that come from 127.0.0.1, so a tunnel that delivers there
                // looks ready but nobody gets in. It has to deliver to this PC's network address.
                string localIp = AgentField(tunnel, "local_ip");
                if (localIp != null && localIp.StartsWith("127."))
                {
                    other = "The playit tunnel sends players to " + localIp + ", where the server ignores them. "
                        + "Press Open tunnels, edit the tunnel and set Local Address to " + RconClient.LocalAddress() + ".";
                    continue;
                }
                return new PlayitStatus { Address = address };
            }
            foreach (Dictionary<string, object> pending in Items(data, "pending"))
            {
                other = "playit is preparing the tunnel: " + (Get(pending, "status_msg") as string);
            }
            return new PlayitStatus { Message = other ?? "No tunnel yet. Press Create tunnel: type Left 4 Dead 2, local address " + RconClient.LocalAddress() + ", local port " + port + "." };
        }

        private static string AgentField(Dictionary<string, object> tunnel, string name)
        {
            var config = Get(tunnel, "agent_config") as Dictionary<string, object>;
            if (config == null)
            {
                return null;
            }
            foreach (Dictionary<string, object> field in Items(config, "fields"))
            {
                if (Get(field, "name") as string == name)
                {
                    return Get(field, "value") as string;
                }
            }
            return null;
        }

        private static string ReadSecret()
        {
            try
            {
                Match match = Regex.Match(File.ReadAllText(Paths.PlayitSecret), "secret_key\\s*=\\s*\"([0-9a-fA-F]+)\"");
                return match.Success ? match.Groups[1].Value : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static object Get(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) ? value : null;
        }

        private static IEnumerable<Dictionary<string, object>> Items(Dictionary<string, object> map, string key)
        {
            var list = Get(map, key) as System.Collections.IEnumerable;
            if (list == null)
            {
                yield break;
            }
            foreach (object item in list)
            {
                var entry = item as Dictionary<string, object>;
                if (entry != null)
                {
                    yield return entry;
                }
            }
        }

        private static object Call(string path, Dictionary<string, object> body, string secret)
        {
            var json = new JavaScriptSerializer();
            var request = (HttpWebRequest)WebRequest.Create(c_api + path);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Timeout = 15000;
            if (secret != null)
            {
                request.Headers[HttpRequestHeader.Authorization] = "Agent-Key " + secret;
            }
            byte[] payload = Encoding.UTF8.GetBytes(json.Serialize(body));
            using (Stream stream = request.GetRequestStream())
            {
                stream.Write(payload, 0, payload.Length);
            }

            string text;
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    text = ReadAll(response);
                }
            }
            catch (WebException error)
            {
                // Failures carry their JSON body with an error status code.
                if (error.Response == null)
                {
                    throw new PlayitException("Could not reach playit: " + error.Message);
                }
                using (error.Response)
                {
                    text = ReadAll(error.Response);
                }
            }

            Dictionary<string, object> result;
            try
            {
                result = json.Deserialize<Dictionary<string, object>>(text);
            }
            catch (ArgumentException)
            {
                throw new PlayitException("playit sent an unreadable answer.");
            }
            if (result != null && Get(result, "status") as string == "success")
            {
                return Get(result, "data");
            }
            string detail = result == null ? text : json.Serialize(Get(result, "data"));
            throw new PlayitException("playit error: " + detail, detail.Contains("InvalidAgentKey"));
        }

        private static string ReadAll(WebResponse response)
        {
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }
    }
}
