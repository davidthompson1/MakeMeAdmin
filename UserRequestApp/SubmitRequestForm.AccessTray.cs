// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
namespace SinclairCC.MakeMeAdmin
{
    using System;
    using System.Diagnostics;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    internal partial class SubmitRequestForm
    {
        private AccessStatus accessStatus;
        private Stopwatch statusAge = Stopwatch.StartNew();
        private bool statusRequestPending;
        private bool extensionPending;
        private int refreshTicks;
        private int statusGeneration;
        private ToolStripMenuItem remainingItem;
        private ToolStripMenuItem extendItem;
        private ContextMenuStrip accessMenu;

        private void InitializeAccessTray()
        {
            accessMenu = new ContextMenuStrip(components);
            remainingItem = new ToolStripMenuItem("Checking administrator access…") { Enabled = false };
            extendItem = new ToolStripMenuItem("Extend administrator access…");
            extendItem.Click += ExtendAccess;
            accessMenu.Items.Add(remainingItem);
            accessMenu.Items.Add(extendItem);
            accessMenu.Items.Add("Open Make Me Admin", null, (sender, args) => { Show(); ShowInTaskbar = true; Activate(); });
            accessMenu.Items.Add("Exit", null, (sender, args) => Close());
            accessMenu.Opening += (sender, args) => { RenderAccessStatus(); RefreshAccessStatus(); };
            notifyIcon.ContextMenuStrip = accessMenu;
            notifyIcon.MouseClick += (sender, args) =>
            {
                if (args.Button == MouseButtons.Left) accessMenu.Show(Cursor.Position);
            };
            notifyIconTimer = new Timer(components) { Interval = 1000 };
            notifyIconTimer.Tick += (sender, args) =>
            {
                RenderAccessStatus();
                if (++refreshTicks >= 5) { refreshTicks = 0; RefreshAccessStatus(); }
            };
            Microsoft.Win32.SystemEvents.PowerModeChanged += PowerModeChanged;
            FormClosed += (sender, args) =>
            {
                Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerModeChanged;
                notifyIconTimer.Stop();
                notifyIcon.Visible = false;
            };
        }

        private void PowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs args)
        {
            if (args.Mode == Microsoft.Win32.PowerModes.Resume && !IsDisposed && IsHandleCreated)
                BeginInvoke(new Action(() => { accessStatus = null; RenderAccessStatus(); RefreshAccessStatus(); }));
        }

        private async void RefreshAccessStatus()
        {
            if (statusRequestPending || IsDisposed) return;
            statusRequestPending = true;
            Stopwatch sampleAge = Stopwatch.StartNew();
            int generation = statusGeneration;
            try
            {
                AccessStatus status = await Task.Run(() => AdminServiceClient.Local(channel => channel.GetAccessStatus()));
                if (!IsDisposed && !extensionPending && generation == statusGeneration) ApplyAccessStatus(status, sampleAge);
            }
            catch (Exception)
            {
                if (!IsDisposed && !extensionPending && generation == statusGeneration) { accessStatus = null; RenderAccessStatus(); }
            }
            finally { statusRequestPending = false; }
        }

        private void ApplyAccessStatus(AccessStatus status, Stopwatch sampleAge)
        {
            bool previouslyActive = accessStatus != null && accessStatus.HasAccess;
            accessStatus = status;
            statusAge = sampleAge;
            RenderAccessStatus();
            if (previouslyActive && !status.HasAccess)
            {
                userIsAdmin = false;
                notifyIcon.Visible = true;
                notifyIcon.ShowBalloonTip(5000, Properties.Resources.ApplicationName,
                    "Your temporary administrator access has ended.", ToolTipIcon.Info);
                if (!buttonStateWorker.IsBusy) buttonStateWorker.RunWorkerAsync();
            }
        }

        private void RenderAccessStatus()
        {
            bool fresh = accessStatus != null && statusAge.Elapsed < TimeSpan.FromSeconds(15);
            string text;
            string countdown = "--:--:--";
            string caption;
            if (!fresh)
            {
                caption = "Service status unavailable";
                text = "Make Me Admin: service status unavailable";
            }
            else if (!accessStatus.HasAccess)
            {
                caption = "No temporary administrator access";
                countdown = "00:00:00";
                text = "Make Me Admin: no temporary access";
            }
            else if (!accessStatus.ExpiresUtc.HasValue)
            {
                caption = "Access managed by administrator";
                text = "Make Me Admin: access managed by administrator";
            }
            else
            {
                countdown = AccessPolicy.RemainingText(accessStatus.ExpiresUtc.Value, accessStatus.ServerUtc, statusAge.Elapsed);
                caption = countdown == "00:00:00" ? "Expiry pending service removal" : "Administrator access remaining";
                text = countdown == "00:00:00" ? "Make Me Admin: expiry pending service removal" : "Admin access remaining: " + countdown;
            }
            countdownDisplay.Caption = caption;
            countdownDisplay.Text = countdown;
            // NotifyIcon.Text supports 63 characters on the targeted WinForms framework.
            notifyIcon.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            remainingItem.Text = text;
            extendItem.Enabled = fresh && accessStatus.HasAccess && accessStatus.CanExtend &&
                accessStatus.ExpiresUtc.HasValue && accessStatus.ExpiresUtc.Value > accessStatus.ServerUtc + statusAge.Elapsed && !extensionPending;
            if (fresh && accessStatus.HasAccess) notifyIcon.Visible = true;
        }

        private async void ExtendAccess(object sender, EventArgs args)
        {
            if (extensionPending || !extendItem.Enabled || accessStatus == null || !accessStatus.ExpiresUtc.HasValue) return;
            extensionPending = true;
            statusGeneration++;
            DateTime expectedExpiry = accessStatus.ExpiresUtc.Value;
            RenderAccessStatus();
            try
            {
                if (!AuthenticationSuccessful) return;
                string reason;
                using (RequestReasonDialog dialog = new RequestReasonDialog())
                {
                    dialog.Text = "Reason for extending administrator access";
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    reason = dialog.Reason;
                }
                Stopwatch sampleAge = Stopwatch.StartNew();
                AccessRequestResult result = await Task.Run(() => AdminServiceClient.Local(channel => channel.ExtendAdminAccess(reason, expectedExpiry)));
                if (IsDisposed) return;
                if (result.Status != null) ApplyAccessStatus(result.Status, sampleAge);
                MessageBox.Show(this, result.Message, Properties.Resources.ApplicationName, MessageBoxButtons.OK,
                    result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
                if (!IsDisposed)
                {
                    accessStatus = null;
                    MessageBox.Show(this, "The service response was unavailable. Refresh status before retrying.",
                        Properties.Resources.ApplicationName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            finally
            {
                extensionPending = false;
                if (!IsDisposed) { RenderAccessStatus(); RefreshAccessStatus(); }
            }
        }
    }
}
