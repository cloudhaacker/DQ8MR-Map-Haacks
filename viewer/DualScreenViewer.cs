// DualScreenViewer: a Windows stand-in for DroidDeck's bottom screen, for trying DualScreenBridge with the game on a PC.
// It listens where the app listens (127.0.0.1:47200) and speaks the same protocol: [4-byte big-endian length][1-byte type][payload].
// Mod -> viewer: 1 JPEG map picture, 2 status text, 4 idle ("boot" or "place:<name>"), 5 JPEG backdrop,
// 6 live state ("field x y facing" or "off"), 7 field tile (row, column, JPEG), 8 hero cursor PNG,
// 9 field places ("mapNo kind x y" lines), 10 shown place map numbers (comma list), 11 mark (kind byte, PNG; 2 = interior star),
// 12 town art ("name variant\n" then JPEG), 13 chests (sheet line, then "x y opened" lines). Live state for towns: "td name x y facing arrow|star". Viewer -> mod: 3 UTF-8 command.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DualScreenViewer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.Run(new ViewerForm());
        }
    }

    internal sealed class ViewerForm : Form
    {
        private const int Port = 47200;
        private const int Columns = 7, Rows = 6;
        private const float TileW = 1024f, TileH = 896f;

        private readonly MapPanel panel = new MapPanel();
        private readonly Label status = new Label();
        private readonly Button area = new Button(), world = new Button(), icons = new Button(), live = new Button(), chestStyle = new Button();
        private bool chestBadge;
        private readonly string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DualScreenViewer");
        private readonly object sendLock = new object();
        private NetworkStream stream;
        private bool connected, iconsHidden, liveOn = true;
        private int pictures;

        // Shown state (UI thread only).
        private Bitmap picture, backdrop, cursor;
        private bool idle = true, boot, areaView = true, liveField, heroStar;
        private string liveTown, shownSheet, townKey;
        private Bitmap townArt;
        private float townZoom = 1f;
        private readonly HashSet<string> townAsked = new HashSet<string>();
        private string place = "", title = "";
        private float heroX, heroY, facing, shownX = float.NaN, shownY, shownFacing = float.NaN, panX, panY, zoom = 1f;
        // Tile edges sample their own pixels instead of the background, so neighbouring tiles join without lines.
        private readonly System.Drawing.Imaging.ImageAttributes seamless = new System.Drawing.Imaging.ImageAttributes();
        private readonly Dictionary<int, Bitmap> tiles = new Dictionary<int, Bitmap>();
        private readonly List<float[]> places = new List<float[]>();
        private readonly HashSet<int> seen = new HashSet<int>();
        private readonly Bitmap[] marks = new Bitmap[5];
        private string chestSheet;
        private readonly List<float[]> chests = new List<float[]>();
        private readonly LinkedList<int> tileOrder = new LinkedList<int>();
        private Point dragFrom;
        private bool dragging;
        private float pendingDx, pendingDy;
        private DateTime lastFrame = DateTime.MinValue;
        private readonly System.Windows.Forms.Timer glide = new System.Windows.Forms.Timer();

        public ViewerForm()
        {
            Text = "DualScreenBridge viewer";
            ClientSize = new Size(540, 760);
            BackColor = Color.Black;
            Directory.CreateDirectory(Path.Combine(dataDir, "field"));
            Directory.CreateDirectory(Path.Combine(dataDir, "town"));
            string saved = Path.Combine(dataDir, "settings.txt");
            if (File.Exists(saved)) foreach (string line in File.ReadAllLines(saved)) { if (line == "icons=0") iconsHidden = true; if (line == "live=0") liveOn = false; }

            FlowLayoutPanel bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, BackColor = Color.FromArgb(18, 20, 23), Padding = new Padding(4) };
            foreach (Button b in new[] { area, world, icons, live, chestStyle })
            {
                b.FlatStyle = FlatStyle.Flat;
                b.ForeColor = Color.White;
                b.Width = 80;
                b.Height = 30;
                b.FlatAppearance.BorderColor = Color.FromArgb(52, 58, 67);
                bar.Controls.Add(b);
            }
            area.Text = "Area"; world.Text = "World"; icons.Text = "Icons"; live.Text = "Live"; chestStyle.Text = "Chest: plain";
            chestStyle.Width = 100;
            chestStyle.Click += delegate { chestBadge = !chestBadge; chestStyle.Text = chestBadge ? "Chest: badge" : "Chest: plain"; panel.Invalidate(); };
            area.Click += delegate { areaView = true; Send("view:area"); panel.Invalidate(); };
            world.Click += delegate { areaView = false; Send("view:world"); panel.Invalidate(); };
            icons.Click += delegate { iconsHidden = !iconsHidden; Send(iconsHidden ? "icons:0" : "icons:1"); SaveSettings(); UpdateButtons(); panel.Invalidate(); };
            live.Click += delegate { liveOn = !liveOn; foreach (string c in LiveCommands()) Send(c); SaveSettings(); UpdateButtons(); panel.Invalidate(); };

            status.Dock = DockStyle.Bottom;
            status.Height = 24;
            status.ForeColor = Color.Silver;
            status.BackColor = Color.FromArgb(18, 20, 23);
            status.TextAlign = ContentAlignment.MiddleLeft;

            panel.Dock = DockStyle.Fill;
            panel.Paint += PaintMap;
            panel.MouseDown += (s, e) => { dragging = true; dragFrom = e.Location; };
            panel.MouseUp += (s, e) => { dragging = false; FlushGesture(); };
            panel.MouseMove += OnDrag;
            panel.MouseWheel += OnWheel;
            panel.DoubleClick += delegate
            {
                if (Live()) { panX = panY = 0f; if (liveTown != null) townZoom = 1f; else zoom = 1f; panel.Invalidate(); }
                else Send("view:reset");
            };

            Controls.Add(panel);
            Controls.Add(bar);
            Controls.Add(status);
            seamless.SetWrapMode(WrapMode.TileFlipXY);
            glide.Interval = 16;
            glide.Tick += delegate { panel.Invalidate(); };
            UpdateButtons();
            UpdateStatus();

            Thread server = new Thread(Serve) { IsBackground = true, Name = "bridge" };
            server.Start();
        }

        private void SaveSettings()
        {
            try { File.WriteAllLines(Path.Combine(dataDir, "settings.txt"), new[] { iconsHidden ? "icons=0" : "icons=1", liveOn ? "live=1" : "live=0" }); }
            catch (Exception) { }
        }

        private void UpdateButtons()
        {
            Color on = Color.FromArgb(26, 159, 255), off = Color.FromArgb(18, 20, 23);
            icons.BackColor = iconsHidden ? off : on;
            live.BackColor = liveOn ? on : off;
            area.BackColor = world.BackColor = off;
        }

        private void UpdateStatus()
        {
            string state = connected ? "Connected to the mod" : "Waiting for the game on port " + Port + "…";
            if (connected) state += " · pictures " + pictures + (Live() ? string.Format(CultureInfo.InvariantCulture, " · live {0:0},{1:0} facing {2:0}", heroX, heroY, facing) : "");
            if (title.Length > 0) state += " · " + title;
            status.Text = "  " + state;
        }

        // ---- Bridge ----

        private void Serve()
        {
            TcpListener listener;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, Port);
                listener.Start();
            }
            catch (Exception e)
            {
                BeginInvoke((Action)delegate { title = "Port " + Port + " is busy: " + e.Message; UpdateStatus(); });
                return;
            }
            while (true)
            {
                TcpClient client = null;
                try
                {
                    client = listener.AcceptTcpClient();
                    client.NoDelay = true;
                    NetworkStream s = client.GetStream();
                    lock (sendLock) stream = s;
                    BeginInvoke((Action)OnConnected);
                    byte[] head = new byte[5];
                    while (true)
                    {
                        ReadExact(s, head, 5);
                        int length = (head[0] << 24) | (head[1] << 16) | (head[2] << 8) | head[3];
                        byte[] payload = new byte[length - 1];
                        ReadExact(s, payload, payload.Length);
                        int type = head[4];
                        BeginInvoke((Action)delegate { Receive(type, payload); });
                    }
                }
                catch (Exception) { }
                finally
                {
                    lock (sendLock) stream = null;
                    if (client != null) client.Close();
                    try { BeginInvoke((Action)delegate { connected = false; liveField = false; idle = true; UpdateStatus(); panel.Invalidate(); }); } catch (Exception) { }
                }
            }
        }

        private static void ReadExact(NetworkStream s, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = s.Read(buffer, offset, count - offset);
                if (read <= 0) throw new IOException("closed");
                offset += read;
            }
        }

        private void Send(string command)
        {
            lock (sendLock)
            {
                if (stream == null) return;
                byte[] payload = Encoding.UTF8.GetBytes(command);
                byte[] message = new byte[5 + payload.Length];
                int length = payload.Length + 1;
                message[0] = (byte)(length >> 24); message[1] = (byte)(length >> 16); message[2] = (byte)(length >> 8); message[3] = (byte)length;
                message[4] = 3;
                Buffer.BlockCopy(payload, 0, message, 5, payload.Length);
                try { stream.Write(message, 0, message.Length); } catch (Exception) { }
            }
        }

        private void OnConnected()
        {
            connected = true;
            Send(iconsHidden ? "icons:0" : "icons:1");
            foreach (string c in LiveCommands()) Send(c);
            UpdateStatus();
            panel.Invalidate();
        }

        private string TilePath(int index) { return Path.Combine(Path.Combine(dataDir, "field"), index + ".jpg"); }
        private string CursorPath() { return Path.Combine(Path.Combine(dataDir, "field"), "cursor.png"); }
        private string MarkPath(int kind) { return Path.Combine(Path.Combine(dataDir, "field"), "mark" + kind + ".png"); }

        private IEnumerable<string> LiveCommands()
        {
            if (!liveOn) return new[] { "live:off" };
            townAsked.Clear();
            List<string> missing = new List<string>();
            for (int i = 0; i < Columns * Rows; i++) if (!File.Exists(TilePath(i))) missing.Add(i.ToString(CultureInfo.InvariantCulture));
            string extras = (File.Exists(CursorPath()) ? "" : ";cursor") + ";places" + (File.Exists(MarkPath(0)) && File.Exists(MarkPath(1)) ? "" : ";marks");
            return new[] { "live:on", "live:need:" + string.Join(",", missing.ToArray()) + extras };
        }

        private static Bitmap Decode(byte[] bytes)
        {
            using (MemoryStream ms = new MemoryStream(bytes))
            using (Image image = Image.FromStream(ms)) return new Bitmap(image);
        }

        private void Receive(int type, byte[] payload)
        {
            try
            {
                switch (type)
                {
                    case 1:
                        Swap(ref picture, Decode(payload));
                        idle = false;
                        pictures++;
                        break;
                    case 2:
                        title = Encoding.UTF8.GetString(payload);
                        break;
                    case 4:
                        string text = Encoding.UTF8.GetString(payload);
                        boot = text == "boot";
                        place = boot ? "" : (text.StartsWith("place:") ? text.Substring(6) : text);
                        idle = true;
                        break;
                    case 5:
                        Swap(ref backdrop, Decode(payload));
                        break;
                    case 6:
                        string[] parts = Encoding.UTF8.GetString(payload).Split(' ');
                        liveField = parts.Length >= 4 && parts[0] == "field";
                        liveTown = parts.Length >= 6 && parts[0] == "td" ? parts[1] : null;
                        if (liveTown != null)
                        {
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out heroX);
                            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out heroY);
                            float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out facing);
                            heroStar = parts[5] == "star";
                            if ((!File.Exists(TownPath(liveTown, 0)) || !File.Exists(TownPath(liveTown, 1))) && townAsked.Add(liveTown)) Send("live:td:" + liveTown);
                        }
                        if (liveField)
                        {
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out heroX);
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out heroY);
                            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out facing);
                        }
                        break;
                    case 7:
                        if (payload.Length > 2)
                        {
                            int index = payload[0] * Columns + payload[1];
                            byte[] jpg = new byte[payload.Length - 2];
                            Buffer.BlockCopy(payload, 2, jpg, 0, jpg.Length);
                            File.WriteAllBytes(TilePath(index), jpg);
                            Bitmap old;
                            if (tiles.TryGetValue(index, out old)) { old.Dispose(); tiles.Remove(index); tileOrder.Remove(index); }
                        }
                        break;
                    case 9:
                        places.Clear();
                        foreach (string line in Encoding.UTF8.GetString(payload).Split('\n'))
                        {
                            string[] p = line.Trim().Split(' ');
                            float m, k, x, y;
                            if (p.Length >= 4 && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out m) && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out k)
                                && float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                                places.Add(new[] { m, k, x, y });
                        }
                        break;
                    case 10:
                        seen.Clear();
                        foreach (string n in Encoding.UTF8.GetString(payload).Split(',')) { int v; if (int.TryParse(n, out v)) seen.Add(v); }
                        break;
                    case 11:
                        if (payload.Length > 1 && payload[0] < 5)
                        {
                            byte[] png = new byte[payload.Length - 1];
                            Buffer.BlockCopy(payload, 1, png, 0, png.Length);
                            File.WriteAllBytes(MarkPath(payload[0]), png);
                            Swap(ref marks[payload[0]], Decode(png));
                        }
                        break;
                    case 13:
                        string[] rows = Encoding.UTF8.GetString(payload).Split('\n');
                        chests.Clear();
                        chestSheet = rows[0].Trim();
                        for (int i = 1; i < rows.Length; i++)
                        {
                            string[] c = rows[i].Trim().Split(' ');
                            float cxv, cyv;
                            if (c.Length >= 3 && float.TryParse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture, out cxv) && float.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out cyv))
                                chests.Add(new[] { cxv, cyv, c[2] == "1" ? 1f : 0f });
                        }
                        break;
                    case 12:
                        int end = Array.IndexOf(payload, (byte)'\n');
                        string[] head = end > 0 ? Encoding.UTF8.GetString(payload, 0, end).Split(' ') : new string[0];
                        int variant;
                        if (head.Length >= 2 && int.TryParse(head[1], out variant))
                        {
                            byte[] jpg = new byte[payload.Length - end - 1];
                            Buffer.BlockCopy(payload, end + 1, jpg, 0, jpg.Length);
                            File.WriteAllBytes(TownPath(head[0], variant), jpg);
                            if (townKey == head[0] + "_" + variant) { Swap(ref townArt, null); townKey = null; }
                        }
                        break;
                    case 8:
                        File.WriteAllBytes(CursorPath(), payload);
                        Swap(ref cursor, Decode(payload));
                        break;
                }
            }
            catch (Exception e)
            {
                title = "Could not read message " + type + ": " + e.Message;
            }
            UpdateStatus();
            panel.Invalidate();
        }

        private static void Swap(ref Bitmap field, Bitmap value)
        {
            Bitmap old = field;
            field = value;
            if (old != null) old.Dispose();
        }

        // ---- Drawing ----

        private bool Live() { return liveOn && areaView && (liveField || liveTown != null) && connected; }

        // Field: about 700 sheet pixels across at the start. Towns and dungeons: two thirds of the map's width.
        private float LiveScale()
        {
            if (liveTown == null) return panel.Width / 700f * zoom;
            Bitmap art = TownArt(liveTown);
            return panel.Width * 1.5f / (art != null ? art.Width : 1024) * townZoom;
        }

        private string TownPath(string name, int variant) { return Path.Combine(Path.Combine(dataDir, "town"), name.Replace('/', '_') + "_" + variant + ".jpg"); }

        private Bitmap TownArt(string name)
        {
            int variant = iconsHidden && File.Exists(TownPath(name, 1)) ? 1 : 0;
            string key = name + "_" + variant;
            if (key == townKey) return townArt;
            if (!File.Exists(TownPath(name, variant))) return null;
            try { Swap(ref townArt, Decode(File.ReadAllBytes(TownPath(name, variant)))); townKey = key; }
            catch (Exception) { return null; }
            return townArt;
        }

        private Bitmap Tile(int index)
        {
            Bitmap b;
            if (tiles.TryGetValue(index, out b)) { tileOrder.Remove(index); tileOrder.AddFirst(index); return b; }
            string path = TilePath(index);
            if (!File.Exists(path)) return null;
            try { b = Decode(File.ReadAllBytes(path)); }
            catch (Exception) { return null; }
            tiles[index] = b;
            tileOrder.AddFirst(index);
            while (tileOrder.Count > 16) { int last = tileOrder.Last.Value; tileOrder.RemoveLast(); tiles[last].Dispose(); tiles.Remove(last); }
            return b;
        }

        private void PaintMap(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            if (Live()) { PaintLive(g); return; }
            glide.Stop();
            if (!connected || idle || picture == null)
            {
                if (backdrop != null) Fit(g, backdrop, true);
                string text = !connected ? "Start the game with DualScreenBridge in its Mods folder." : boot ? "MelonLoader" : place;
                using (Font font = new Font("Segoe UI", 18f, FontStyle.Bold))
                using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(text, font, Brushes.White, panel.ClientRectangle, center);
                return;
            }
            Fit(g, picture, false);
        }

        private RectangleF Fit(Graphics g, Bitmap b, bool cover)
        {
            float scale = cover ? Math.Max(panel.Width / (float)b.Width, panel.Height / (float)b.Height) : Math.Min(panel.Width / (float)b.Width, panel.Height / (float)b.Height);
            float w = b.Width * scale, h = b.Height * scale;
            RectangleF dest = new RectangleF((panel.Width - w) / 2f, (panel.Height - h) / 2f, w, h);
            g.DrawImage(b, dest);
            return dest;
        }

        private void PaintLive(Graphics g)
        {
            DateTime now = DateTime.UtcNow;
            float dt = lastFrame == DateTime.MinValue ? 0f : Math.Min(0.1f, (float)(now - lastFrame).TotalSeconds);
            lastFrame = now;
            string sheet = liveTown ?? "field";
            if (sheet != shownSheet) { shownSheet = sheet; shownX = float.NaN; panX = panY = 0f; }
            if (float.IsNaN(shownX) || Math.Abs(heroX - shownX) + Math.Abs(heroY - shownY) > 1500f) { shownX = heroX; shownY = heroY; }
            else
            {
                float k = Math.Min(1f, dt * 10f);
                shownX += (heroX - shownX) * k;
                shownY += (heroY - shownY) * k;
            }
            float turn = ((facing - (float.IsNaN(shownFacing) ? facing : shownFacing)) % 360f + 540f) % 360f - 180f;
            shownFacing = float.IsNaN(shownFacing) ? facing : shownFacing + turn * Math.Min(1f, dt * 12f);
            float scale = LiveScale(), cx = shownX + panX, cy = shownY + panY;
            // Tiles are drawn on whole pixels (no seams), so the whole view is snapped to a whole-pixel origin too;
            // otherwise the tiles and the dots round differently each frame and the dots jiggle while the view glides.
            float ox = (float)Math.Round(panel.Width / 2f - cx * scale), oy = (float)Math.Round(panel.Height / 2f - cy * scale);
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (liveTown != null)
            {
                g.Clear(Color.Black);
                Bitmap art = TownArt(liveTown);
                if (art != null) g.DrawImage(art, new RectangleF(ox, oy, art.Width * scale, art.Height * scale));
            }
            else
            {
            using (SolidBrush sea = new SolidBrush(Color.FromArgb(46, 74, 66))) g.FillRectangle(sea, panel.ClientRectangle);
            using (SolidBrush missing = new SolidBrush(Color.FromArgb(36, 52, 50)))
            {
                for (int row = 0; row < Rows; row++)
                    for (int col = 0; col < Columns; col++)
                    {
                        float left = ox + col * TileW * scale, top = oy + row * TileH * scale;
                        Rectangle r = Rectangle.FromLTRB((int)Math.Floor(left), (int)Math.Floor(top), (int)Math.Ceiling(left + TileW * scale), (int)Math.Ceiling(top + TileH * scale));
                        if (r.Right < 0 || r.Left > panel.Width || r.Bottom < 0 || r.Top > panel.Height) continue;
                        Bitmap b = Tile(row * Columns + col);
                        if (b != null) g.DrawImage(b, r, 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, seamless); else g.FillRectangle(missing, r);
                    }
            }
            if (!iconsHidden)
            {
                foreach (float[] p in places)
                {
                    int kind = (int)p[1];
                    if (!seen.Contains((int)p[0]) || kind < 0 || kind > 1) continue;
                    if (marks[kind] == null && File.Exists(MarkPath(kind))) { try { marks[kind] = Decode(File.ReadAllBytes(MarkPath(kind))); } catch (Exception) { } }
                    Bitmap m = marks[kind];
                    if (m == null) continue;
                    float w = 20f, h = w * m.Height / m.Width;
                    g.DrawImage(m, new RectangleF(ox + p[2] * scale - w / 2f, oy + p[3] * scale - h / 2f, w, h));
                }
            }
            }
            if (chestSheet == (liveTown ?? "field"))
            {
                float cs = chestBadge ? 24f : 26f;
                foreach (float[] c in chests) DrawChest(g, ox + c[0] * scale, oy + c[1] * scale, cs, c[2] > 0f, chestBadge);
            }
            float sx = ox + shownX * scale, sy = oy + shownY * scale;
            if (liveTown != null && heroStar)
            {
                if (marks[2] == null && File.Exists(MarkPath(2))) { try { marks[2] = Decode(File.ReadAllBytes(MarkPath(2))); } catch (Exception) { } }
                if (marks[2] != null)
                {
                    float w = 44f, h = w * marks[2].Height / marks[2].Width;
                    g.DrawImage(marks[2], new RectangleF(sx - w / 2f, sy - h / 2f, w, h));
                    if (Math.Abs(heroX - shownX) > 0.3f || Math.Abs(heroY - shownY) > 0.3f) glide.Start(); else { glide.Stop(); lastFrame = DateTime.MinValue; }
                    UpdateStatus();
                    return;
                }
            }
            GraphicsState state = g.Save();
            g.TranslateTransform(sx, sy);
            g.RotateTransform(-shownFacing);
            if (cursor == null && File.Exists(CursorPath())) { try { cursor = Decode(File.ReadAllBytes(CursorPath())); } catch (Exception) { } }
            if (cursor != null)
            {
                float w = 40f, h = w * cursor.Height / cursor.Width;
                g.DrawImage(cursor, new RectangleF(-w / 2f, -h, w, h));
            }
            else
            {
                using (SolidBrush red = new SolidBrush(Color.FromArgb(220, 40, 40)))
                    g.FillPolygon(red, new[] { new PointF(0, -28), new PointF(-14, 0), new PointF(14, 0) });
            }
            g.Restore(state);
            if (Math.Abs(heroX - shownX) > 0.3f || Math.Abs(heroY - shownY) > 0.3f || Math.Abs(turn) > 0.5f) glide.Start();
            else { glide.Stop(); lastFrame = DateTime.MinValue; }
            UpdateStatus();
        }

        // The chest marker, drawn in a 32-unit box like the app's ChestIcon: a wooden chest with gold bands, or opened (lid up, grey, faded);
        // badge puts it in a navy, gold-rimmed tile like the town map's shop icons.
        private static void DrawChest(Graphics g, float x, float y, float size, bool opened, bool badge)
        {
            int a = opened ? 150 : 255;
            Func<int, int, int, Color> C = (r, gr, b) => Color.FromArgb(a, r, gr, b);
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 32f, size / 32f);
            if (badge)
            {
                using (GraphicsPath tile = RoundRect(-16f, -16f, 32f, 32f, 4f))
                {
                    using (SolidBrush b = new SolidBrush(opened ? C(68, 68, 63) : C(31, 42, 92))) g.FillPath(b, tile);
                    using (Pen p = new Pen(opened ? C(136, 135, 128) : C(217, 174, 66), 2.2f)) g.DrawPath(p, tile);
                }
                g.TranslateTransform(0f, 1.5f);
                g.ScaleTransform(0.66f, 0.66f);
            }
            if (!opened)
            {
                using (GraphicsPath lid = new GraphicsPath())
                {
                    lid.AddLine(-14f, -2f, -14f, -8f);
                    lid.AddBezier(-14f, -8f, -4.67f, -14f, 4.67f, -14f, 14f, -8f);
                    lid.AddLine(14f, -8f, 14f, -2f);
                    lid.CloseFigure();
                    using (SolidBrush b = new SolidBrush(C(160, 105, 47))) g.FillPath(b, lid);
                    using (Pen p = new Pen(C(59, 36, 16), 1.2f)) g.DrawPath(p, lid);
                }
                Box(g, -14f, -2f, 28f, 14f, C(138, 90, 43), C(59, 36, 16), 1.2f);
                Box(g, -14f, -3.5f, 28f, 3f, C(217, 174, 66), C(59, 36, 16), 0.6f);
                Box(g, -10f, -12f, 3f, 24f, C(217, 174, 66), C(59, 36, 16), 0.5f);
                Box(g, 7f, -12f, 3f, 24f, C(217, 174, 66), C(59, 36, 16), 0.5f);
                Box(g, -3f, -5f, 6f, 7f, C(240, 207, 99), C(59, 36, 16), 0.8f);
            }
            else
            {
                using (GraphicsPath lid = new GraphicsPath())
                {
                    lid.AddLine(-14f, -2f, -12f, -15f);
                    lid.AddBezier(-12f, -15f, -4f, -18.33f, 4f, -18.33f, 12f, -15f);
                    lid.AddLine(12f, -15f, 14f, -2f);
                    lid.CloseFigure();
                    using (SolidBrush b = new SolidBrush(C(92, 90, 85))) g.FillPath(b, lid);
                    using (Pen p = new Pen(C(44, 44, 42), 1.2f)) g.DrawPath(p, lid);
                }
                using (GraphicsPath inside = new GraphicsPath())
                {
                    inside.AddLine(-12f, -3f, -10.5f, -12f);
                    inside.AddBezier(-10.5f, -12f, -3.5f, -14.67f, 3.5f, -14.67f, 10.5f, -12f);
                    inside.AddLine(10.5f, -12f, 12f, -3f);
                    inside.CloseFigure();
                    using (SolidBrush b = new SolidBrush(C(44, 44, 42))) g.FillPath(b, inside);
                }
                Box(g, -14f, -2f, 28f, 14f, C(136, 135, 128), C(44, 44, 42), 1.2f);
                Box(g, -14f, -2f, 28f, 3f, C(180, 178, 169), C(44, 44, 42), 0.6f);
                Box(g, -10f, -2f, 3f, 14f, C(180, 178, 169), C(44, 44, 42), 0.5f);
                Box(g, 7f, -2f, 3f, 14f, C(180, 178, 169), C(44, 44, 42), 0.5f);
            }
            g.Restore(state);
        }

        private static void Box(Graphics g, float x, float y, float w, float h, Color fill, Color edge, float width)
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillRectangle(b, x, y, w, h);
            using (Pen p = new Pen(edge, width)) g.DrawRectangle(p, x, y, w, h);
        }

        private static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            GraphicsPath p = new GraphicsPath();
            p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
            p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
            p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
            p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---- Mouse ----

        private void OnDrag(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            float dx = e.X - dragFrom.X, dy = e.Y - dragFrom.Y;
            dragFrom = e.Location;
            if (Live())
            {
                float scale = LiveScale();
                panX -= dx / scale;
                panY -= dy / scale;
                panel.Invalidate();
                return;
            }
            pendingDx += dx / Math.Max(1, panel.Width);
            pendingDy += dy / Math.Max(1, panel.Height);
        }

        private void FlushGesture()
        {
            if (pendingDx == 0f && pendingDy == 0f) return;
            Send(string.Format(CultureInfo.InvariantCulture, "pan:{0:0.0000},{1:0.0000}", pendingDx, pendingDy));
            pendingDx = pendingDy = 0f;
        }

        private void OnWheel(object sender, MouseEventArgs e)
        {
            float factor = (float)Math.Pow(1.15, e.Delta / 120.0);
            if (Live())
            {
                if (liveTown != null) townZoom = Math.Max(0.5f, Math.Min(5f, townZoom * factor));
                else zoom = Math.Max(0.08f, Math.Min(5f, zoom * factor));
                panel.Invalidate();
                return;
            }
            Send(string.Format(CultureInfo.InvariantCulture, "zoom:{0:0.000}", factor));
        }
    }

    internal sealed class MapPanel : Panel
    {
        public MapPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(ControlStyles.Selectable, true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            Focus();
        }
    }
}
