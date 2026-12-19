using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace L4D2Launcher
{
    // Minimal Source RCON client, one connection per command.
    internal static class RconClient
    {
        private const int c_auth = 3;
        private const int c_exec = 2;
        private const int c_authResponse = 2;

        public static string Send(int port, string password, string command)
        {
            using (var client = new TcpClient())
            {
                client.Connect(ListeningAddress(port), port);
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                NetworkStream stream = client.GetStream();

                Write(stream, 1, c_auth, password);
                Packet reply;
                do
                {
                    reply = Read(stream);
                }
                while (reply.Type != c_authResponse);
                if (reply.Id == -1)
                {
                    throw new InvalidOperationException("The server rejected the RCON password.");
                }

                Write(stream, 2, c_exec, command);
                // An empty second command marks the end of a long, split response.
                Write(stream, 3, c_exec, "");
                var sb = new StringBuilder();
                while (true)
                {
                    reply = Read(stream);
                    if (reply.Id == 3)
                    {
                        return sb.ToString();
                    }
                    sb.Append(reply.Body);
                }
            }
        }

        // srcds takes commands on a single address. With Hamachi, a VPN or several network cards
        // there is no telling which one it picked, so ask Windows.
        private static IPAddress ListeningAddress(int port)
        {
            foreach (IPEndPoint listener in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (listener.Port == port && listener.AddressFamily == AddressFamily.InterNetwork)
                {
                    return listener.Address.Equals(IPAddress.Any) ? IPAddress.Loopback : listener.Address;
                }
            }
            throw new InvalidOperationException("The server does not take commands yet.");
        }

        public static string LocalAddress()
        {
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    // Connecting a UDP socket sends nothing; it only picks the outgoing interface.
                    socket.Connect("10.255.255.255", 9);
                    return ((System.Net.IPEndPoint)socket.LocalEndPoint).Address.ToString();
                }
            }
            catch (SocketException)
            {
                return "127.0.0.1";
            }
        }

        private static void Write(Stream stream, int id, int type, string body)
        {
            byte[] text = Encoding.UTF8.GetBytes(body);
            using (var buffer = new MemoryStream())
            {
                var writer = new BinaryWriter(buffer);
                writer.Write(text.Length + 10);
                writer.Write(id);
                writer.Write(type);
                writer.Write(text);
                writer.Write((short)0);
                byte[] data = buffer.ToArray();
                stream.Write(data, 0, data.Length);
            }
        }

        private static Packet Read(Stream stream)
        {
            int size = BitConverter.ToInt32(ReadExact(stream, 4), 0);
            if (size < 10 || size > 65536)
            {
                throw new IOException("Unexpected RCON packet.");
            }
            byte[] data = ReadExact(stream, size);
            return new Packet
            {
                Id = BitConverter.ToInt32(data, 0),
                Type = BitConverter.ToInt32(data, 4),
                Body = Encoding.UTF8.GetString(data, 8, size - 10)
            };
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            var data = new byte[count];
            int done = 0;
            while (done < count)
            {
                int read = stream.Read(data, done, count - done);
                if (read == 0)
                {
                    throw new IOException("The server closed the RCON connection.");
                }
                done += read;
            }
            return data;
        }

        private struct Packet
        {
            public int Id;
            public int Type;
            public string Body;
        }
    }
}
