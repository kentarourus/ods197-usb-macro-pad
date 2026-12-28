using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

partial class Studio
{
    void Shot(string name)
    {
        Refresh();
        using (var bmp = new Bitmap(Width, Height))
        {
            DrawToBitmap(bmp, ClientRectangleWithFrame());
            bmp.Save(name + ".png");
        }
    }

    Rectangle ClientRectangleWithFrame()
    {
        return new Rectangle(0, 0, Width, Height);
    }

    [STAThread]
    static void Main()
    {
        Init();
        Application.EnableVisualStyles();
        var f = new Studio(true);
        f.Opacity = 0;
        f.Show();
        f.Poll(true);
        Console.WriteLine("Physical pads: " + f.Connected);
        f.Shot("build/test/idle");
        f.Page(false);
        for (int i = 0; i < 16; i++)
        {
            if (f.Hit(new Point(f.cx[i], f.cy[i])) != i)
                throw new Exception("hit " + i);
        }

        f.UpdateMask(f.Current, 2 | 4096 | 16384);
        f.Shot("build/test/held");
        f.UpdateMask(f.Current, 0);
        f.ClickPad(null, new MouseEventArgs(MouseButtons.Left, 1, 804, 256, 0));
        if (f.rows.SelectedIndex != 1 || f.prev != 0 || f.last != 1)
            throw new Exception();
        f.Shot("build/test/edit");
        f.tray.ContextMenuStrip = new ContextMenuStrip();
        f.Page(false);
        foreach (Unit u in f.units)
        {
            u.device = -1;
            u.sample = -1;
            u.mask = -1;
            u.last = -1;
        }

        var mock = new Dictionary<int, int>
        {
            {
                0,
                0
            },
            {
                3,
                0
            },
            {
                6,
                0
            },
            {
                11,
                0
            },
            {
                14,
                0
            }
        };
        f.match = (n) => mock.ContainsKey(n);
        f.read = (n) => mock.ContainsKey(n) ? mock[n] : -1;
        f.Poll(true);
        if (f.Connected != 4 || f.units[3].device != 11)
            throw new Exception("Enumeration");
        mock.Remove(14);
        for (int n = 0; n < 4; n++)
        {
            f.Choose(n);
            f.defs[1] = (65 + n).ToString();
            if (f.StripIndex(new Point(100 + 237 * n, 23)) != n)
                throw new Exception("selection");
            mock[f.Current.device] = 2;
        }

        f.Poll(false);
        f.Page(false, true);
        f.Shot("build/test/four");
        for (int n = 0; n < 4; n++)
        {
            f.SelectTile(n, new Point(240, 260));
            if (f.chosen != n || f.overview || f.editing)
                throw new Exception("detail");
            f.Page(false, true);
            f.SelectTile(n, new Point(361, 150));
            if (f.chosen != n || !f.editing || f.rows.SelectedIndex != 1)
                throw new Exception("grid editor");
            f.Page(false, true);
        }

        Console.WriteLine("4 grid cards, details and shortcuts OK");
        if (f.events.Count != 0 || f.units.Any(u => u.mask != 2))
            throw new Exception("preview");
        f.Hide();
        f.Poll(false);
        foreach (var n in mock.Keys.ToArray())
            mock[n] = 0;
        f.Poll(false);
        foreach (var n in mock.Keys.ToArray())
            mock[n] = 2;
        f.Poll(false);
        f.Poll(false);
        if (string.Join("|", f.events) != "0:1:65|1:1:66|2:1:67|3:1:68")
            throw new Exception("bindings");
        mock.Remove(3);
        f.Poll(true);
        if (f.Connected != 3 || f.units[2].device != 6 || f.units[3].device != 11)
            throw new Exception("detach");
        mock[3] = 2;
        f.Poll(true);
        if (f.Connected != 4 || f.events.Count != 4)
            throw new Exception("reconnect");
        mock[3] = 0;
        f.Poll(false);
        mock[3] = 2;
        f.Poll(false);
        if (f.events.Last() != "1:1:66" || f.events.Count != 5)
            throw new Exception("reconnect action");
        f.pause.Checked = true;
        mock[6] = 0;
        f.Poll(false);
        mock[6] = 2;
        f.Poll(false);
        if (f.events.Count != 5)
            throw new Exception("pause");
        var check = new Studio(true);
        check.LoadSlots();
        if (!check.units.Select(t => t.device).SequenceEqual(new int[] { 0, 3, 6, 11 }))
            throw new Exception("remember devices");
        check.Dispose();
        Console.WriteLine("4 simultaneous, fifth ignored, pause, detach, reconnect, identical buttons and isolated actions OK");
        var preview = new Studio(true);
        preview.Opacity = 0;
        preview.Show();
        int[] sequence =
        {
            2,
            0,
            3,
            1
        };
        for (int padCount = 0; padCount <= 4; padCount++)
        {
            if (padCount > 0)
                preview.UpdateMask(preview.units[sequence[padCount - 1]], 2);
            preview.Refresh();
            if (preview.tiles.Count(t => t.Visible) != padCount || preview.empty.Visible != (padCount == 0))
                throw new Exception("tile count");
            if (padCount > 0)
            {
                for (int k = 0; k < 16; k++)
                {
                    if (preview.cy[k] >= 450)
                        continue;
                    var pt = new Point(origin[padCount].X + (int)Math.Round(preview.cx[k] * zoom[padCount]), origin[padCount].Y + (int)Math.Round(preview.cy[k] * zoom[padCount]));
                    if (preview.GridHit(pt) != k)
                        throw new Exception("hit at " + padCount + " index " + k);
                }
            }

            preview.Shot("build/test/adaptive" + padCount);
        }

        preview.Hide();
        foreach (int n in sequence)
            preview.UpdateMask(preview.units[n], -1);
        preview.UpdateMask(preview.units[1], 0);
        preview.UpdateMask(preview.units[3], 0);
        preview.Show();
        preview.Refresh();
        if (preview.tiles.Count(t => t.Visible) != 2 || !preview.tiles[3].Visible || preview.tiles[3].Top != 424)
            throw new Exception("hotplug");
        preview.SelectTile(3, new Point(528, 180));
        if (!preview.editing || preview.chosen != 3 || preview.rows.SelectedIndex != 1)
            throw new Exception("hotplug click");
        preview.Close();
        Console.WriteLine("Adaptive 0-4, hit targets and hotplug OK");
        var stress = new Studio(true);
        stress.Opacity = 0;
        stress.Show();
        stress.tray.ContextMenuStrip = new ContextMenuStrip();
        stress.units[0].device = 0;
        stress.units[1].device = 1;
        int slow = 0;
        int pressed = 0;
        stress.match = id => id < 2;
        stress.read = id =>
        {
            if (id == 1 && System.Threading.Interlocked.Exchange(ref slow, 1) == 0)
                System.Threading.Thread.Sleep(800);
            return id == 1 ? System.Threading.Volatile.Read(ref pressed) : 0;
        };
        stress.StartReader();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int count = 0;
        while (watch.ElapsedMilliseconds < 2500)
        {
            Application.DoEvents();
            if (stress.Connected == 2)
                break;
            if (slow > 0 && stress.Connected == 1)
            {
                count++;
                if (count % 10 == 0)
                    stress.Choose((count / 10) % 2);
            }

            System.Threading.Thread.Sleep(8);
        }

        Console.WriteLine("UI cycles while pad 2 blocked for 800ms = " + count + " connected=" + stress.Connected);
        if (count < 5 || stress.Connected != 2)
            throw new Exception("blocked UI");
        stress.Hide();
        System.Threading.Interlocked.Exchange(ref pressed, 2);
        watch.Restart();
        while (watch.ElapsedMilliseconds < 1200 && stress.events.Count == 0)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(6);
        }

        if (stress.events.Count != 1 || !stress.events[0].StartsWith("1:1:"))
            throw new Exception("async input");
        stress.stopping = true;
        stress.Close();
        Console.WriteLine("Worker test OK");
        f.Close();
        Console.WriteLine("UI OK");
    }
}
