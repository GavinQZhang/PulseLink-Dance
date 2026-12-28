using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace PulseLink.Core
{
    /// <summary>Two independent phone slots using the existing UDP v1 protocol. Frames arrive on a worker thread.</summary>
    public sealed class SensorServer : IDisposable
    {
        public const int MaxPlayers = 2;
        const double Timeout = 2.5;
        readonly UdpClient udp;
        readonly object gate = new object();
        readonly Task receiver;
        readonly Queue<double> attempts = new Queue<double>();
        readonly Device[] devices = { new Device(PlayerSlot.One), new Device(PlayerSlot.Two) };
        volatile bool stopping;

        sealed class Device
        {
            public readonly PlayerSlot Slot;
            public IPEndPoint Endpoint;
            public string Token = "", Id = "", Name = "", ReservedId = "";
            public long Sequence, Received, Missing, Rejected;
            public int Revision;
            public double LastSeen, PacketAge;

            public Device(PlayerSlot slot) { Slot = slot; }
            public bool Online(double now) => Endpoint != null && now - LastSeen < Timeout;

            public void Open(IPEndPoint endpoint, string id, string name)
            {
                Endpoint = endpoint;
                Id = id;
                Name = name;
                Token = CreateToken();
                Sequence = -1;
                Received = Missing = Rejected = 0;
                PacketAge = 0;
                Revision++;
            }

            public void Close()
            {
                Endpoint = null;
                Token = "";
                Id = Name = "";
            }
        }

        public string Pin { get; }
        public int Port { get; }
        public event Action<SensorFrame> FrameReceived;
        public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        public SensorServer(int port = 19740)
        {
            Pin = CreatePin();
            udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            Port = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
            receiver = Task.Run(ReceiveLoop);
        }

        public ServerStatus Snapshot(PlayerSlot slot = PlayerSlot.One)
        {
            lock (gate)
            {
                Device device = devices[(int)slot - 1];
                return new ServerStatus(device.Online(Now), device.Name, device.Received, device.Missing,
                    device.Rejected, device.PacketAge, device.Revision, device.Id);
            }
        }

        public bool ReserveRound(IReadOnlyList<PlayerSlot> slots)
        {
            lock (gate)
            {
                double now = Now;
                foreach (PlayerSlot slot in slots)
                    if (!devices[(int)slot - 1].Online(now)) return false;
                foreach (Device device in devices) device.ReservedId = "";
                foreach (PlayerSlot slot in slots)
                {
                    Device device = devices[(int)slot - 1];
                    device.ReservedId = device.Id;
                }
                return true;
            }
        }

        public void ReleaseRound()
        {
            lock (gate)
                foreach (Device device in devices) device.ReservedId = "";
        }

        public void Vibrate(PlayerSlot slot, int strength)
        {
            if (strength <= 0) return;
            lock (gate)
            {
                Device device = devices[(int)slot - 1];
                if (device.Online(Now))
                    Send(device.Endpoint, new HapticMessage { v = 1, type = "haptic", session = device.Token, strength = Numeric.Clamp(strength, 1, 100) });
            }
        }

        async Task ReceiveLoop()
        {
            while (!stopping)
            {
                try
                {
                    UdpReceiveResult packet = await udp.ReceiveAsync().ConfigureAwait(false);
                    Handle(packet.Buffer, packet.RemoteEndPoint);
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (stopping) break; }
                catch (Exception exception) when (exception is FormatException || exception is ArgumentException ||
                    exception is OverflowException || exception is InvalidOperationException)
                {
                    // A malformed datagram has no trustworthy player identity.
                }
            }
        }

        void Handle(byte[] bytes, IPEndPoint endpoint)
        {
            if (bytes.Length < 2 || bytes.Length > 2048) return;
            string json = new UTF8Encoding(false, true).GetString(bytes);
            Dictionary<string, object> data = StrictJson.Object(json, 2048);
            if (StrictJson.Integer(data, "v") != 1) return;
            string type = StrictJson.String(data, "type");
            double now = Now;
            SensorFrame frame = null;
            lock (gate)
            {
                if (type == "hello")
                {
                    Pair(endpoint, data, now);
                    return;
                }

                Device device = Array.Find(devices, candidate => endpoint.Equals(candidate.Endpoint));
                if (device == null) return;
                if (!device.Online(now) || StrictJson.String(data, "session") != device.Token)
                {
                    device.Rejected++;
                    return;
                }

                switch (type)
                {
                    case "bye":
                        device.Close();
                        break;
                    case "ping":
                        double sent = StrictJson.Real(data, "sent");
                        Send(endpoint, new PongMessage { v = 1, type = "pong", session = device.Token, sent = sent, serverTime = now });
                        break;
                    case "calibrate":
                        device.Revision++;
                        break;
                    case "sensor":
                        frame = ReadFrame(data, device, now);
                        break;
                }
            }
            if (frame != null) FrameReceived?.Invoke(frame);
        }

        void Pair(IPEndPoint endpoint, Dictionary<string, object> data, double now)
        {
            while (attempts.Count > 0 && now - attempts.Peek() > 10) attempts.Dequeue();
            if (attempts.Count >= 40) return;
            attempts.Enqueue(now);
            long slot = StrictJson.Integer(data, "player");
            if (slot < 1 || slot > MaxPlayers)
            {
                Error(endpoint, "UNSUPPORTED_PLAYER", "请选择 1 号或 2 号手机。");
                return;
            }
            if (StrictJson.String(data, "pin") != Pin)
            {
                Error(endpoint, "BAD_PIN", "配对码错误，请查看电脑端。");
                return;
            }
            string id = StrictJson.String(data, "deviceId");
            if (id.Length < 1 || id.Length > 100) return;
            Device device = devices[slot - 1];
            Device other = devices[slot == 1 ? 1 : 0];
            if ((other.Online(now) && (other.Id == id || endpoint.Equals(other.Endpoint))) || other.ReservedId == id)
            {
                Error(endpoint, "DEVICE_IN_USE", "这台手机已在另一设备位使用。");
                return;
            }
            bool online = device.Online(now);
            if ((!string.IsNullOrEmpty(device.ReservedId) && device.ReservedId != id) ||
                (online && (device.Id != id || !endpoint.Equals(device.Endpoint))))
            {
                Error(endpoint, "SLOT_BUSY", slot + " 号设备位已占用，请选择其他设备位。");
                return;
            }
            if (!online)
            {
                string name = StrictJson.String(data, "name");
                device.Open(endpoint, id, name.Substring(0, Math.Min(60, name.Length)));
                // An expired endpoint can be reused by another slot.
                if (endpoint.Equals(other.Endpoint)) other.Close();
            }
            device.LastSeen = now;
            Send(endpoint, new WelcomeMessage { v = 1, type = "welcome", session = device.Token, player = (int)slot,
                maxPlayers = MaxPlayers, serverTime = now, sampleHz = 50 });
        }

        static SensorFrame ReadFrame(Dictionary<string, object> data, Device device, double now)
        {
            long sequence = StrictJson.Integer(data, "seq");
            double timestamp = StrictJson.Real(data, "t");
            if (StrictJson.Integer(data, "player") != (int)device.Slot || sequence < 0 || sequence <= device.Sequence ||
                timestamp > now + .10 || timestamp < now - .50)
            {
                device.Rejected++;
                return null;
            }
            Vec3 acceleration = ReadVector(data, "a");
            Vec3 gyroscope = ReadVector(data, "g");
            Vec3 gravity = ReadVector(data, "gravity");
            if (!acceleration.Valid || !gyroscope.Valid || !gravity.Valid ||
                acceleration.Length > 200 || gyroscope.Length > 60 || gravity.Length > 30)
            {
                device.Rejected++;
                return null;
            }
            if (device.Sequence >= 0) device.Missing += Math.Min(10000, sequence - device.Sequence - 1);
            device.Sequence = sequence;
            device.Received++;
            device.LastSeen = now;
            device.PacketAge = Math.Max(0, now - timestamp);
            return new SensorFrame(device.Slot, sequence, Math.Min(timestamp, now), acceleration, gyroscope, gravity)
                { ConnectionRevision = device.Revision };
        }

        void Error(IPEndPoint endpoint, string code, string message)
        {
            Send(endpoint, new ErrorMessage { v = 1, type = "error", code = code, message = message });
        }

        void Send(IPEndPoint endpoint, object message)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(message));
            try { udp.Send(bytes, bytes.Length, endpoint); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        static Vec3 ReadVector(Dictionary<string, object> data, string key)
        {
            List<object> array = StrictJson.Array(data, key);
            if (array.Count != 3) throw new FormatException("Vector length");
            return new Vec3(StrictJson.Real(array[0]), StrictJson.Real(array[1]), StrictJson.Real(array[2]));
        }

        static string CreatePin()
        {
            byte[] bytes = new byte[4];
            uint value;
            const uint range = 900000;
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create())
                do { generator.GetBytes(bytes); value = BitConverter.ToUInt32(bytes, 0); } while (value >= uint.MaxValue - uint.MaxValue % range);
            return (100000 + value % range).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        static string CreateToken()
        {
            byte[] bytes = new byte[16];
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create()) generator.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-", "");
        }

        public void Dispose()
        {
            if (stopping) return;
            stopping = true;
            udp.Close();
            try { receiver.Wait(1000); } catch (AggregateException) { }
            udp.Dispose();
        }

        [Serializable] sealed class ErrorMessage { public int v; public string type, code, message; }
        [Serializable] sealed class WelcomeMessage { public int v, player, maxPlayers, sampleHz; public string type, session; public double serverTime; }
        [Serializable] sealed class PongMessage { public int v; public string type, session; public double sent, serverTime; }
        [Serializable] sealed class HapticMessage { public int v, strength; public string type, session; }
    }

    public readonly struct ServerStatus
    {
        public readonly bool Connected;
        public readonly string Name;
        public readonly long Received, Missing, Rejected;
        public readonly double PacketAge;
        public readonly int Revision;
        public readonly string DeviceId;

        public ServerStatus(bool connected, string name, long received, long missing, long rejected, double packetAge, int revision, string deviceId = "")
        {
            Connected = connected; Name = name; DeviceId = connected ? deviceId : ""; Received = received; Missing = missing;
            Rejected = rejected; PacketAge = packetAge; Revision = revision;
        }
    }
}
