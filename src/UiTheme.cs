using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UnicomPhoneClient
{
    // Shared, deliberately lightweight styling. Presentation only; never touches the WebView.
    // C# 5 only (build uses /langversion:5).
    internal static class UiTheme
    {
        private static readonly Color Surface = Color.FromArgb(248, 250, 252);
        private static readonly Color Ink = Color.FromArgb(30, 41, 59);
        private static readonly Color MutedInk = Color.FromArgb(100, 116, 139);
        private static readonly Color Accent = Color.FromArgb(8, 128, 120);
        private static readonly Color AccentHover = Color.FromArgb(6, 108, 102);
        private static readonly Color ButtonSurface = Color.FromArgb(255, 255, 255);
        private static readonly Color ButtonBorder = Color.FromArgb(203, 213, 225);
        private static readonly Color ToolbarSurface = Color.FromArgb(255, 255, 255);
        private static readonly Color ToolbarBorder = Color.FromArgb(226, 232, 240);
        private static readonly Color HoverFill = Color.FromArgb(236, 253, 250);
        private static readonly Color PressedFill = Color.FromArgb(204, 251, 241);
        private static readonly Color CheckedFill = Color.FromArgb(220, 245, 241);
        internal static readonly Color OkInk = Color.FromArgb(21, 128, 61);
        internal static readonly Color WarnInk = Color.FromArgb(180, 83, 9);
        internal static readonly Color ErrorInk = Color.FromArgb(185, 28, 28);
        internal static Color IdleInk { get { return MutedInk; } }

        // One shared GDI font instead of one per item/form.
        internal static readonly Font UiFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        private static int Scale(Control c, int px)
        {
            int dpi = 96;
            try { if (c != null && c.IsHandleCreated) dpi = c.DeviceDpi; } catch { }
            if (dpi <= 0) dpi = 96;
            return (int)Math.Round(px * dpi / 96.0);
        }

        internal static void ApplyMainWindow(Form form, ToolStrip first, ToolStrip second, StatusStrip status)
        {
            form.BackColor = Surface;
            form.ForeColor = Ink;
            form.Font = UiFont;
            ApplyToolbar(first);
            if (second != null) ApplyToolbar(second);
            if (status != null)
            {
                status.RenderMode = ToolStripRenderMode.Professional;
                status.Renderer = new FlatRenderer(true);
                status.BackColor = ToolbarSurface;
                status.ForeColor = MutedInk;
                status.Padding = new Padding(Scale(status, 8), 1, Scale(status, 8), 1);
                foreach (ToolStripItem item in status.Items) { item.ForeColor = MutedInk; item.Font = UiFont; }
            }
        }

        private static void ApplyToolbar(ToolStrip strip)
        {
            strip.RenderMode = ToolStripRenderMode.Professional;
            strip.Renderer = new FlatRenderer(false);
            strip.BackColor = ToolbarSurface;
            strip.ForeColor = Ink;
            strip.Font = UiFont;
            strip.GripStyle = ToolStripGripStyle.Hidden;
            strip.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow; // Always one row.
            strip.CanOverflow = true;
            strip.Padding = new Padding(Scale(strip, 4), 1, Scale(strip, 4), 1);
            foreach (ToolStripItem item in strip.Items)
            {
                item.ForeColor = Ink;
                item.Font = UiFont;
                item.Margin = new Padding(Scale(strip, 1), 2, Scale(strip, 1), 2);
                ToolStripButton button = item as ToolStripButton;
                if (button != null)
                {
                    button.DisplayStyle = ToolStripItemDisplayStyle.Text;
                    button.Padding = new Padding(Scale(strip, 5), 1, Scale(strip, 5), 1);
                    button.AutoToolTip = false;
                }
                ToolStripDropDownButton dropDown = item as ToolStripDropDownButton;
                if (dropDown != null)
                {
                    dropDown.Padding = new Padding(Scale(strip, 4), 1, Scale(strip, 4), 1);
                    ApplyDropDown(dropDown.DropDown);
                }
                ToolStripComboBox combo = item as ToolStripComboBox;
                if (combo != null) { combo.FlatStyle = FlatStyle.Flat; combo.BackColor = Color.White; combo.ForeColor = Ink; }
            }
        }

        private static void ApplyDropDown(ToolStripDropDown menu)
        {
            if (menu == null) return;
            menu.Renderer = new FlatRenderer(false);
            menu.Font = UiFont;
            foreach (ToolStripItem item in menu.Items)
            {
                item.Font = UiFont;
                ToolStripComboBox combo = item as ToolStripComboBox;
                if (combo != null) { combo.FlatStyle = FlatStyle.Flat; combo.BackColor = Color.White; combo.ForeColor = Ink; }
                ToolStripMenuItem sub = item as ToolStripMenuItem;
                if (sub != null && sub.HasDropDownItems) ApplyDropDown(sub.DropDown);
            }
        }

        private sealed class FlatRenderer : ToolStripProfessionalRenderer
        {
            private readonly bool topLine;
            internal FlatRenderer(bool topLine) : base(new FlatColors()) { this.topLine = topLine; RoundedEdges = false; }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBackground(e); return; }
                using (var b = new SolidBrush(ToolbarSurface)) e.Graphics.FillRectangle(b, e.AffectedBounds);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBorder(e); return; }
                int y = topLine ? 0 : e.ToolStrip.Height - 1;
                using (var p = new Pen(ToolbarBorder)) e.Graphics.DrawLine(p, 0, y, e.ToolStrip.Width, y);
            }

            private static void Chip(Graphics g, ToolStripItem item, bool isChecked)
            {
                if (!item.Enabled) return;
                Color fill;
                if (item.Pressed) fill = PressedFill;
                else if (item.Selected) fill = isChecked ? PressedFill : HoverFill;
                else if (isChecked) fill = CheckedFill;
                else return;
                var r = new Rectangle(0, 1, item.Width - 1, item.Height - 3);
                if (r.Width <= 4 || r.Height <= 4) return;
                int d = Math.Min(8, Math.Min(r.Width, r.Height));
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = new GraphicsPath())
                using (var b = new SolidBrush(fill))
                {
                    path.AddArc(r.X, r.Y, d, d, 180, 90);
                    path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                    path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                    path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    g.FillPath(b, path);
                    if (isChecked) using (var p = new Pen(Color.FromArgb(120, Accent))) g.DrawPath(p, path);
                }
                g.SmoothingMode = old;
            }

            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var button = e.Item as ToolStripButton;
                Chip(e.Graphics, e.Item, button != null && button.Checked);
            }

            protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
            {
                Chip(e.Graphics, e.Item, false);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (!(e.ToolStrip is StatusStrip))
                {
                    e.TextColor = e.Item.Enabled ? Ink : Color.FromArgb(160, 170, 184);
                    var button = e.Item as ToolStripButton;
                    if (button != null && button.Checked && button.Enabled) e.TextColor = Accent;
                }
                base.OnRenderItemText(e);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = e.Item != null && !e.Item.Enabled ? Color.FromArgb(160, 170, 184) : MutedInk;
                base.OnRenderArrow(e);
            }
        }

        private sealed class FlatColors : ProfessionalColorTable
        {
            public override Color ToolStripGradientBegin { get { return ToolbarSurface; } }
            public override Color ToolStripGradientMiddle { get { return ToolbarSurface; } }
            public override Color ToolStripGradientEnd { get { return ToolbarSurface; } }
            public override Color ToolStripBorder { get { return ToolbarBorder; } }
            public override Color ToolStripDropDownBackground { get { return ToolbarSurface; } }
            public override Color MenuBorder { get { return ToolbarBorder; } }
            public override Color MenuStripGradientBegin { get { return ToolbarSurface; } }
            public override Color MenuStripGradientEnd { get { return ToolbarSurface; } }
            public override Color StatusStripGradientBegin { get { return ToolbarSurface; } }
            public override Color StatusStripGradientEnd { get { return ToolbarSurface; } }
            public override Color ButtonSelectedBorder { get { return HoverFill; } }
            public override Color ButtonPressedBorder { get { return PressedFill; } }
            public override Color ButtonCheckedHighlightBorder { get { return CheckedFill; } }
            public override Color ButtonSelectedGradientBegin { get { return HoverFill; } }
            public override Color ButtonSelectedGradientMiddle { get { return HoverFill; } }
            public override Color ButtonSelectedGradientEnd { get { return HoverFill; } }
            public override Color ButtonPressedGradientBegin { get { return PressedFill; } }
            public override Color ButtonPressedGradientMiddle { get { return PressedFill; } }
            public override Color ButtonPressedGradientEnd { get { return PressedFill; } }
            public override Color CheckBackground { get { return CheckedFill; } }
            public override Color CheckSelectedBackground { get { return PressedFill; } }
            public override Color CheckPressedBackground { get { return Color.FromArgb(153, 246, 228); } }
            public override Color MenuItemSelected { get { return HoverFill; } }
            public override Color MenuItemSelectedGradientBegin { get { return HoverFill; } }
            public override Color MenuItemSelectedGradientEnd { get { return HoverFill; } }
            public override Color MenuItemPressedGradientBegin { get { return PressedFill; } }
            public override Color MenuItemPressedGradientEnd { get { return PressedFill; } }
            public override Color MenuItemBorder { get { return Color.FromArgb(153, 246, 228); } }
            public override Color SeparatorDark { get { return ToolbarBorder; } }
            public override Color SeparatorLight { get { return ToolbarSurface; } }
            public override Color ImageMarginGradientBegin { get { return ToolbarSurface; } }
            public override Color ImageMarginGradientMiddle { get { return ToolbarSurface; } }
            public override Color ImageMarginGradientEnd { get { return ToolbarSurface; } }
        }

        internal static void Apply(Form form, Button primary)
        {
            form.BackColor = Surface;
            form.ForeColor = Ink;
            form.Font = UiFont;
            ApplyControls(form.Controls, primary);
        }

        private static void ApplyControls(Control.ControlCollection controls, Button primary)
        {
            foreach (Control control in controls)
            {
                Label label = control as Label;
                if (label != null) label.ForeColor = label.Height > 24 ? MutedInk : Ink;
                TextBox textBox = control as TextBox;
                if (textBox != null) { textBox.BackColor = Color.White; textBox.ForeColor = Ink; textBox.BorderStyle = BorderStyle.FixedSingle; }
                NumericUpDown numeric = control as NumericUpDown;
                if (numeric != null) { numeric.BackColor = Color.White; numeric.ForeColor = Ink; numeric.BorderStyle = BorderStyle.FixedSingle; }
                Button button = control as Button;
                if (button != null)
                {
                    bool isPrimary = button == primary;
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderSize = isPrimary ? 0 : 1;
                    button.FlatAppearance.BorderColor = ButtonBorder;
                    button.FlatAppearance.MouseOverBackColor = isPrimary ? AccentHover : Color.FromArgb(241, 245, 249);
                    button.FlatAppearance.MouseDownBackColor = isPrimary ? AccentHover : Color.FromArgb(226, 232, 240);
                    button.BackColor = isPrimary ? Accent : ButtonSurface;
                    button.ForeColor = isPrimary ? Color.White : Ink;
                    button.Cursor = Cursors.Hand;
                }
                if (control.HasChildren) ApplyControls(control.Controls, primary);
            }
        }
    }

    internal enum HintKind { Info, Ok, Warn, Error }

    // Per-window status hint: colored text that fades back to the idle line. One timer per window.
    internal sealed class StatusHint : IDisposable
    {
        private readonly ToolStripStatusLabel label;
        private readonly Timer timer = new Timer();
        private string idle = "就绪";
        internal StatusHint(ToolStripStatusLabel label)
        {
            this.label = label;
            timer.Tick += delegate { timer.Stop(); label.ForeColor = UiTheme.IdleInk; label.Text = idle; };
        }
        internal void Show(string text, HintKind kind)
        {
            timer.Stop();
            label.ForeColor = kind == HintKind.Ok ? UiTheme.OkInk : kind == HintKind.Warn ? UiTheme.WarnInk : kind == HintKind.Error ? UiTheme.ErrorInk : UiTheme.IdleInk;
            label.Text = text;
            label.ToolTipText = text;
            if (kind == HintKind.Info) { idle = text; return; } // Info becomes the resting line.
            timer.Interval = kind == HintKind.Error ? 8000 : 4000;
            timer.Start();
        }
        public void Dispose() { timer.Stop(); timer.Dispose(); }
    }
}
