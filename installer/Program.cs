// Installer for the Virtual Farm / Super Farmer widescreen mod.
// Adds d3d8.dll, widescreen.ini and Data\widescreen.pack, and sets the 4 GB flag in
// VirtualFarm.exe. Uninstalling clears the flag again; no other original file is changed.
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Modern Virtual Farm installer")]
[assembly: AssemblyVersion("1.2.0.0")]

class Packs : IDisposable
{
    readonly List<ZipArchive> zips = new List<ZipArchive>();
    readonly Dictionary<string, ZipArchiveEntry> files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

    public Packs(string data)
    {
        foreach (string n in new[] { "Data.pack", "po.pack" }) // later packs win, as in the game
        {
            string p = Path.Combine(data, n);
            if (!File.Exists(p)) continue;
            ZipArchive z = ZipFile.OpenRead(p);
            zips.Add(z);
            foreach (ZipArchiveEntry e in z.Entries) files[e.FullName.Replace('\\', '/')] = e;
        }
    }
    public IEnumerable<string> Names { get { return files.Keys; } }
    public byte[] Read(string name)
    {
        ZipArchiveEntry e;
        if (!files.TryGetValue(name, out e)) throw new FileNotFoundException("Missing in game data: " + name);
        lock (this) using (Stream s = e.Open()) using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
    }
    public Img Image(string name)
    {
        byte[] b = Read(name);
        return b[0] == 'D' && b[1] == 'D' ? Art.DecodeDds(b) : Art.DecodeJng(b);
    }
    public string Text(string name)
    {
        using (StreamReader r = new StreamReader(new MemoryStream(Read(name)), Encoding.UTF8, true)) return r.ReadToEnd();
    }
    public void Dispose() { foreach (ZipArchive z in zips) z.Dispose(); }
}

static class Builder
{
    const int Side = 134, Wide = 800 + 2 * Side;
    static bool cleaner;

    static Img Improve(Img i) { return cleaner ? Enhance.Run(i) : i; }

    public static void Build(string game, bool cleanPictures, Action<string> log)
    {
        cleaner = cleanPictures;
        string data = Path.Combine(game, "Data"), target = Path.Combine(data, "widescreen.pack"), tmp = target + ".tmp";
        using (Packs p = new Packs(data))
        using (FileStream f = File.Create(tmp))
        using (ZipArchive z = new ZipArchive(f, ZipArchiveMode.Create))
        {
            log("Layout...");
            foreach (KeyValuePair<string, string> x in Layout(p))
                Add(z, x.Key, Join(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes(x.Value)));

            log("Farm and building screens...");
            Img field = p.Image("UI/gameUI/Farm/field01.jng");
            Img grass = field.Crop(0, 562, 800, 38);
            Img wideField = Art.GrowSides(field, grass, Side, 1);
            Back(z, "UI/gameUI/Farm/field01.jng", wideField);
            Back(z, "UI/gameUI/Farm/pole800.jng", Art.GrowSides(p.Image("UI/gameUI/Farm/pole800.jng"), grass, Side, 1));
            wideField.Paste(p.Image("UI/gameUI/Market/market_back.jng"), Side, 0);
            Back(z, "UI/gameUI/Market/market_back.jng", wideField);

            log("Title and menu screens...");
            Back(z, "UI/bakgr000.jng", WidenScene(p.Image("UI/bakgr000.jng")));
            Back(z, "UI/Credits/credits_tablo.jng", WidenScene(p.Image("UI/Credits/credits_tablo.jng")));
            Back(z, "awards/awards_back.jng", Art.GrowFrame(p.Image("awards/awards_back.jng"), Side, 11, 4, 24, 24));
            Back(z, "UI/Tutorial/help_back_01.jng", Art.GrowFrame(p.Image("UI/Tutorial/help_back_01.jng"), Side, 26, 1, 46, 95));
            Back(z, "UI/Tutorial/help_back_02.jng", Art.GrowFrame(p.Image("UI/Tutorial/help_back_02.jng"), Side, 26, 1, 46, 95));

            log("HUD...");
            Img down = Art.Stretch(p.Image("UI/gameUI/panel_down.jng"),
                new float[] { 0, 30, 214, 588, 770, 800 }, new float[] { 0, 30, 214 + Side, 588 + Side, Wide - 30, Wide }, Wide);
            Add(z, "UI/gameUI/panel_down.jng", Art.Resize(Improve(down), 2048, 256, 0.2f).ToPng());
            Img up = Art.Stretch(p.Image("UI/gameUI/panel_up.jng"),
                new float[] { 0, 30, 770, 800 }, new float[] { 0, 30, Wide - 30, Wide }, Wide);
            Add(z, "UI/gameUI/panel_up.jng", Art.Resize(Improve(up), 2048, 128, 0.2f).ToPng());

            log("Fonts...");
            foreach (KeyValuePair<string, int> font in Fonts)
            {
                Img a = p.Image(font.Key);
                Add(z, font.Key, Art.Resize(a, a.W * font.Value, a.H * font.Value, 1.5f).ToPng());
            }
            if (cleaner) Pictures(p, z, log);
        }
        if (File.Exists(target)) File.Delete(target);
        File.Move(tmp, target);
    }

