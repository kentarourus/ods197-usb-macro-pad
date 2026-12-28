using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

class Surface : Control
{
    public Surface()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false;
    }
}

partial class Studio : Form
{
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct Input
    {
        [FieldOffset(0)]
        public uint type;
        [FieldOffset(8)]
        public ushort key;
        [FieldOffset(16)]
        public int data;
        [FieldOffset(20)]
        public uint mouse;
    }

    [DllImport("user32.dll")]
    static extern uint SendInput(uint n, Input[] a, int size);
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);
    static string[] mice =
    {
        "左クリック",
        "右クリック",
        "中央クリック",
        "戻る (X1)",
        "進む (X2)",
        "ホイール上",
        "ホイール下",
        "横スクロール左",
        "横スクロール右"
    };
    static string[] defaults =
    {
        "17,67",
        "17,86",
        "17,90",
        "17,89",
        "17,83",
        "17,70",
        "17,65",
        "17,84",
        "17,16,9",
        "17,9",
        "91,16,83",
        "91,86"
    };
    static Dictionary<int, string> labels = new Dictionary<int, string>();
    static void Init()
    {
        foreach (int k in Enum.GetValues(typeof(Keys)).Cast<Keys>().Select(x => (int)x))
            if (k >= 8 && k <= 254)
                labels[k] = ((Keys)k).ToString();
        for (int i = 0; i < 10; i++)
            labels[i + 48] = i.ToString();
        labels[17] = "Ctrl";
        labels[16] = "Shift";
        labels[18] = "Alt";
        labels[91] = "Win";
        labels[13] = "Enter";
        labels[33] = "Page Up";
        labels[34] = "Page Down";
        labels[46] = "Delete";
        labels[27] = "Esc";
        labels[8] = "Backspace";
        for (int i = 0; i < mice.Length; i++)
            labels[256 + i] = mice[i];
    }

    public static Input[] Build(IEnumerable<int> codes)
    {
        var a = new List<Input>();
        var up = new Stack<Input>();
        foreach (int k in codes)
        {
            var t = new Input();
            if (k < 256)
            {
                t.type = 1;
                t.key = (ushort)k;
                t.data = (k >= 33 && k <= 40 || k >= 44 && k <= 46 || k >= 91 && k <= 93 || k == 111 || k == 144 || k == 163 || k == 165 || k >= 166 && k <= 183) ? 1 : 0;
                a.Add(t);
                t.data |= 2;
            }
            else
            {
                int i = k - 256;
                t.type = 0;
                if (i >= 5)
                {
                    t.mouse = i < 7 ? 2048u : 4096u;
                    t.data = i == 5 || i == 8 ? 120 : -120;
                    a.Add(t);
                    continue;
                }

                t.mouse = i < 3 ? 2u << (2 * i) : 128u;
                t.data = i < 3 ? 0 : i - 2;
                a.Add(t);
                t.mouse *= 2;
            }

            up.Push(t);
        }

        a.AddRange(up);
        return a.ToArray();
    }

    static int[] Parse(string s)
    {
        return s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
    }

    ListBox rows = new ListBox(), parts = new ListBox();
    ComboBox keys = new ComboBox(), mouse = new ComboBox();
    Label state = new Label(), preview = new Label();
    List<int> draft = new List<int>();
    NotifyIcon tray = new NotifyIcon();
    CheckBox pause = new CheckBox();
    Timer timer = new Timer();
    sealed class Unit
    {
        public int device = -1, sample = -1, mask = -1, last = -1, row = 0;
        public string[] bindings;
        public int[] layout;
        public string keysPath, layoutPath;
        public List<int> pending;
        public Unit(int index, Unit first)
        {
            string suffix = index == 0 ? "" : ".pad" + (index + 1);
            keysPath = Path.ChangeExtension(Application.ExecutablePath, suffix + ".keys");
            layoutPath = Path.ChangeExtension(Application.ExecutablePath, suffix + ".layout");
            bindings = first == null ? defaults.Concat(Enumerable.Repeat("", 4)).ToArray() : (string[])first.bindings.Clone();
            layout = first == null ? Enumerable.Range(0, 16).ToArray() : (int[])first.layout.Clone();
            if (File.Exists(keysPath))
            {
                var lines = File.ReadAllLines(keysPath);
                Array.Copy(lines, bindings, Math.Min(lines.Length, 16));
            }

            if (File.Exists(layoutPath))
            {
                var a = File.ReadAllLines(layoutPath).Select(int.Parse).ToArray();
                if (a.Length == 16 && a.Take(12).OrderBy(v => v).SequenceEqual(Enumerable.Range(0, 12)) && a.Skip(12).SequenceEqual(Enumerable.Range(12, 4)))
                    layout = a;
            }
        }
    }

    Unit[] units = new Unit[4];
    int chosen = 0;
    Unit Current
    {
        get
        {
            return units[chosen];
        }
    }

    string[] defs
    {
        get
        {
            return Current.bindings;
        }

        set
        {
            Current.bindings = value;
        }
    }

    int[] order
    {
        get
        {
            return Current.layout;
        }

        set
        {
            Current.layout = value;
        }
    }

    int prev
    {
        get
        {
            return Current.mask;
        }
    }

    int last
    {
        get
        {
            return Current.last;
        }

        set
        {
            Current.last = value;
        }
    }

    string file
    {
        get
        {
            return Current.keysPath;
        }
    }

    string layoutFile
    {
        get
        {
            return Current.layoutPath;
        }
    }

    Surface strip = new Surface();
    int stripHover = -1;
    int Connected
    {
        get
        {
            return units.Count(t => t.mask >= 0);
        }
    }

    void PaintStrip(object s, PaintEventArgs e)
    {
        var g = e.Graphics;
        Quality(g);
        using (var bg = new SolidBrush(Color.White))
            g.FillRectangle(bg, e.ClipRectangle);
        for (int i = 0; i < 4; i++)
        {
            if (!e.ClipRectangle.IntersectsWith(new Rectangle(29 + 237 * i, 0, 231, 44)))
                continue;
            Unit u = units[i];
            int x = 32 + 237 * i;
            bool selected = i == chosen, down = u.mask > 0;
            using (var b = Box(x, 1, 225, 40, 10))
            {
                Fill(g, b, C(down ? 0xe0faef : selected ? 0xe8efff : i == stripHover ? 0xeef1f6 : 0xf4f6fa));
                if (selected)
                    Stroke(g, b, C(blue), 1.65f);
            }

            Dot(g, x + 19, 21, 5, C(u.mask < 0 ? 0xbcc6d6 : down ? 0x00b576 : 0x17a580));
            Txt(g, "PAD  " + (i + 1), x + 33, 1, 75, 40, 15, selected ? blue : ink, true);
            string status = u.mask < 0 ? "未接続" : down ? "入力中" : "接続済み";
            Txt(g, status, x + 110, 1, 108, 40, 14, down ? 0x047451 : muted, down, true);
        }
    }

    int StripIndex(Point pt)
    {
        int x = pt.X - 32;
        if (pt.Y < 1 || pt.Y > 42 || x < 0 || x >= 948 || x % 237 >= 225)
            return -1;
        return x / 237;
    }

    void Choose(int index)
    {
        if (index < 0 || index >= 4 || chosen == index)
            return;
        Current.row = rows.SelectedIndex;
        Current.pending = new List<int>(draft);
        chosen = index;
        hot = -1;
        message = "";
        rows.SelectedIndex = Current.row;
        title.Text = Desc(Array.IndexOf(order, Current.row)) + "  の設定";
        draft = Current.pending == null ? Parse(defs[Current.row]).ToList() : new List<int>(Current.pending);
        RefreshDraft();
        Status();
        strip.Invalidate();
        scene.Invalidate();
        rows.Invalidate();
    }

    void InstallStrip()
    {
        strip.SetBounds(0, 82, 1000, 54);
        Controls.Add(strip);
        strip.Paint += PaintStrip;
        strip.MouseMove += (s, e) =>
        {
            int i = StripIndex(e.Location);
            if (i == stripHover)
                return;
            stripHover = i;
            strip.Cursor = i < 0 ? Cursors.Default : Cursors.Hand;
            strip.Invalidate();
        };
        strip.MouseLeave += delegate
        {
            stripHover = -1;
            strip.Invalidate();
        };
        strip.MouseClick += (s, e) =>
        {
            if (e.Button == MouseButtons.Left)
                Choose(StripIndex(e.Location));
        };
    }

    static Color C(int c)
    {
        return Color.FromArgb(255, (c >> 16) & 255, (c >> 8) & 255, c & 255);
    }

    static Color alpha(int a, int c)
    {
        return Color.FromArgb(a, C(c));
    }

    const int ink = 0x1b2840, muted = 0x57677f, blue = 0x3059d4, mint = 0x11efae, cloud = 0xf2f5fa;
    static GraphicsPath Box(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Fill(Graphics g, GraphicsPath p, Color c)
    {
        using (var b = new SolidBrush(c))
            g.FillPath(b, p);
    }

    static void Stroke(Graphics g, GraphicsPath p, Color c, float w)
    {
        using (var b = new Pen(c, w))
            g.DrawPath(b, p);
    }

    static void Rect(Graphics g, float x, float y, float w, float h, float r, Color c)
    {
        using (var p = Box(x, y, w, h, r))
            Fill(g, p, c);
    }

    static void Dot(Graphics g, float x, float y, float r, Color c)
    {
        using (var b = new SolidBrush(c))
            g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
    }

    static void Ring(Graphics g, float x, float y, float r, Color c, float w)
    {
        using (var b = new Pen(c, w))
            g.DrawEllipse(b, x - r, y - r, 2 * r, 2 * r);
    }

    static Dictionary<int, Font> cache = new Dictionary<int, Font>();
    static void Txt(Graphics g, string s, float x, float y, float w, float h, float size, int col, bool bold = false, bool center = false, bool italic = false)
    {
        bool latin = s.All(ch => ch < 128);
        int key = ((int)size) * 8 + (bold ? 1 : 0) + (italic ? 2 : 0) + (latin ? 4 : 0);
        Font f;
        if (!cache.TryGetValue(key, out f))
            cache[key] = f = new Font(latin ? "Segoe UI" : "Yu Gothic UI", size, (bold ? FontStyle.Bold : 0) | (italic ? FontStyle.Italic : 0), GraphicsUnit.Pixel);
        using (var b = new SolidBrush(C(col)))
        using (var fmt = new StringFormat())
        {
            fmt.Alignment = center ? StringAlignment.Center : StringAlignment.Near;
            fmt.LineAlignment = StringAlignment.Center;
            fmt.Trimming = StringTrimming.EllipsisCharacter;
            fmt.FormatFlags = StringFormatFlags.NoWrap;
            g.DrawString(s, f, b, new RectangleF(x, y, w, h), fmt);
        }
    }

    static void Quality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    static GraphicsPath Shell(float dy)
    {
        var p = new GraphicsPath();
        p.AddLine(272, 76 + dy, 728, 76 + dy);
        p.AddArc(556, 76 + dy, 344, 344, 270, 216);
        p.AddBezier(626.9f, 387.15f + dy, 601, 368 + dy, 600, 380 + dy, 500, 380 + dy);
        p.AddBezier(500, 380 + dy, 400, 380 + dy, 399, 368 + dy, 373.1f, 387.15f + dy);
        p.AddArc(100, 76 + dy, 344, 344, 54, 216);
        p.CloseFigure();
        return p;
    }

    static void Body(Graphics g)
    {
        using (var path = new GraphicsPath())
        {
            path.AddBezier(495, 79, 455, -7, 305, 3, 178, 125);
            path.AddBezier(178, 125, 127, 216, 104, 263, 58, 300);
            using (var pen = new Pen(C(0x333438), 12))
            {
                pen.EndCap = LineCap.Round;
                g.DrawPath(pen, path);
            }
        }

        using (var p = Shell(5))
            Fill(g, p, C(0xaeb0b8));
        using (var p = Shell(0))
        {
            Fill(g, p, C(0xd5d5d9));
            Stroke(g, p, C(0xbcbfc5), 1.5f);
        }

        Dot(g, 272, 256, 94, C(0xdadade));
        Ring(g, 272, 256, 94, C(0xb3b4ba), 3f);
        Dot(g, 728, 256, 149, C(0x777981));
        for (int j = 0; j < 2; j++)
        {
            var st = g.Save();
            g.TranslateTransform(728 + (j == 0 ? -38 : 38), 256 + (j == 0 ? -30 : 30));
            g.RotateTransform(-38.29f);
            Rect(g, -86, -37, 172, 74, 37, C(0xe1e1e4));
            g.Restore(st);
        }
    }

    string[] names =
    {
        "X",
        "A",
        "B",
        "Y",
        "L",
        "R",
        "",
        "",
        "SELECT",
        "START",
        "",
        "",
        "↑",
        "↓",
        "←",
        "→"
    };
    int[] cx =
    {
        728,
        804,
        728,
        652,
        285,
        715,
        635,
        719,
        427,
        514,
        803,
        887,
        272,
        272,
        226,
        318
    };
    int[] cy =
    {
        196,
        256,
        316,
        256,
        68,
        68,
        581,
        581,
        278,
        278,
        581,
        581,
        210,
        302,
        256,
        256
    };
    static int[] palette =
    {
        0x155abe,
        0xce1d30,
        0xeaba26,
        0x159969
    }, shade =
    {
        0x10377f,
        0x961323,
        0xb48812,
        0x0d6447
    };
    int hot = -1;
    bool Down(int i)
    {
        return prev >= 0 && (prev & (1 << order[i])) != 0;
    }

    string TagName(int i)
    {
        return names[i] == "" ? "#" + (order[i] + 1) : names[i];
    }

    string Desc(int i)
    {
        return TagName(i) + (i < 12 && names[i] != "" ? "   #" + (order[i] + 1) : "");
    }

    string Combo(int i)
    {
        return defs[order[i]] == "" ? "未設定" : ShowKeys(Parse(defs[order[i]]));
    }

    const int graphite = 0x44454c, signal = 0x00a57b;
    void Face(Graphics g, int i, Unit u)
    {
        int x = cx[i], y = cy[i];
        bool on = Held(u, i);
        Dot(g, x, y, 32, C(0x34363e));
        if (on || hot == i)
            Ring(g, x, y, 35, C(on ? mint : 0xffffff), on ? 5 : 2);
        if (!on)
            Dot(g, x, y + 2, 29, C(shade[i]));
        Dot(g, x, y + (on ? 1 : -1), on ? 27 : 29, C(on ? shade[i] : palette[i]));
        int dx = i == 0 || i == 1 ? 47 : -47, dy = i == 0 || i == 1 ? -39 : 39;
        Txt(g, names[i], x + dx - 15, y + dy - 15, 30, 30, 22, 0xffffff, true, true, false);
    }

    static GraphicsPath ShoulderShape(int i)
    {
        var p = new GraphicsPath();
        p.AddBezier(193, 96, 205, 73, 238, 56, 278, 56);
        p.AddLine(278, 56, 345, 56);
        p.AddBezier(345, 56, 353, 56, 358, 60, 358, 67);
        p.AddLine(358, 67, 358, 76);
        p.AddLine(358, 76, 272, 76);
        p.AddArc(100, 76, 344, 344, 270, -27.34f);
        p.CloseFigure();
        if (i == 5)
            using (var m = new Matrix(-1, 0, 0, 1, 1000, 0))
                p.Transform(m);
        return p;
    }

    void Shoulder(Graphics g, int i, Unit u)
    {
        bool on = Held(u, i);
        using (var p = ShoulderShape(i))
        {
            Fill(g, p, C(on ? 0xb4f2df : hot == i ? 0xdde6ff : 0xe4e5e9));
            Stroke(g, p, C(on ? signal : hot == i ? blue : 0xadb0b9), on ? 3 : 1.4f);
        }

        Txt(g, names[i], cx[i] - 30, 55, 60, 21, 13, 0x525564, true, true);
    }

    void Middle(Graphics g, int i, Unit u)
    {
        var save = g.Save();
        g.TranslateTransform(cx[i], cy[i]);
        g.RotateTransform(-38);
        bool on = Held(u, i);
        using (var p = Box(-36, -14, 72, 28, 14))
        {
            Fill(g, p, C(0xc5c7ce));
            if (on || i == hot)
                Stroke(g, p, C(on ? signal : blue), 3);
        }

        Rect(g, -34, -13, 68, 26, 13, C(0x26272e));
        Rect(g, -30, -10, 60, 18, 9, C(on ? signal : 0x60616b));
        g.Restore(save);
        Txt(g, names[i], cx[i] - 42, 313, 84, 24, 15, 0x55555e, true, true, false);
    }

    void Cross(Graphics g, Unit u)
    {
        var st = g.Save();
        g.TranslateTransform(272, 256);
        g.ScaleTransform(.81f, .81f);
        for (int k = 0; k < 2; k++)
        {
            int offset = k == 0 ? 3 : 0;
            var color = C(k == 0 ? 0x242630 : graphite);
            Rect(g, -28, -86 + offset, 56, 172, 7, color);
            Rect(g, -86, -28 + offset, 172, 56, 7, color);
        }

        Dot(g, 0, 0, 20, C(0x3a3b41));
        foreach (int i in new[]
        {
            12,
            15,
            13,
            14
        }

        )
        {
            bool on = Held(u, i);
            if (on || i == hot)
                Rect(g, -25, -83, 50, 54, 6, C(on ? 0x116854 : 0x535664));
            using (var p = new GraphicsPath())
            {
                p.AddPolygon(new Point[] { new Point(0, -71), new Point(13, -52), new Point(-13, -52) });
                Fill(g, p, on ? C(mint) : C(0x64656c));
            }

            g.RotateTransform(90);
        }

        g.Restore(st);
    }

    Surface scene = new Surface(), head = new Surface();
    Panel edit = new Panel();
    Bitmap body;
    bool editing = false;
    int nav = -1;
    string message = "";
    void DrawScene(object sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Quality(g);
        g.DrawImageUnscaled(body, 0, 0);
        PaintButtons(g, Current);
        Rect(g, 42, 452, 916, 89, 16, alpha(14, ink));
        Rect(g, 42, 449, 916, 89, 16, Color.White);
        int[] active = Enumerable.Range(0, 16).Where(Down).ToArray();
        bool down = active.Length > 0;
        int focus = hot >= 0 ? hot : last;
        string target = down ? string.Join("  +  ", active.Select(Desc)) : focus < 0 ? (prev < 0 ? "未接続" : "入力待ち") : Desc(focus);
        string text = down ? string.Join("   /   ", active.Select(Combo)) : focus < 0 ? (prev < 0 ? "接続前でも割り当てを編集できます" : "ボタンを押すか、カーソルを合わせてください") : Combo(focus);
        Dot(g, 71, 475, 5, C(down ? 0x0bbc84 : 0x9cacc2));
        Txt(g, down ? "押下中" : hot >= 0 ? "プレビュー" : last >= 0 ? "直前の入力" : "入力状態", 82, 462, 175, 24, 14, muted, true);
        Txt(g, target, 64, 485, 336, 42, 21, ink, true);
        Rect(g, 413, 467, 1, 52, .5f, C(0xe5e9ef));
        Txt(g, "割り当て", 441, 462, 200, 24, 14, muted, true);
        Txt(g, text, 440, 485, 496, 42, focus < 0 && !down ? 16 : 20, ink, down || focus >= 0);
        Txt(g, "クリックで編集   ·   右クリックでボタン番号を変更", 42, 562, 464, 38, 14, muted);
        Txt(g, "予備入力", 508, 562, 83, 38, 14, muted, true, true);
        foreach (int i in new[]
        {
            6,
            7,
            10,
            11
        }

        )
        {
            bool on = Down(i);
            Rect(g, cx[i] - 36, 563, 72, 36, 10, C(on ? mint : hot == i ? 0xdce5ff : 0xe4e9f2));
            Txt(g, TagName(i), cx[i] - 36, 563, 72, 36, 15, ink, true, true);
        }
    }

    int Hit(Point p)
    {
        for (int i = 0; i < 16; i++)
        {
            int x = p.X - cx[i], y = p.Y - cy[i];
            if (i < 4)
            {
                if (x * x + y * y <= 35 * 35)
                    return i;
            }
            else if (i < 6)
            {
                using (var outline = ShoulderShape(i))
                    if (outline.IsVisible(p))
                        return i;
            }
            else if (i == 8 || i == 9)
            {
                if (Math.Abs(x) < 35 && Math.Abs(y + x * .78) < 20)
                    return i;
            }
            else if (i < 12)
            {
                if (Math.Abs(x) < 37 && Math.Abs(y) < 20)
                    return i;
            }
            else if (Math.Abs(x) < 24 && Math.Abs(y) < 24)
                return i;
        }

        return -1;
    }

    void Hover(int i)
    {
        if (hot == i)
            return;
        hot = i;
        scene.Cursor = i < 0 ? Cursors.Default : Cursors.Hand;
        scene.Invalidate();
    }

    void ClickPad(object sender, MouseEventArgs e)
    {
        int i = Hit(e.Location);
        if (i < 0)
            return;
        if (e.Button == MouseButtons.Left)
        {
            rows.SelectedIndex = order[i];
            Page(true);
        }

        if (e.Button != MouseButtons.Right || i >= 12)
            return;
        var menu = new ContextMenuStrip();
        for (int n = 0; n < 12; n++)
        {
            int v = n;
            var item = new ToolStripMenuItem("入力 #" + (n + 1) + "     " + TagName(Array.IndexOf(order, n)))
            {
                Checked = n == order[i]
            };
            item.Click += delegate
            {
                int j = Array.IndexOf(order, v);
                var next = (int[])order.Clone();
                next[j] = order[i];
                next[i] = v;
                try
                {
                    File.WriteAllLines(layoutFile, next.Select(a => a.ToString()));
                    order = next;
                    title.Text = Desc(Array.IndexOf(order, rows.SelectedIndex)) + "  の設定";
                    last = -1;
                    rows.Invalidate();
                    scene.Invalidate();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message);
                }
            };
            menu.Items.Add(item);
        }

        menu.Closed += delegate
        {
            menu.Dispose();
        };
        menu.Show(scene, e.Location);
    }

    void Header(object sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Quality(g);
        g.Clear(Color.White);
        Rect(g, 32, 21, 40, 40, 12, C(blue));
        Rect(g, 40, 39, 14, 4, 2, Color.White);
        Rect(g, 45, 34, 4, 14, 2, Color.White);
        Dot(g, 61, 37, 3, C(mint));
        Dot(g, 61, 45, 3, Color.White);
        Txt(g, "Macro Pad", 82, 11, 170, 36, 23, ink, true);
        Txt(g, "USB   /   ODS197", 84, 42, 180, 22, 12, muted, true);
        Rect(g, 218, 18, 326, 46, 13, C(0xeff2f8));
        int selected = overview ? 0 : editing ? 2 : 1;
        Rect(g, 222 + 106 * selected, 22, 106, 38, 10, Color.White);
        Txt(g, "全台表示", 222, 18, 106, 46, 15, overview ? blue : muted, true, true);
        Txt(g, "個別表示", 328, 18, 106, 46, 15, selected == 1 ? blue : muted, true, true);
        Txt(g, "マクロ設定", 434, 18, 106, 46, 15, editing ? blue : muted, true, true);
        Dot(g, 565, 41, 5, C(Connected == 0 ? 0xe5a535 : 0x0bb584));
        Txt(g, Connected + " / 4 台 接続", 577, 20, 117, 42, 14, muted, true);
        Rect(g, 700, 21, 111, 40, 10, C(pause.Checked ? 0xffebc9 : nav == 2 ? 0xe6ebf4 : cloud));
        Txt(g, pause.Checked ? "再開する" : "一時停止", 700, 21, 111, 40, 15, ink, true, true);
        Rect(g, 823, 21, 145, 40, 10, C(nav == 3 ? 0x2444b2 : blue));
        Txt(g, pause.Checked ? "閉じる" : "閉じて使う", 823, 21, 145, 40, 15, 0xffffff, true, true);
    }

    int Nav(Point p)
    {
        if (p.Y < 18 || p.Y > 64)
            return -1;
        if (p.X >= 218 && p.X < 544)
            return p.X < 328 ? 4 : p.X < 434 ? 0 : 1;
        if (p.X >= 700 && p.X <= 811)
            return 2;
        if (p.X >= 823 && p.X <= 968)
            return 3;
        return -1;
    }

    bool overview = false;
    Surface[] tiles = new Surface[4];
    int overTile = -1;
    static bool Held(Unit u, int key)
    {
        return u.mask > 0 && (u.mask & (1 << u.layout[key])) != 0;
    }

    void PaintButtons(Graphics g, Unit u)
    {
        for (int i = 0; i < 4; i++)
            Face(g, i, u);
        Shoulder(g, 4, u);
        Shoulder(g, 5, u);
        Middle(g, 8, u);
        Middle(g, 9, u);
        Cross(g, u);
    }

    Label empty = new Label();
    int layoutCount;
    static readonly float[] zoom =
    {
        0,
        1f,
        .67f,
        .43f,
        .43f
    };
    static readonly Point[] origin =
    {
        Point.Empty,
        new Point(-32, 42),
        new Point(-11, 8),
        new Point(15, 40),
        new Point(15, 40)
    };
    Bitmap[] shells = new Bitmap[5];
    Bitmap ShellImage(int count)
    {
        int slot = Math.Min(count, 3);
        if (shells[slot] != null)
            return shells[slot];
        float z = zoom[slot];
        int w = (int)(1000 * z), h = (int)Math.Ceiling(437 * z);
        var picture = new Bitmap(w, h);
        using (var bmp = new Bitmap(w * 2, h * 2))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                Quality(g);
                g.ScaleTransform(z * 2, z * 2);
                Body(g);
            }

            using (var g = Graphics.FromImage(picture))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, 0, 0, w, h);
            }
        }

        return shells[slot] = picture;
    }

    void LayoutGrid()
    {
        SuspendLayout();
        int count = layoutCount = Connected;
        empty.Visible = overview && count == 0;
        overTile = -1;
        int k = 0;
        for (int i = 0; i < 4; i++)
        {
            var t = tiles[i];
            if (!overview || units[i].mask < 0)
            {
                t.Visible = false;
                continue;
            }

            int x = count <= 2 ? 32 : count == 3 && k == 2 ? 270 : 32 + 476 * (k % 2);
            int y = 98 + (count <= 2 ? k : k / 2) * 326;
            t.SetBounds(x, y, count <= 2 ? 936 : 460, count == 1 ? 636 : 310);
            t.Visible = true;
            t.Invalidate();
            k++;
        }

        ResumeLayout();
    }

    void DrawTile(Graphics g, int n)
    {
        Unit u = units[n];
        bool on = u.mask > 0;
        Quality(g);
        g.Clear(C(cloud));
        int count = layoutCount;
        if (count == 0 || u.mask < 0)
            return;
        bool duo = count == 2, compact = count >= 3;
        int w = tiles[n].Width, h = tiles[n].Height;
        using (var edge = Box(2, 2, w - 4, h - 4, 16))
        {
            Fill(g, edge, Color.White);
            Stroke(g, edge, C(on ? signal : overTile == n ? blue : 0xe0e6ef), on || overTile == n ? 2 : 1);
        }

        Point offset = origin[count];
        float z = zoom[count];
        g.DrawImageUnscaled(ShellImage(count), offset);
        var saved = g.Save();
        g.TranslateTransform(offset.X, offset.Y);
        g.ScaleTransform(z, z);
        PaintButtons(g, u);
        g.Restore(saved);
        int start = duo ? 646 : 25, top = duo ? 42 : compact ? 26 : 36;
        Dot(g, start, top, 5, C(0x0bb584));
        Txt(g, "PAD  " + (n + 1), start + 12, top - 21, 96, 40, compact ? 18 : 21, ink, true);
        Txt(g, on ? "押下中" : "接続済み", start + 102, top - 20, 86, 40, 14, on ? 0x007857 : muted, true);
        Txt(g, "個別表示  ›", w - 122, top - 20, 109, 40, 14, overTile == n ? blue : muted, true, true);
        int[] buttons = on ? Enumerable.Range(0, 16).Where(k => Held(u, k)).ToArray() : u.last >= 0 ? new[]
        {
            u.last
        }

        : new int[0];
        string buttonText = buttons.Length == 0 ? "入力待ち" : string.Join(" + ", buttons.Select(k => names[k] == "" ? "#" + (u.layout[k] + 1) : names[k]));
        string assignment = buttons.Length == 0 ? "—" : string.Join("   /   ", buttons.Select(k => u.bindings[u.layout[k]] == "" ? "未設定" : ShowKeys(Parse(u.bindings[u.layout[k]]))));
        int bg = on ? 0xe2f8ef : 0xf3f6fa, caption = on ? 0x007857 : muted;
        string label = on ? "押下中" : u.last < 0 ? "入力状態" : "直前の入力";
        if (duo)
        {
            Rect(g, 635, 76, 276, 205, 13, C(bg));
            Txt(g, label, 654, 89, 242, 28, 14, caption, true);
            Txt(g, buttonText, 653, 116, 244, 48, buttonText.Length > 12 ? 17 : 24, ink, true);
            Rect(g, 655, 176, 236, 1, .5f, C(0xd8e1eb));
            Txt(g, "割り当て", 654, 186, 242, 29, 14, muted, true);
            Txt(g, assignment, 653, 213, 244, 50, assignment.Length > 16 ? 16 : 21, ink, true);
        }
        else if (!compact)
        {
            Rect(g, 26, 493, 884, 116, 14, C(bg));
            Txt(g, label, 52, 506, 310, 31, 16, caption, true);
            Txt(g, buttonText, 51, 539, 321, 52, 24, ink, true);
            Rect(g, 390, 512, 1, 78, .5f, C(0xd8e1eb));
            Txt(g, "割り当て", 422, 506, 460, 31, 16, muted, true);
            Txt(g, assignment, 421, 539, 460, 52, 23, ink, true);
        }
        else
        {
            Rect(g, 17, 237, 426, 55, 10, C(bg));
            if (buttons.Length == 0)
            {
                Txt(g, "入力待ち", 17, 237, 426, 55, 15, muted, false, true);
                return;
            }

            Txt(g, on ? "押下中" : "直前", 27, 237, 64, 55, 13, caption, true, true);
            Txt(g, buttonText, 93, 237, 127, 55, 17, ink, true);
            Rect(g, 220, 250, 1, 29, .5f, C(0xcdd7e3));
            Txt(g, assignment, 236, 237, 199, 55, 16, ink, true);
        }
    }

    int GridHit(Point pt)
    {
        if (layoutCount == 0)
            return -1;
        var offset = origin[layoutCount];
        var z = zoom[layoutCount];
        int i = Hit(new Point((int)Math.Round((pt.X - offset.X) / z), (int)Math.Round((pt.Y - offset.Y) / z)));
        return i >= 0 && cy[i] < 450 ? i : -1;
    }

    void SelectTile(int n, Point pt)
    {
        if (units[n].mask < 0)
            return;
        int i = GridHit(pt);
        Choose(n);
        if (i >= 0)
        {
            rows.SelectedIndex = order[i];
            Page(true);
        }
        else
            Page(false);
    }

    void InstallGrid()
    {
        empty.Text = "コントローラーの接続を待っています";
        empty.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        empty.ForeColor = C(muted);
        empty.TextAlign = ContentAlignment.MiddleCenter;
        empty.SetBounds(40, 354, 920, 110);
        empty.Visible = false;
        Controls.Add(empty);
        for (int k = 0; k < 4; k++)
        {
            int n = k;
            var tile = tiles[n] = new Surface();
            tile.Visible = false;
            tile.Cursor = Cursors.Hand;
            tile.AccessibleName = "PAD " + (n + 1);
            tile.SetBounds(32 + 476 * (n % 2), 98 + 326 * (n / 2), 460, 310);
            Controls.Add(tile);
            tile.Paint += (s, e) => DrawTile(e.Graphics, n);
            tile.MouseEnter += delegate
            {
                overTile = n;
                tile.Invalidate();
            };
            tile.MouseLeave += delegate
            {
                if (overTile == n)
                    overTile = -1;
                tile.Invalidate();
            };
            tile.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    SelectTile(n, e.Location);
            };
        }
    }

    void Page(bool value, bool grid = false)
    {
        overview = grid;
        editing = value;
        message = "";
        overTile = -1;
        SuspendLayout();
        edit.Visible = value;
        scene.Visible = !value && !grid;
        strip.Visible = !grid;
        LayoutGrid();
        ResumeLayout();
        head.Invalidate();
        Hover(-1);
        Status();
    }

    void Status()
    {
        if (overview)
        {
            state.Text = (pause.Checked ? "一時停止中    |    " : "") + "本体をクリックで個別表示、ボタンをクリックで設定。プレビュー中はマクロを送信しません。";
            return;
        }

        state.Text = "PAD " + (chosen + 1) + "    |    " + (message != "" ? message : pause.Checked ? "一時停止中です。再開するまでマクロは動作しません。" : editing ? "変更したら「保存して適用」を押してください。" : "プレビュー中はマクロを送信しません。「閉じて使う」で全台が有効になります。");
    }

    string ShowKeys(IEnumerable<int> codes)
    {
        return string.Join(" + ", codes.Select(k => labels[k]));
    }

    void RefreshDraft()
    {
        parts.Items.Clear();
        foreach (int k in draft)
            parts.Items.Add(labels[k]);
        preview.Text = draft.Count == 0 ? "割り当てなし" : ShowKeys(draft);
    }

    void Add(int k)
    {
        if (!draft.Contains(k))
        {
            draft.Add(k);
            RefreshDraft();
        }
    }

    void Save()
    {
        int i = rows.SelectedIndex;
        if (i < 0)
            return;
        var copy = (string[])defs.Clone();
        copy[i] = string.Join(",", draft);
        try
        {
            File.WriteAllLines(file, copy);
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message);
            return;
        }

        defs = copy;
        rows.Invalidate();
        scene.Invalidate();
        message = Desc(Array.IndexOf(order, i)) + " の割り当てを保存しました";
        Status();
    }

    T Put<T>(T c, string s, int x, int y, int w, int h)
        where T : Control
    {
        c.Text = s;
        c.SetBounds(x, y, w, h);
        edit.Controls.Add(c);
        return c;
    }

    Button Btn(string s, int x, int y, int w, Action a)
    {
        var b = Put(new Button(), s, x, y, w, 40);
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = Color.White;
        b.FlatAppearance.BorderColor = C(0xd4ddea);
        b.Cursor = Cursors.Hand;
        b.Click += delegate
        {
            message = "";
            Status();
            a();
        };
        return b;
    }

    Label title;
    void EditorUI()
    {
        edit.SetBounds(0, 136, 1000, 614);
        Controls.Add(edit);
        Put(new Label(), "ボタンと割り当て", 44, 22, 334, 38).Font = new Font(Font.FontFamily, 14, FontStyle.Bold);
        Put(rows, "", 44, 73, 370, 512);
        rows.BorderStyle = BorderStyle.None;
        rows.IntegralHeight = false;
        rows.DrawMode = DrawMode.OwnerDrawFixed;
        rows.ItemHeight = 32;
        rows.DrawItem += (s, e) =>
        {
            if (e.Index < 0)
                return;
            int slot = Array.IndexOf(order, e.Index);
            var g = e.Graphics;
            Quality(g);
            int y = e.Bounds.Y;
            bool sel = rows.SelectedIndex == e.Index;
            using (var b = new SolidBrush(C(sel ? 0xdfe9ff : 0xffffff)))
                g.FillRectangle(b, e.Bounds);
            Dot(g, 17, y + 16, 4, C(Down(slot) ? 0x0bbb84 : slot < 4 ? palette[slot] : 0xc3cddd));
            Txt(g, Desc(slot), 31, y, 118, 32, 14, sel ? blue : ink, true);
            Txt(g, Combo(slot), 155, y, 195, 32, 14, sel ? blue : muted);
        };
        for (int i = 0; i < 16; i++)
            rows.Items.Add(i);
        title = Put(new Label(), "", 453, 22, 500, 38);
        title.Font = new Font(Font.FontFamily, 14, FontStyle.Bold);
        int x = 453;
        foreach (int v in new[]
        {
            17,
            16,
            18,
            91
        }

        )
        {
            int k = v;
            Btn(labels[k], x, 73, 117, () => Add(k));
            x += 129;
        }

        var ids = labels.Keys.Where(k => k < 256).OrderBy(k => labels[k]).ToArray();
        Put(keys, "", 453, 137, 324, 33);
        keys.DropDownStyle = ComboBoxStyle.DropDownList;
        foreach (int k in ids)
            keys.Items.Add(labels[k]);
        keys.SelectedIndex = Array.IndexOf(ids, 65);
        Btn("キーを追加", 791, 131, 166, () => Add(ids[keys.SelectedIndex]));
        Put(mouse, "", 453, 192, 324, 33);
        mouse.DropDownStyle = ComboBoxStyle.DropDownList;
        mouse.Items.AddRange(mice);
        mouse.SelectedIndex = 0;
        Btn("マウスを追加", 791, 186, 166, () => Add(256 + mouse.SelectedIndex));
        Put(new Label(), "組み合わせ", 453, 253, 400, 27).ForeColor = C(muted);
        Put(preview, "", 453, 282, 504, 57);
        preview.AutoEllipsis = true;
        preview.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
        Put(parts, "", 453, 346, 324, 152);
        parts.BorderStyle = BorderStyle.None;
        parts.IntegralHeight = false;
        Btn("選択項目を削除", 791, 346, 166, () =>
        {
            if (parts.SelectedIndex >= 0)
                draft.RemoveAt(parts.SelectedIndex);
            RefreshDraft();
        });
        Btn("すべてクリア", 791, 399, 166, () =>
        {
            draft.Clear();
            RefreshDraft();
        });
        rows.SelectedIndexChanged += delegate
        {
            if (rows.SelectedIndex >= 0)
            {
                message = "";
                Status();
                title.Text = Desc(Array.IndexOf(order, rows.SelectedIndex)) + "  の設定";
                draft = Parse(defs[rows.SelectedIndex]).ToList();
                RefreshDraft();
            }
        };
        rows.SelectedIndex = 0;
        var save = Btn("保存して適用", 453, 545, 245, Save);
        save.BackColor = C(blue);
        save.ForeColor = Color.White;
        Btn("プレビューに戻る", 712, 545, 245, () => Page(false));
    }

    public static int Mask(int[] d)
    {
        int m = d[8] & 4095, p = d[10];
        if (d[3] < 16000 || p == 0 || p == 4500 || p == 31500)
            m |= 4096;
        if (d[3] > 49000 || p == 18000 || p == 13500 || p == 22500)
            m |= 8192;
        if (d[2] < 16000 || p == 27000 || p == 22500 || p == 31500)
            m |= 16384;
        if (d[2] > 49000 || p == 9000 || p == 4500 || p == 13500)
            m |= 32768;
        return m;
    }

    static bool Compatible(int id)
    {
        byte[] caps = new byte[728];
        return Pad.joyGetDevCapsW((IntPtr)id, caps, caps.Length) == 0 && BitConverter.ToInt32(caps, 0) == 0x10810;
    }

    [ThreadStatic]
    static int[] packet;
    static int ReadMask(int id)
    {
        int[] d = packet ?? (packet = new int[13]);
        d[0] = 52;
        d[1] = 195;
        d[10] = 65535;
        return Pad.joyGetPosEx(id, d) == 0 ? Mask(d) : -1;
    }

    Func<int, bool> match = Compatible;
    Func<int, int> read = ReadMask;
    string slotPath = Path.ChangeExtension(Application.ExecutablePath, ".slots");
    void LoadSlots()
    {
        try
        {
            if (!File.Exists(slotPath))
                return;
            int[] ids = File.ReadAllLines(slotPath).Select(int.Parse).ToArray();
            if (ids.Length != 4 || ids.Any(v => v < -1 || v >= 16) || ids.Where(v => v >= 0).Distinct().Count() != ids.Count(v => v >= 0))
                return;
            for (int i = 0; i < 4; i++)
                units[i].device = ids[i];
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (FormatException)
        {
        }
        catch (OverflowException)
        {
        }
    }

    void SaveSlots()
    {
        try
        {
            File.WriteAllLines(slotPath, units.Select(t => t.device.ToString()));
        }
        catch (IOException)
        {
            NotifyUI(delegate
            {
                message = "接続順を保存できませんでした";
                Status();
            });
        }
        catch (UnauthorizedAccessException)
        {
            NotifyUI(delegate
            {
                message = "接続順を保存できませんでした";
                Status();
            });
        }
    }

    // Only the reader touches the Windows IDs and samples after startup.
    // Never wait for a device or a settings write on the window thread.
    volatile bool stopping;
    int rediscover = 0;
    int epoch;
    bool threaded;
    void Reader()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long next = 0, change = -1;
        while (!stopping)
        {
            long now = watch.ElapsedMilliseconds;
            if (System.Threading.Interlocked.Exchange(ref rediscover, 0) != 0 && change < 0)
                change = now + 180;
            bool due = change >= 0 && now >= change;
            bool scan = due || now >= next;
            Poll(scan);
            if (scan)
            {
                if (due)
                    change = -1;
                next = watch.ElapsedMilliseconds + (units.Any(x => x.sample >= 0) ? 8000 : 1800);
            }

            System.Threading.Thread.Sleep(units.Any(x => x.sample >= 0) ? 12 : 75);
        }
    }

    void StartReader()
    {
        threaded = true;
        var reader = new System.Threading.Thread(Reader)
        {
            IsBackground = true,
            Name = "USB Macro Pad reader"
        };
        reader.Start();
    }

    void NotifyUI(Action callback)
    {
        if (!threaded)
        {
            callback();
            return;
        }

        if (stopping)
            return;
        try
        {
            BeginInvoke(callback);
        }
        catch (InvalidOperationException)
        {
            stopping = true;
        }
    }

    void Sample(Unit u, int value)
    {
        if (u.sample == value)
            return;
        u.sample = value;
        int stamp = System.Threading.Volatile.Read(ref epoch);
        int when = Environment.TickCount;
        NotifyUI(delegate
        {
            bool fresh = stamp == epoch && unchecked(Environment.TickCount - when) < 300;
            UpdateMask(u, value, fresh);
        });
    }

    void Poll(bool discover)
    {
        foreach (Unit u in units)
        {
            if (u.device < 0 || (!discover && u.sample < 0))
                continue;
            int value = discover && !match(u.device) ? -1 : read(u.device);
            if (value < 0 && u.sample >= 0)
                System.Threading.Interlocked.Exchange(ref rediscover, 1);
            Sample(u, value);
        }

        if (!discover)
            return;
        bool changed = false;
        for (int id = 0; id < 16; id++)
        {
            if (units.All(t => t.sample >= 0))
                break;
            if (units.Any(t => t.device == id) || !match(id))
                continue;
            int value = read(id);
            if (value < 0)
                continue;
            var free = units.FirstOrDefault(t => t.device < 0) ?? units.First(t => t.sample < 0);
            free.device = id;
            changed = true;
            Sample(free, value);
        }

        if (changed)
            SaveSlots();
    }

    void UpdateMask(Unit u, int mask, bool fresh = true)
    {
        if (u.mask == mask)
            return;
        int old = u.mask;
        if (Visible && (old < 0 || mask < 0))
            head.Invalidate();
        int down = u.mask < 0 || mask < 0 ? 0 : mask & ~u.mask;
        u.mask = mask;
        if (mask < 0)
            u.last = -1;
        else if (mask > 0)
            u.last = Enumerable.Range(0, 16).First(k => (mask & (1 << u.layout[k])) != 0);
        if (overview && (old < 0 || mask < 0))
            LayoutGrid();
        if (Visible && WindowState != FormWindowState.Minimized)
        {
            if (overview)
                tiles[Array.IndexOf(units, u)].Invalidate();
            else if (Math.Sign(old) != Math.Sign(mask))
                strip.Invalidate(new Rectangle(29 + 237 * Array.IndexOf(units, u), 0, 231, 44));
            if (!overview && u == Current)
            {
                if (!editing)
                    scene.Invalidate();
                else
                {
                    int changes = Math.Max(0, old) ^ Math.Max(0, mask);
                    for (int n = 0; n < 16; n++)
                        if ((changes & (1 << n)) != 0)
                            rows.Invalidate(rows.GetItemRectangle(n));
                }
            }
        }

        if (!fresh || down == 0 || Visible || pause.Checked || tray.ContextMenuStrip.Visible)
            return;
        for (int i = 0; i < 16; i++)
            if ((down & (1 << i)) != 0)
            {
                var codes = Parse(u.bindings[i]);
                if (codes.Length == 0)
                    continue;
#if TEST
  events.Add(Array.IndexOf(units,u)+":"+i+":"+u.bindings[i]);
#else
                var a = Build(codes.Where(k => k >= 256 || GetAsyncKeyState(k) >= 0));
                if (a.Length > 0 && SendInput((uint)a.Length, a, 40) != a.Length)
                    tray.ShowBalloonTip(2000, "USB Macro Pad", "入力を送信できませんでした", ToolTipIcon.Warning);
#endif
            }
    }

