// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.ServiceModel;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;
using SinclairCC.MakeMeAdmin;

public static class WindowsTests
{
    private static int assertions;
    private static void Check(bool success, string name)
    {
        assertions++;
        if (!success) throw new Exception("FAIL: " + name);
    }

    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        AdminGroupManipulator service = new AdminGroupManipulator();
        foreach (Action request in new Action[] { () => service.RequestAdminAccess("test"),
            () => service.ExtendAdminAccess("test", DateTime.UtcNow), () => service.AddUserToAdministratorsGroup() })
        {
            bool denied = false;
            try { request(); } catch (FaultException) { denied = true; }
            Check(denied, "service refuses calls without authenticated WCF context");
        }
        Check(!service.GetAccessStatus().HasAccess, "unauthenticated status reveals no session");
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            string[] self = { identity.User.Value };
            Check(service.UserIsAuthorized(identity, null, null), "upstream null allow list semantics");
            Check(!service.UserIsAuthorized(identity, new string[0], null), "empty allow list denies");
            Check(service.UserIsAuthorized(identity, self, null), "explicitly allowed caller");
            Check(!service.UserIsAuthorized(identity, self, self), "deny wins over allow");
            Check(!service.UserIsAuthorized(null, null, null), "missing identity denies");

            EncryptedSettings original = new EncryptedSettings();
            User user = new User(identity, DateTime.UtcNow.AddMinutes(10), null) { RenewalsUsed = 1 };
            original.AddedUsers.Add(user);
            string xml;
            using (StringWriter writer = new StringWriter()) { EncryptedSettings.Serializer.Serialize(writer, original); xml = writer.ToString(); }
            EncryptedSettings restored;
            using (StringReader reader = new StringReader(xml)) restored = (EncryptedSettings)EncryptedSettings.Serializer.Deserialize(reader);
            Check(restored.AddedUsers[identity.User].SessionStartedUtc == user.SessionStartedUtc, "restart preserves original session start");
            Check(restored.AddedUsers[identity.User].ExpirationTime == user.ExpirationTime && restored.AddedUsers[identity.User].RenewalsUsed == 1,
                "restart preserves revised expiry and renewal usage");
            Check(!xml.Contains("reason"), "reasons are not copied into persisted session state");
            restored.AddedUsers[identity.User].ExpirationTime = DateTime.UtcNow.AddSeconds(-1);
            Check(restored.GetExpiredUsers().Length == 1, "service recognizes a UTC expiry");
            restored.AddedUsers[identity.User].ExpirationTime = DateTime.Now.AddSeconds(-1);
            Check(restored.GetExpiredUsers().Length == 1, "service recognizes a legacy local expiry");
            restored.AddedUsers[identity.User].ExpirationTime = DateTime.UtcNow.AddMinutes(10);
            Check(restored.GetExpiredUsers().Length == 0, "service retains a future UTC session");
            XDocument legacy = XDocument.Parse(xml);
            legacy.Descendants("sessionStartedUtc").Remove();
            using (StringReader reader = new StringReader(legacy.ToString())) restored = (EncryptedSettings)EncryptedSettings.Serializer.Deserialize(reader);
            Check(!restored.AddedUsers[identity.User].SessionStartedUtc.HasValue, "legacy session does not get a fabricated start");
        }

        using (RequestReasonDialog dialog = new RequestReasonDialog())
        {
            FieldInfo reasonField = typeof(RequestReasonDialog).GetField("reasonTextBox", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo buttonField = typeof(RequestReasonDialog).GetField("okButton", BindingFlags.NonPublic | BindingFlags.Instance);
            TextBox text = (TextBox)reasonField.GetValue(dialog);
            Button ok = (Button)buttonField.GetValue(dialog);
            text.Text = " ";
            Check(!ok.Enabled, "local UI rejects whitespace");
            text.Text = "Install approved software";
            Check(ok.Enabled && dialog.Reason == "Install approved software", "local UI accepts written reason");
            Check(text.MaxLength == AccessPolicy.ReasonLimit(Settings.MaximumReasonLength), "local UI enforces configured length");
            Check(((Button)dialog.CancelButton).DialogResult == DialogResult.Cancel, "cancel has no submission result");
        }

        TestCountdownWindow();

        // Exercise the real transport contract without touching membership, services, registry or event sources.
        string address = "net.pipe://localhost/MakeMeAdmin-Tests-" + Guid.NewGuid().ToString("N");
        using (ServiceHost host = new ServiceHost(typeof(ContractProbe), new Uri(address)))
        {
            host.AddServiceEndpoint(typeof(IAdminGroup), new NetNamedPipeBinding(NetNamedPipeSecurityMode.Transport), address);
            host.Open();
            ChannelFactory<IAdminGroup> factory = new ChannelFactory<IAdminGroup>(new NetNamedPipeBinding(NetNamedPipeSecurityMode.Transport), address);
            IAdminGroup channel = factory.CreateChannel();
            try
            {
                AccessRequestResult grant = channel.RequestAdminAccess("Approved tool");
                Check(grant.Success && grant.Message == WindowsIdentity.GetCurrent().User.Value, "WCF authenticates caller and carries reason");
                Check(grant.Status.ExpiresUtc.Value.Kind == DateTimeKind.Utc, "WCF carries UTC expiry");
                AccessRequestResult extension = channel.ExtendAdminAccess("More time", grant.Status.ExpiresUtc.Value);
                Check(extension.Success && extension.Status.ExpiresUtc > grant.Status.ExpiresUtc, "WCF roundtrip returns revised expiry");
                Check(!channel.ExtendAdminAccess("More time", grant.Status.ExpiresUtc.Value).Success, "wire duplicate expiry is refused");
                Check(!channel.RequestAdminAccess("  ").Success, "wire validation refuses empty reason");
                ((IClientChannel)channel).Close();
                factory.Close();
            }
            catch { ((IClientChannel)channel).Abort(); factory.Abort(); throw; }
            host.Close();
        }
        Check(typeof(IAdminGroup).GetMethod("RequestAdminAccess").GetParameters().Length == 1, "grant contract accepts no identity or duration");
        Check(typeof(IAdminGroup).GetMethod("ExtendAdminAccess").GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(string), typeof(DateTime) }),
            "extension contract accepts only reason and concurrency token");
        Console.WriteLine("PASS: " + assertions + " Windows assertions (no machine privileges changed).");
        return 0;
    }

    private static T FormField<T>(Form form, string name)
    {
        return (T)form.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
    }

    private static void RenderCountdown(Form form, AccessStatus status)
    {
        form.GetType().GetField("accessStatus", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(form, status);
        // A stopped stopwatch makes the service snapshot deterministic without waiting in tests.
        form.GetType().GetField("statusAge", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(form, new Stopwatch());
        form.GetType().GetMethod("RenderAccessStatus", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form, null);
    }

    private static void TestCountdownWindow()
    {
        Type formType = typeof(RequestReasonDialog).Assembly.GetType("SinclairCC.MakeMeAdmin.SubmitRequestForm", true);
        CultureInfo previousCulture = Thread.CurrentThread.CurrentUICulture;
        try
        {
            foreach (string culture in new[] { "en-US", "da", "de", "fr" })
            {
                Thread.CurrentThread.CurrentUICulture = new CultureInfo(culture);
                using (Form form = (Form)Activator.CreateInstance(formType, true))
                {
                    form.CreateGraphics().Dispose();
                    form.PerformLayout();
                    Control grant = FormField<Control>(form, "addMeButton");
                    Control remove = FormField<Control>(form, "removeMeButton");
                    Control countdown = FormField<Control>(form, "countdownDisplay");
                    Control statusBar = FormField<Control>(form, "statusStrip1");
                    Check(countdown.Size == grant.Size && countdown.Size == remove.Size && countdown.Left == remove.Left,
                        culture + ": countdown matches both action button dimensions and alignment");
                    Check(countdown.Top - remove.Bottom == remove.Top - grant.Bottom && countdown.Bottom < statusBar.Top,
                        culture + ": third row preserves spacing without overlapping the status bar");
                    Check(!countdown.TabStop && countdown.AccessibleRole == AccessibleRole.StaticText,
                        culture + ": countdown is accessible read-only status, not another action");

                    DateTime serviceTime = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
                    AccessStatus status = new AccessStatus { HasAccess = true, ServerUtc = serviceTime,
                        ExpiresUtc = serviceTime.AddMinutes(9).AddSeconds(59), CanExtend = true };
                    RenderCountdown(form, status);
                    Check(countdown.Text == "00:09:59" && FormField<NotifyIcon>(form, "notifyIcon").Text.EndsWith(countdown.Text),
                        culture + ": main window and tray use the same service countdown");
                    if (culture == "en-US")
                    {
                        Directory.CreateDirectory("artifacts");
                        using (Bitmap screenshot = new Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(screenshot, new Rectangle(Point.Empty, form.Size));
                            screenshot.Save("artifacts/main-ui-countdown.png", ImageFormat.Png);
                        }
                    }
                    status.ExpiresUtc = serviceTime.AddMinutes(14).AddSeconds(59);
                    RenderCountdown(form, status);
                    Check(countdown.Text == "00:14:59", culture + ": revised service expiry updates main countdown");
                    status.ExpiresUtc = serviceTime.AddSeconds(-1);
                    RenderCountdown(form, status);
                    Check(countdown.Text == "00:00:00" && countdown.AccessibleName.Contains("pending service removal"),
                        culture + ": expired snapshot waits for authoritative service removal");
                    status.HasAccess = false;
                    RenderCountdown(form, status);
                    Check(countdown.Text == "00:00:00" && countdown.AccessibleName.Contains("No temporary"),
                        culture + ": revoked access clears the countdown");
                    status.HasAccess = true;
                    status.ExpiresUtc = null;
                    RenderCountdown(form, status);
                    Check(countdown.Text == "--:--:--" && countdown.AccessibleName.Contains("managed by administrator"),
                        culture + ": automatic access has no invented expiry");
                    RenderCountdown(form, null);
                    Check(countdown.Text == "--:--:--" && countdown.AccessibleName.Contains("unavailable"),
                        culture + ": unreachable service never shows a stale countdown");
                }
            }
        }
        finally { Thread.CurrentThread.CurrentUICulture = previousCulture; }
    }
}

[ServiceBehavior(InstanceContextMode = InstanceContextMode.Single, UseSynchronizationContext = false)]
public sealed class ContractProbe : IAdminGroup
{
    private DateTime expiry = DateTime.UtcNow.AddMinutes(10);
    public AccessRequestResult RequestAdminAccess(string reason)
    {
        string normalized;
        return new AccessRequestResult { Success = AccessPolicy.TryNormalizeReason(reason, 333, out normalized),
            Message = ServiceSecurityContext.Current.WindowsIdentity.User.Value, Status = GetAccessStatus() };
    }
    public AccessRequestResult ExtendAdminAccess(string reason, DateTime expectedExpiryUtc)
    {
        string normalized;
        bool success = expiry == expectedExpiryUtc && AccessPolicy.TryNormalizeReason(reason, 333, out normalized);
        if (success) expiry = expiry.AddMinutes(5);
        return new AccessRequestResult { Success = success, Status = GetAccessStatus() };
    }
    public AccessStatus GetAccessStatus() { return new AccessStatus { HasAccess = true, ServerUtc = DateTime.UtcNow, ExpiresUtc = expiry, CanExtend = true }; }
    public void AddUserToAdministratorsGroup() { throw new FaultException("Reason required"); }
    public void RemoveUserFromAdministratorsGroup(RemovalReason reason) { }
    public bool UserIsInList() { return true; }
    public bool UserSessionIsInList(int sessionID) { return false; }
    public bool UserIsAuthorized(WindowsIdentity identity, string[] allowed, string[] denied) { return false; }
}
