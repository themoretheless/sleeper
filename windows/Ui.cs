using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Sleeper
{
    internal static class Ui
    {
        public static readonly Color Background = Color.FromArgb(24, 24, 27);
        public static readonly Color Surface = Color.FromArgb(34, 34, 39);
        public static readonly Color SurfaceAlt = Color.FromArgb(47, 47, 55);
        public static readonly Color TextColor = Color.FromArgb(234, 234, 240);
        public static readonly Color Muted = Color.FromArgb(165, 165, 175);
        public static readonly Color Accent = Color.FromArgb(122, 162, 247);
        public static readonly Color BorderColor = Color.FromArgb(62, 62, 72);

        public static void ShowOutput(string title, string text)
        {
            try
            {
                using (var form = new OutputForm(title, text))
                {
                    form.ShowDialog();
                }
            }
            catch (Exception ex)
            {
                Log.Error("showing output form failed", ex);
                ShowError(title, ex.Message);
            }
        }

        public static void ShowError(string title, string message)
        {
            try
            {
                MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                Log.Error("MessageBox failed", ex);
            }
        }

        public static void ShowInfo(string title, string message)
        {
            try
            {
                MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log.Error("MessageBox failed", ex);
            }
        }

        public static void SetDarkTitleBar(IntPtr handle)
        {
            try
            {
                int enabled = 1;
                if (NativeMethods.DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
                {
                    NativeMethods.DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
                }
            }
            catch
            {
                // Dark title bars are a cosmetic best effort.
            }
        }

        public static Icon CreateTrayIcon(bool quiet)
        {
            using (var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.Clear(Color.Transparent);
                    using (GraphicsPath path = RoundedRect(new RectangleF(1.5f, 1.5f, 29f, 29f), 8f))
                    using (var fill = new SolidBrush(Color.FromArgb(30, 30, 34)))
                    using (var border = new Pen(quiet ? Accent : BorderColor, 1.6f))
                    {
                        graphics.FillPath(fill, path);
                        graphics.DrawPath(border, path);
                    }

                    if (quiet)
                    {
                        using (var brush = new SolidBrush(Accent))
                        {
                            graphics.FillEllipse(brush, 8f, 6f, 17f, 20f);
                        }

                        using (var cutout = new SolidBrush(Color.FromArgb(30, 30, 34)))
                        {
                            graphics.FillEllipse(cutout, 14f, 4f, 15f, 21f);
                        }
                    }
                    else
                    {
                        using (var pen = new Pen(Accent, 1.8f))
                        {
                            graphics.DrawEllipse(pen, 9f, 7f, 14f, 18f);
                        }

                        using (var brush = new SolidBrush(Accent))
                        {
                            graphics.FillEllipse(brush, 20f, 20f, 4f, 4f);
                        }
                    }
                }

                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon source = Icon.FromHandle(handle))
                    {
                        return (Icon)source.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(handle);
                }
            }
        }

        private static GraphicsPath RoundedRect(RectangleF rectangle, float radius)
        {
            var path = new GraphicsPath();
            float diameter = radius * 2f;
            path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180f, 90f);
            path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270f, 90f);
            path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0f, 90f);
            path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        private sealed class OutputForm : Form
        {
            public OutputForm(string title, string text)
            {
                Text = title;
                BackColor = Background;
                ForeColor = TextColor;
                StartPosition = FormStartPosition.CenterScreen;
                Size = new Size(800, 580);
                MinimumSize = new Size(560, 380);
                ShowIcon = false;
                ShowInTaskbar = false;
                MinimizeBox = false;
                MaximizeBox = false;
                FormBorderStyle = FormBorderStyle.Sizable;
                AutoScaleMode = AutoScaleMode.Dpi;
                Font = new Font("Segoe UI", 9f);
                KeyPreview = true;

                var body = new Panel
                {
                    Dock = DockStyle.Fill,
                    BackColor = Background,
                    Padding = new Padding(12, 12, 12, 0)
                };

                var textBox = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    WordWrap = false,
                    ScrollBars = ScrollBars.Both,
                    Dock = DockStyle.Fill,
                    BackColor = Color.FromArgb(18, 18, 21),
                    ForeColor = TextColor,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Consolas", 9.5f),
                    Text = text ?? string.Empty,
                    ShortcutsEnabled = true
                };

                var footer = new Panel
                {
                    Dock = DockStyle.Bottom,
                    Height = 54,
                    BackColor = Background,
                    Padding = new Padding(12, 10, 12, 10)
                };

                var close = new Button
                {
                    Text = "Закрыть",
                    DialogResult = DialogResult.Cancel,
                    Dock = DockStyle.Right,
                    Width = 120,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Surface,
                    ForeColor = TextColor,
                    UseVisualStyleBackColor = false
                };
                close.FlatAppearance.BorderColor = BorderColor;
                close.FlatAppearance.MouseOverBackColor = SurfaceAlt;

                footer.Controls.Add(close);
                body.Controls.Add(textBox);
                Controls.Add(body);
                Controls.Add(footer);
                CancelButton = close;

                Shown += delegate
                {
                    SetDarkTitleBar(Handle);
                    textBox.SelectionStart = 0;
                    textBox.SelectionLength = 0;
                    textBox.Focus();
                };
            }
        }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground
        {
            get { return Ui.Surface; }
        }

        public override Color ImageMarginGradientBegin
        {
            get { return Ui.Surface; }
        }

        public override Color ImageMarginGradientMiddle
        {
            get { return Ui.Surface; }
        }

        public override Color ImageMarginGradientEnd
        {
            get { return Ui.Surface; }
        }

        public override Color MenuBorder
        {
            get { return Ui.BorderColor; }
        }

        public override Color MenuItemBorder
        {
            get { return Ui.SurfaceAlt; }
        }

        public override Color MenuItemSelected
        {
            get { return Ui.SurfaceAlt; }
        }

        public override Color MenuItemSelectedGradientBegin
        {
            get { return Ui.SurfaceAlt; }
        }

        public override Color MenuItemSelectedGradientEnd
        {
            get { return Ui.SurfaceAlt; }
        }

        public override Color SeparatorDark
        {
            get { return Ui.BorderColor; }
        }

        public override Color SeparatorLight
        {
            get { return Ui.Surface; }
        }

        public override Color CheckBackground
        {
            get { return Ui.SurfaceAlt; }
        }

        public override Color CheckSelectedBackground
        {
            get { return Ui.Accent; }
        }

        public override Color CheckPressedBackground
        {
            get { return Ui.Accent; }
        }

        public override Color ToolStripBorder
        {
            get { return Ui.BorderColor; }
        }
    }

    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Ui.TextColor;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Rectangle bounds = e.Item.Bounds;
            int y = bounds.Top + bounds.Height / 2;
            using (var pen = new Pen(Ui.BorderColor))
            {
                e.Graphics.DrawLine(pen, bounds.Left + 8, y, bounds.Right - 8, y);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(Ui.BorderColor))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }
        }
    }
}