#if TEST
List<string> events=new List<string>();
#endif
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x219)
            System.Threading.Interlocked.Exchange(ref rediscover, 1);
        base.WndProc(ref m);
    }

    void Tick(object s, EventArgs e)
    {
        if (reopen != null && reopen.WaitOne(0))
            Open();
    }

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr handle);
    static System.Threading.EventWaitHandle reopen = null;
    void Open()
    {
        if (!Visible)
            Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        if (!Screen.AllScreens.Any(m => m.WorkingArea.IntersectsWith(Bounds)))
            CenterToScreen();
        BringToFront();
        Activate();
        SetForegroundWindow(Handle);
    }

    Studio(bool test)
    {
        for (int k = 0; k < 4; k++)
            units[k] = new Unit(k, units[0]);
        if (!test)
            LoadSlots();
        Font = new Font("Yu Gothic UI", 10.5f);
        AutoScaleMode = AutoScaleMode.None;
        Text = "USB Macro Pad   |   ODS197";
        BackColor = C(cloud);
        ForeColor = C(ink);
        ClientSize = new Size(1000, 794);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        if (Screen.PrimaryScreen.WorkingArea.Height < 844)
        {
            AutoScroll = true;
            ClientSize = new Size(1020, Screen.PrimaryScreen.WorkingArea.Height - 56);
        }

        head.SetBounds(0, 0, 1000, 82);
        Controls.Add(head);
        head.Paint += Header;
        head.MouseMove += (s, e) =>
        {
            int n = Nav(e.Location);
            if (nav == n)
                return;
            nav = n;
            head.Cursor = n < 0 ? Cursors.Default : Cursors.Hand;
            head.Invalidate();
        };
        head.MouseLeave += delegate
        {
            nav = -1;
            head.Invalidate();
        };
        head.MouseClick += (s, e) =>
        {
            if (e.Button != MouseButtons.Left)
                return;
            message = "";
            switch (Nav(e.Location))
            {
                case 0:
                    Page(false);
                    break;
                case 1:
                    Page(true);
                    break;
                case 2:
                    pause.Checked = !pause.Checked;
                    break;
                case 3:
                    Hide();
                    break;
                case 4:
                    Page(false, true);
                    break;
            }
        };
        body = new Bitmap(1000, 614);
        using (var bmp = new Bitmap(2000, 1228))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                Quality(g);
                g.Clear(C(cloud));
                g.ScaleTransform(2, 2);
                Body(g);
            }

            using (var g = Graphics.FromImage(body))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, 0, 0, 1000, 614);
            }
        }

        scene.SetBounds(0, 136, 1000, 614);
        Controls.Add(scene);
        scene.Paint += DrawScene;
        scene.MouseMove += (s, e) => Hover(Hit(e.Location));
        scene.MouseLeave += delegate
        {
            Hover(-1);
        };
        scene.MouseClick += ClickPad;
        state.TextAlign = ContentAlignment.MiddleCenter;
        state.BackColor = Color.White;
        state.ForeColor = C(muted);
        state.SetBounds(0, 750, 1000, 44);
        Controls.Add(state);
        InstallStrip();
        EditorUI();
        InstallGrid();
        Page(false, true);
        if (test)
            return;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var menu = new ContextMenuStrip();
        menu.Items.Add("全台表示", null, delegate
        {
            Open();
            Page(false, true);
        });
        menu.Items.Add("個別表示", null, delegate
        {
            Open();
            Page(false);
        });
        menu.Items.Add("マクロ設定", null, delegate
        {
            Open();
            Page(true);
        });
        var p = new ToolStripMenuItem("一時停止");
        p.Click += delegate
        {
            pause.Checked = !pause.Checked;
        };
        pause.CheckedChanged += delegate
        {
            p.Checked = pause.Checked;
            message = "";
            Status();
            head.Invalidate();
        };
        menu.Items.Add(p);
        menu.Items.Add("終了", null, delegate
        {
            tray.Dispose();
            Environment.Exit(0);
        });
        tray.ContextMenuStrip = menu;
        tray.Icon = Icon;
        tray.Text = "USB Macro Pad";
        tray.DoubleClick += delegate
        {
            Open();
        };
        tray.Visible = true;
        FormClosing += (s, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
        VisibleChanged += delegate
        {
            System.Threading.Interlocked.Increment(ref epoch);
            if (Visible)
            {
                head.Invalidate();
                strip.Invalidate();
                scene.Invalidate();
                rows.Invalidate();
                if (overview)
                    LayoutGrid();
            }
        };
        pause.CheckedChanged += delegate
        {
            System.Threading.Interlocked.Increment(ref epoch);
        };
        Shown += delegate
        {
            StartReader();
        };
        FormClosed += delegate
        {
            stopping = true;
        };
        timer.Interval = 100;
        timer.Tick += Tick;
        timer.Start();
    }

#if !TEST
    [STAThread]
    static void Main()
    {
        bool first;
        using (reopen = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, "Local\\USBMacroPad.Open.v1"))
        using (var m = new System.Threading.Mutex(true, "USBMacroPadEditor", out first))
        {
            if (!first)
            {
                using (var self = System.Diagnostics.Process.GetCurrentProcess())
                {
                    foreach (var app in System.Diagnostics.Process.GetProcessesByName(self.ProcessName))
                    {
                        using (app)
                        {
                            try
                            {
                                if (app.Id != self.Id && app.SessionId == self.SessionId && String.Equals(app.MainModule.FileName, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                                    AllowSetForegroundWindow(app.Id);
                            }
                            catch (System.ComponentModel.Win32Exception)
                            {
                            }
                            catch (InvalidOperationException)
                            {
                            }
                        }
                    }
                }

                reopen.Set();
                return;
            }

            Init();
            Application.EnableVisualStyles();
            Application.Run(new Studio(false));
        }
    }
#endif
}
