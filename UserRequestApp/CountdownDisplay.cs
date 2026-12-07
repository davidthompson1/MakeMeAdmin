// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
namespace SinclairCC.MakeMeAdmin
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;
    using System.Windows.Forms.VisualStyles;

    /// <summary>A read-only status panel using the same themed outline as the action buttons.</summary>
    internal sealed class CountdownDisplay : Control
    {
        private string caption = "Checking administrator access…";

        public CountdownDisplay()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            Text = "--:--:--";
        }

        public string Caption
        {
            get { return caption; }
            set
            {
                if (caption == value) return;
                caption = value;
                UpdateAccessibleName();
                Invalidate();
            }
        }

        protected override void OnTextChanged(EventArgs args)
        {
            base.OnTextChanged(args);
            UpdateAccessibleName();
            Invalidate();
        }

        private void UpdateAccessibleName()
        {
            AccessibleName = Caption + ": " + Text;
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            ButtonRenderer.DrawButton(args.Graphics, ClientRectangle, PushButtonState.Normal);
            // Scale the countdown with the form font, including high-DPI font scaling.
            using (Font timeFont = new Font(Font.FontFamily, Font.Size * 1.5f, FontStyle.Bold, Font.Unit))
            {
                int captionHeight = TextRenderer.MeasureText(args.Graphics, Caption, Font).Height;
                int timeHeight = TextRenderer.MeasureText(args.Graphics, Text, timeFont).Height;
                int top = Math.Max(0, (Height - captionHeight - timeHeight) / 2);
                TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(args.Graphics, Caption, Font,
                    new Rectangle(4, top, Math.Max(0, Width - 8), captionHeight), SystemColors.ControlText, flags);
                TextRenderer.DrawText(args.Graphics, Text, timeFont,
                    new Rectangle(4, top + captionHeight, Math.Max(0, Width - 8), timeHeight), SystemColors.ControlText, flags);
            }
        }
    }
}
