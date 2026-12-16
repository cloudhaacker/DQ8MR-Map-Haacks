using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using MelonLoader;

namespace DualScreenBridge
{
    internal sealed class BridgeClient
    {
        public const string Host = "127.0.0.1";
        public const int Port = 47200;
        private const int TypeImage = 1;
        private const int TypeTitle = 2;
        private const int TypeCommand = 3;
        private const int TypeIdle = 4;
        private const int TypeBackdrop = 5;
        // Live map: 6 = UTF-8 state ("field x y facing" in sheet pixels and degrees, or "off"); 7 = one field tile (row byte, column byte, JPEG); 8 = the hero cursor (PNG).
        public const int TypeLive = 6;
        public const int TypeTile = 7;
        public const int TypeCursor = 8;
        // 9 = UTF-8 field places, one per line "mapNo kind x y" (kind 0 town, 1 dungeon; sheet pixels); 10 = UTF-8 comma list of
        // the place map numbers whose dot the game would show now; 11 = place dot art (kind byte, PNG).
        public const int TypePlaces = 9;
        public const int TypeSeen = 10;
        public const int TypeMark = 11;
        public const int TypeTownArt = 12;
        public const int TypeChests = 13;

        private readonly object gate = new object();
        private readonly Queue<string> commands = new Queue<string>();
        private byte[] frame;
        private string title;
        private string lastTitle;
        private string idle;
        private string lastIdle;
        private byte[] backdrop;
        private byte[] lastBackdrop;
        private string live;
        private readonly Queue<KeyValuePair<int, byte[]>> outgoing = new Queue<KeyValuePair<int, byte[]>>();
        private volatile bool running;
        private volatile bool connected;
        private volatile bool readerDone;

        public bool Connected { get { return connected; } }

        public void Start()
        {
            running = true;
            Thread worker = new Thread(Run);
            worker.IsBackground = true;
            worker.Name = "dualscreen-bridge";
            worker.Start();
        }

        public void Stop()
        {
            running = false;
            lock (gate) Monitor.PulseAll(gate);
        }

        public void SetFrame(byte[] jpg)
        {
            lock (gate) { frame = jpg; Monitor.PulseAll(gate); }
        }

        public void SetTitle(string text)
        {
            lock (gate) { title = text; lastTitle = text; Monitor.PulseAll(gate); }
        }

        // The second screen shows its own text picture instead of a map: "boot" for the credit, or "place:" plus the place name (may be empty).
        public void SetIdle(string place)
        {
            lock (gate) { idle = place; lastIdle = place; Monitor.PulseAll(gate); }
        }

        // A picture the second screen draws behind its text screens; it is sent again to every new connection.
        public void SetBackdrop(byte[] jpg)
        {
            lock (gate) { backdrop = jpg; lastBackdrop = jpg; Monitor.PulseAll(gate); }
        }

        public void SetLive(string state)
        {
            lock (gate) { live = state; Monitor.PulseAll(gate); }
        }

        public void Enqueue(int type, byte[] payload)
        {
            lock (gate) { outgoing.Enqueue(new KeyValuePair<int, byte[]>(type, payload)); Monitor.PulseAll(gate); }
        }

        public bool TryTakeCommand(out string command)
        {
            lock (gate)
            {
                if (commands.Count > 0) { command = commands.Dequeue(); return true; }
            }
            command = null;
            return false;
        }

        private static string lastFail;

        private void Run()
        {
            while (running)
            {
                try { Session(); }
                catch (Exception e)
                {
                    // 0.12.5: once per kind of failure, not every 5 s (Windows players without the Dual Screen app).
                    if (e.Message != lastFail) { lastFail = e.Message; MelonLogger.Msg("bridge not connected: " + e.Message.Trim() + " (normal without DroidDeck DS; retrying quietly)"); }
                }
                connected = false;
                for (int i = 0; i < 30 && running; i++) Thread.Sleep(100);
            }
        }

        private void Session()
        {
            TcpClient tcp = new TcpClient();
            try
            {
                tcp.Connect(Host, Port);
                tcp.NoDelay = true;
                NetworkStream stream = tcp.GetStream();
                readerDone = false;
                connected = true; lastFail = null;
                MelonLogger.Msg("connected to the bridge");
                Thread reader = new Thread(delegate () { ReadLoop(stream); });
                reader.IsBackground = true;
                reader.Start();
                lock (gate) { if (title == null) title = lastTitle; if (idle == null) idle = lastIdle; backdrop = lastBackdrop; }
                while (running && !readerDone)
                {
                    byte[] jpg;
                    string text;
                    string place;
                    byte[] back;
                    string state;
                    KeyValuePair<int, byte[]> extra = default(KeyValuePair<int, byte[]>);
                    lock (gate)
                    {
                        if (frame == null && title == null && idle == null && backdrop == null && live == null && outgoing.Count == 0) Monitor.Wait(gate, 250);
                        jpg = frame; frame = null;
                        text = title; title = null;
                        place = idle; idle = null;
                        back = backdrop; backdrop = null;
                        state = live; live = null;
                        if (outgoing.Count > 0) extra = outgoing.Dequeue();
                    }
                    if (state != null) Send(stream, TypeLive, Encoding.UTF8.GetBytes(state));
                    if (text != null) Send(stream, TypeTitle, Encoding.UTF8.GetBytes(text));
                    if (back != null) Send(stream, TypeBackdrop, back);
                    if (place != null) Send(stream, TypeIdle, Encoding.UTF8.GetBytes(place));
                    if (jpg != null) Send(stream, TypeImage, jpg);
                    if (extra.Value != null) Send(stream, extra.Key, extra.Value);
                }
            }
            finally
            {
                lock (gate) outgoing.Clear();
                tcp.Close();
            }
        }

        private static void Send(NetworkStream stream, int type, byte[] payload)
        {
            int length = payload.Length + 1;
            byte[] message = new byte[5 + payload.Length];
            message[0] = (byte)(length >> 24);
            message[1] = (byte)(length >> 16);
            message[2] = (byte)(length >> 8);
            message[3] = (byte)length;
            message[4] = (byte)type;
            Buffer.BlockCopy(payload, 0, message, 5, payload.Length);
            stream.Write(message, 0, message.Length);
        }

        private void ReadLoop(NetworkStream stream)
        {
            try
            {
                byte[] head = new byte[5];
                while (running)
                {
                    ReadExact(stream, head, 5);
                    int length = (head[0] << 24) | (head[1] << 16) | (head[2] << 8) | head[3];
                    if (length < 1 || length > (1 << 20)) break;
                    byte[] payload = new byte[length - 1];
                    ReadExact(stream, payload, payload.Length);
                    if (head[4] == TypeCommand)
                    {
                        lock (gate) commands.Enqueue(Encoding.UTF8.GetString(payload));
                    }
                }
            }
            catch (Exception)
            {
            }
            readerDone = true;
            lock (gate) Monitor.PulseAll(gate);
        }

        private static void ReadExact(NetworkStream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0) throw new System.IO.EndOfStreamException();
                offset += read;
            }
        }
    }
}
