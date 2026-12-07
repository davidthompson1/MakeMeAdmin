// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
namespace SinclairCC.MakeMeAdmin
{
    using System.Drawing;
    using System.Windows.Forms;

    internal sealed class RemoteRequestReasonDialog : Form
    {
        private readonly TextBox reasonBox;
        public string Reason { get { return reasonBox.Text.Trim(); } }

        public RemoteRequestReasonDialog()
        {
            Text = "Reason for remote administrator access";
            Icon = Properties.Resources.SecurityLock;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(440, 220);
            MinimizeBox = MaximizeBox = false;
            Controls.Add(new Label { Text = "Describe the work. Do not include passwords or secrets.\r\nThe target computer validates its own reason policy.",
                Location = new Point(12, 12), Size = new Size(416, 40) });
            reasonBox = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical,
                MaxLength = AccessPolicy.ReasonLimit(Settings.MaximumReasonLength), Location = new Point(12, 56), Size = new Size(416, 112) };
            Button ok = new Button { Text = "Request", DialogResult = DialogResult.OK, Enabled = false, Location = new Point(266, 182) };
            Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(350, 182) };
            reasonBox.TextChanged += (sender, args) => { string normalized; ok.Enabled = AccessPolicy.TryNormalizeReason(Reason, Settings.MaximumReasonLength, out normalized); };
            FormClosing += (sender, args) => { string normalized; if (DialogResult == DialogResult.OK && !AccessPolicy.TryNormalizeReason(Reason, Settings.MaximumReasonLength, out normalized)) args.Cancel = true; };
            Controls.AddRange(new Control[] { reasonBox, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }
}
