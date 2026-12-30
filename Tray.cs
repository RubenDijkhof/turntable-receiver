using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

// The icon next to the clock and its menu.
class Tray : IDisposable
{
    static readonly Color Back = Color.FromArgb(0x24, 0x1F, 0x2B), Hover = Color.FromArgb(0x3A, 0x33, 0x44), Text = Color.FromArgb(0xF4, 0xEF, 0xEA);

    readonly NotifyIcon icon;
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly ToolStripMenuItem state, action, mute;

    public Tray(Stream iconFile, Action open, Action main, Action toggleMute, Action exit)
    {
        menu.Renderer = new DarkRenderer();
        menu.BackColor = Back;
        menu.ForeColor = Text;
        menu.ShowImageMargin = false;
        menu.Font = new Font("Segoe UI", 9.75f);
        state = Add("Turntable Receiver", open);
        state.Font = new Font(menu.Font, FontStyle.Bold);
        menu.Items.Add(new ToolStripSeparator());
        Add("Open", open);
        action = Add("Connect", main);
        mute = Add("Mute", toggleMute);
        menu.Items.Add(new ToolStripSeparator());
        Add("Exit", exit);

        icon = new NotifyIcon { Icon = new Icon(iconFile, SystemInformation.SmallIconSize), Text = "Turntable Receiver", ContextMenuStrip = menu, Visible = open != null };
        icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) open(); };
        icon.BalloonTipClicked += delegate { open(); };
    }

    ToolStripMenuItem Add(string text, Action run)
    {
        var item = new ToolStripMenuItem(text) { Padding = new Padding(6, 5, 6, 5), ForeColor = Text };
        item.Click += delegate { run(); };
        menu.Items.Add(item);
        return item;
    }

    public void Show(string status, string button, bool enabled)
    {
        icon.Text = "Turntable Receiver - " + status;
        state.Text = status;
        action.Text = button;
        action.Enabled = enabled;
    }

    public void ShowMute(bool available, bool muted)
    {
        mute.Enabled = available;
        mute.Text = muted ? "Unmute" : "Mute";
    }

    public void Tell(string title, string text) { icon.ShowBalloonTip(5000, title, text, ToolTipIcon.None); }

    public void SavePicture(string file)
    {
        menu.CreateControl();
        menu.PerformLayout();
        menu.Size = menu.PreferredSize;
        using (var b = new Bitmap(menu.Width, menu.Height)) { menu.DrawToBitmap(b, new Rectangle(Point.Empty, menu.Size)); b.Save(file); }
    }

    // Hide the icon first, or Windows leaves it behind until the mouse passes over it.
    public void Dispose() { icon.Visible = false; icon.Dispose(); menu.Dispose(); }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Text : Color.FromArgb(0x7A, 0x70, 0x82);
            base.OnRenderItemText(e);
        }
    }

    class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Back; } }
        public override Color MenuBorder { get { return Hover; } }
        public override Color MenuItemBorder { get { return Hover; } }
        public override Color MenuItemSelected { get { return Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
        public override Color SeparatorDark { get { return Hover; } }
        public override Color SeparatorLight { get { return Back; } }
    }
}