    static readonly HashSet<string> written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Everything not handled above: characters, buildings, crops, icons, buttons.</summary>
    static void Pictures(Packs p, ZipArchive z, Action<string> log)
    {
        // Masks are read as data (click areas), so they stay as they are.
        HashSet<string> skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string n in p.Names)
            if (n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                foreach (Match m in Regex.Matches(p.Text(n), @"\b(?:texture_\w+|lighter_mask|Texture)=""([^""]+)"""))
                    skip.Add(m.Groups[1].Value.Trim().Replace('\\', '/'));
        List<string> todo = new List<string>();
        foreach (string n in p.Names)
        {
            string e = Path.GetExtension(n).ToLowerInvariant();
            if ((e == ".jng" || e == ".dds") && !written.Contains(n) && !skip.Contains(n)
                && n.IndexOf("mask", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("font", StringComparison.OrdinalIgnoreCase) < 0) todo.Add(n);
        }
        int done = 0;
        ParallelOptions o = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 6) } /* about 200 MB each */;
        Parallel.ForEach(todo, o, delegate(string n)
        {
            Img i;
            try { i = p.Image(n); } catch (NotSupportedException) { i = null; }
            byte[] d = i == null || i.W > 800 || i.H > 800 ? null : Enhance.Run(i).ToPng();
            lock (z)
            {
                if (d != null) Add(z, n, d);
                if (++done % 10 == 0 || done == todo.Count) log("Pictures " + done + " of " + todo.Count + "...");
            }
        });
    }

    static Img WidenScene(Img s)
    {
        const int e = 10; // golden frame
        Img o = new Img(Wide, s.H);
        Img mid = Art.SeamWiden(s.Crop(e, e, 800 - 2 * e, s.H - 2 * e), 2 * Side);
        Img frame = Art.Stretch(s, new float[] { 0, 30, 770, 800 }, new float[] { 0, 30, Wide - 30, Wide }, Wide);
        o.Paste(frame, 0, 0);
        o.Paste(mid, e, e);
        // keep the rounded inner corners of the frame
        foreach (int cy in new[] { 0, s.H - 24 })
        {
            o.Paste(s.Crop(0, cy, 24, 24), 0, cy);
            o.Paste(s.Crop(776, cy, 24, 24), Wide - 24, cy);
        }
        return o;
    }

    static void Back(ZipArchive z, string name, Img i) { Add(z, name, Art.Resize(Improve(i), 2048, 1024, 0.2f).ToPng()); }

    static Dictionary<string, string> Layout(Packs p)
    {
        Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in Encoding.UTF8.GetString(Resource("layout.txt")).Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            string[] c = line.Split('|');
            for (int i = 0; i < c.Length; i++) c[i] = c[i].Trim();
            string x;
            if (!r.TryGetValue(c[0], out x)) x = p.Text(c[0]);
            int hits = 0;
            Regex tag = new Regex("<" + c[1] + @"\b[^>]*>");
            x = tag.Replace(x, delegate(Match m)
            {
                int eq = c[2].IndexOf('='); // "Name=x y" edits another attribute
                string attr = eq < 0 ? "position" : c[2].Substring(0, eq);
                string t = m.Value, pos = attr + "=\"" + c[2].Substring(eq + 1) + "\"", size = c.Length > 4 ? "size=\"" + c[4] + "\"" : "";
                if (!t.Contains(pos) || !t.Contains(size)) return t;
                hits++;
                t = t.Replace(pos, attr + "=\"" + c[3] + "\"");
                return size == "" ? t : t.Replace(size, "size=\"" + c[5] + "\"");
            });
            if (hits == 0) throw new InvalidDataException("Layout rule does not match this game version: " + line);
            r[c[0]] = x;
        }
        ScaleText(p, r);
        return r;
    }

    // Font atlases are enlarged by this factor. The engine derives glyph size from
    // the texture size, so every text using them needs a smaller multiplier.
    static readonly Dictionary<string, int> Fonts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        { "UI/menu_font.dds", 4 }, { "UI/Font/font_tips.jng", 4 }, { "UI/honey_font.jng", 2 }
    };

    static void ScaleText(Packs p, Dictionary<string, string> changed)
    {
        foreach (string name in p.Names)
        {
            if (!name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            string x;
            if (!changed.TryGetValue(name, out x)) x = p.Text(name);
            string y = Regex.Replace(x, @"<\w+\b[^>]*\bTexture=""([^""]+)""[^>]*>", delegate(Match m)
            {
                int k;
                if (!Fonts.TryGetValue(m.Groups[1].Value.Replace('\\', '/'), out k)) return m.Value;
                string tag = Regex.Replace(m.Value, @"\bSpaceWidth=""([\d.]+)""", delegate(Match q)
                {
                    float v = float.Parse(q.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    return "SpaceWidth=\"" + (v * k).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"";
                });
                return Regex.Replace(tag, @"\bMultiplier=""([\d.]+)""", delegate(Match q)
                {
                    float v = float.Parse(q.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    return "Multiplier=\"" + (v / k).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) + "\"";
                });
            });
            if (y != x) changed[name] = y;
        }
    }

    static byte[] Join(byte[] a, byte[] b) { byte[] r = new byte[a.Length + b.Length]; a.CopyTo(r, 0); b.CopyTo(r, a.Length); return r; }

    static void Add(ZipArchive z, string name, byte[] d)
    {
        written.Add(name);
        bool png = d.Length > 1 && d[0] == 0x89;
        using (Stream s = z.CreateEntry(name, png ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open()) s.Write(d, 0, d.Length);
    }

    public static byte[] Resource(string name)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
    }
}

/// <summary>Lets the 32-bit game use 4 GB of memory: one bit in the exe header.
/// A small note file remembers that it was us, so uninstalling restores the exact original.</summary>
static class LargeMemory
{
    const string Note = "widescreen-4gb.txt";

    static void Write(string dir, bool on)
    {
        string exe = Path.Combine(dir, "VirtualFarm.exe"), note = Path.Combine(dir, Note);
        if (!on && !File.Exists(note)) return;
        DateTime time = File.GetLastWriteTimeUtc(exe);
        using (FileStream f = new FileStream(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            byte[] b = new byte[4];
            f.Position = 0x3c; f.Read(b, 0, 4);
            int pe = BitConverter.ToInt32(b, 0);
            f.Position = pe; f.Read(b, 0, 4);
            if (BitConverter.ToInt32(b, 0) != 0x4550) throw new InvalidDataException("VirtualFarm.exe is damaged.");
            f.Position = pe + 22;
            int flags = f.ReadByte();
            if (((flags & 0x20) != 0) != on)
            {
                if (on) File.WriteAllText(note, "The widescreen mod set the 4 GB flag in VirtualFarm.exe.\r\nIts uninstaller uses this file to undo that.\r\n");
                f.Position = pe + 22;
                f.WriteByte((byte)(flags ^ 0x20));
            }
        }
        File.SetLastWriteTimeUtc(exe, time);
        if (!on) File.Delete(note);
    }
    public static void Set(string dir) { Write(dir, true); }
    public static void Restore(string dir) { Write(dir, false); }
}

static class Program
{
    static readonly string[] Added = { "d3d8.dll", "widescreen.ini", "widescreen.log", @"Data\widescreen.pack", @"Data\widescreen.pack.tmp" };

    static bool IsGame(string d)
    {
        return d != null && File.Exists(Path.Combine(d, "VirtualFarm.exe")) && File.Exists(Path.Combine(d, @"Data\Data.pack"));
    }

    // Our DLL carries this marker, so another mod's d3d8.dll is never overwritten or deleted.
    static bool IsForeignDll(string p)
    {
        return File.Exists(p) && !Encoding.ASCII.GetString(File.ReadAllBytes(p)).Contains("widescreen.ini");
    }

    static void Install(string dir, bool cleanPictures, Action<string> log)
    {
        if (IsForeignDll(Path.Combine(dir, "d3d8.dll")))
            throw new InvalidOperationException("Another d3d8.dll is already in the game folder. Remove it first.");
        LargeMemory.Set(dir); // first, so a running game stops the installation before anything is written
        Builder.Build(dir, cleanPictures, log);
        File.WriteAllBytes(Path.Combine(dir, "d3d8.dll"), Builder.Resource("d3d8.dll"));
        string ini = Path.Combine(dir, "widescreen.ini");
        if (!File.Exists(ini)) File.WriteAllBytes(ini, Builder.Resource("widescreen.ini"));
        log("Done.");
    }

    static void Uninstall(string dir)
    {
        LargeMemory.Restore(dir);
        foreach (string f in Added)
        {
            string p = Path.Combine(dir, f);
            if (f == "d3d8.dll" && IsForeignDll(p)) continue;
            if (File.Exists(p)) File.Delete(p);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        // Command line: setup.exe /install DIR [/original-pictures] | /uninstall DIR
        bool original = args.Length == 3 && args[0] == "/install" && args[2] == "/original-pictures";
        if (args.Length == 2 || original)
        {
            try
            {
                if (!IsGame(args[1])) throw new DirectoryNotFoundException("Game not found in " + args[1]);
                if (args[0] == "/install") Install(args[1], !original, Console.WriteLine);
                else if (args[0] == "/uninstall") Uninstall(args[1]);
                else return 2;
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
        Application.EnableVisualStyles();
        Application.Run(new Window());
        return 0;
    }

    class Window : Form
    {
        readonly TextBox path = new TextBox { Left = 12, Top = 32, Width = 380 };
        readonly Label status = new Label { Left = 12, Top = 128, Width = 470, Height = 36 };
        readonly CheckBox clean = new CheckBox { Left = 14, Top = 62, Width = 468, Checked = true,
            Text = "Cleaner, sharper pictures (untick to keep the original graphics)" };
        readonly Button install = new Button { Left = 12, Top = 92, Width = 120, Text = "Install" };
        readonly Button remove = new Button { Left = 140, Top = 92, Width = 120, Text = "Uninstall" };

        public Window()
        {
            Text = "Modern Virtual Farm";
            ClientSize = new System.Drawing.Size(494, 170);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Button browse = new Button { Left = 400, Top = 30, Width = 82, Text = "Browse..." };
            Controls.AddRange(new Control[] { new Label { Left = 12, Top = 12, Width = 400, Text = "Game folder (with VirtualFarm.exe):" },
                path, browse, clean, install, remove, status });
            string here = AppDomain.CurrentDomain.BaseDirectory;
            if (IsGame(here)) path.Text = here;
            browse.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog()) if (d.ShowDialog() == DialogResult.OK) path.Text = d.SelectedPath;
            };
            install.Click += delegate { bool c = clean.Checked; Run(delegate(string d) { Install(d, c, Report); }, "Installed. Start the game as usual."); };
            remove.Click += delegate { Run(Uninstall, "Removed. The game is back to its original state."); };
        }

        void Report(string s) { BeginInvoke((Action)delegate { status.Text = s; }); }

        void Run(Action<string> job, string ok)
        {
            string dir = path.Text.Trim();
            if (!IsGame(dir)) { status.Text = "VirtualFarm.exe was not found in this folder."; return; }
            install.Enabled = remove.Enabled = clean.Enabled = false;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string msg = ok;
                try { job(dir); }
                catch (UnauthorizedAccessException) { msg = "Access denied. Close the game, or run this installer as administrator."; }
                catch (IOException e) { msg = e.Message + " Close the game and try again."; }
                catch (Exception e) { msg = e.Message; }
                BeginInvoke((Action)delegate { status.Text = msg; install.Enabled = remove.Enabled = clean.Enabled = true; });
            });
        }
    }
}
