// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
namespace SinclairCC.MakeMeAdmin
{
    using System;
    using System.Diagnostics;
    using System.Linq;
    using System.Security.Principal;
    using System.ServiceModel;
    using System.ServiceModel.Channels;

    public partial class AdminGroupManipulator
    {
        private static WindowsIdentity Caller
        {
            get
            {
                WindowsIdentity identity = ServiceSecurityContext.Current == null ? null : ServiceSecurityContext.Current.WindowsIdentity;
                return identity != null && identity.IsAuthenticated && !identity.IsAnonymous && identity.User != null ? identity : null;
            }
        }

        private static string RemoteAddress
        {
            get
            {
                OperationContext context = OperationContext.Current;
                if (context == null || !context.IncomingMessageProperties.ContainsKey(RemoteEndpointMessageProperty.Name)) return null;
                return ((RemoteEndpointMessageProperty)context.IncomingMessageProperties[RemoteEndpointMessageProperty.Name]).Address;
            }
        }

        private bool Eligible(WindowsIdentity identity, string requestAddress, User session)
        {
            if (identity == null) return false;
            bool remote = !string.IsNullOrEmpty(requestAddress) || (session != null && !string.IsNullOrEmpty(session.RemoteAddress));
            return AccessPolicy.IsAuthorized(
                UserIsAuthorized(identity, Settings.LocalAllowedEntities, Settings.LocalDeniedEntities), remote,
                !remote || (Settings.AllowRemoteRequests && UserIsAuthorized(identity, Settings.RemoteAllowedEntities, Settings.RemoteDeniedEntities)));
        }

        private static bool IsMember(SecurityIdentifier sid)
        {
            return LocalAdministratorGroup.GetLocalGroupMembers(LocalAdministratorGroup.LocalAdminGroupName).Contains(sid);
        }

        private static User FindSession(EncryptedSettings store, WindowsIdentity identity)
        {
            return store.AddedUsers.Contains(identity.User) ? store.AddedUsers[identity.User] : null;
        }

        private static bool CanExtend(User session, DateTime now, out DateTime revised)
        {
            return AccessPolicy.TryExtend(now, session.SessionStartedUtc, session.ExpirationTime.HasValue ?
                session.ExpirationTime.Value.ToUniversalTime() : (DateTime?)null,
                session.ExpirationTime.HasValue ? session.ExpirationTime.Value.ToUniversalTime() : DateTime.MinValue,
                Settings.AllowExtensions, Settings.ExtensionDurationMinutes, Settings.MaximumSessionMinutes,
                session.RenewalsUsed, Settings.RenewalsAllowed, out revised);
        }

        private AccessStatus StatusFor(WindowsIdentity identity, string address)
        {
            AccessStatus status = new AccessStatus { ServerUtc = DateTime.UtcNow };
            if (identity == null) return status;
            User session = FindSession(new EncryptedSettings(EncryptedSettings.SettingsFilePath), identity);
            if (session == null || !IsMember(identity.User)) return status;
            status.HasAccess = true;
            status.ExpiresUtc = session.ExpirationTime.HasValue ? session.ExpirationTime.Value.ToUniversalTime() : (DateTime?)null;
            DateTime revised;
            status.CanExtend = Eligible(identity, address, session) && CanExtend(session, status.ServerUtc, out revised);
            return status;
        }

        public AccessStatus GetAccessStatus()
        {
            lock (EncryptedSettings.SyncRoot) { return StatusFor(Caller, RemoteAddress); }
        }

        public AccessRequestResult RequestAdminAccess(string reason)
        {
            return ProcessRequest(reason, false, DateTime.MinValue);
        }

        public AccessRequestResult ExtendAdminAccess(string reason, DateTime expectedExpiryUtc)
        {
            return ProcessRequest(reason, true, expectedExpiryUtc);
        }

        private AccessRequestResult ProcessRequest(string reason, bool extension, DateTime expectedExpiryUtc)
        {
            WindowsIdentity identity = Caller;
            if (identity == null) throw new FaultException("An authenticated Windows identity is required.");
            DateTime requestedUtc = DateTime.UtcNow;
            string normalized;
            bool validReason = AccessPolicy.TryNormalizeReason(reason, Settings.MaximumReasonLength, out normalized);
            validReason = validReason && (Settings.AllowFreeTextReason ||
                (Settings.CannedReasons != null && Settings.CannedReasons.Any(item => item != null && item.Trim() == normalized)));
            string action = extension ? "Extension" : "Grant";
            string audit = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Action={0}; UserSid={1}; RequestedUtc={2:o}; Reason={3}; ",
                action, identity.User.Value, requestedUtc, AccessPolicy.AuditReason(normalized));

            lock (EncryptedSettings.SyncRoot)
            {
                // Require a functioning local audit log before modifying membership or expiry.
                ApplicationLog.WriteEvent(audit + "Outcome=Requested", EventID.AccessRequestAudit, EventLogEntryType.Information);
                AccessRequestResult result = new AccessRequestResult { Message = "The request could not be completed." };
                DateTime? resultingExpiry = null;
                string failureType = null;
                try
                {
                    EncryptedSettings store = new EncryptedSettings(EncryptedSettings.SettingsFilePath);
                    User session = FindSession(store, identity);
                    string address = RemoteAddress;
                    if (!validReason)
                        result.Message = "A written reason is required and must fit the configured maximum length.";
                    else if (!Eligible(identity, address, session))
                        result.Message = "You are not authorized by the current administrator policy.";
                    else if (extension)
                    {
                        DateTime revised;
                        if (session == null || !IsMember(identity.User) ||
                            !AccessPolicy.TryExtend(DateTime.UtcNow, session.SessionStartedUtc,
                                session.ExpirationTime.HasValue ? session.ExpirationTime.Value.ToUniversalTime() : (DateTime?)null,
                                expectedExpiryUtc.ToUniversalTime(), Settings.AllowExtensions, Settings.ExtensionDurationMinutes,
                                Settings.MaximumSessionMinutes, session.RenewalsUsed, Settings.RenewalsAllowed, out revised))
                            result.Message = "Extension refused: access expired, changed, or reached an administrator policy limit. Refresh and try again if eligible.";
                        else
                        {
                            session.ExpirationTime = revised;
                            session.RenewalsUsed++;
                            store.Save();
                            result.Success = true;
                            resultingExpiry = revised;
                            result.Message = "Administrator access extended.";
                        }
                    }
                    else if (session != null || LocalAdministratorGroup.IsMemberOfAdministrators(identity))
                        result.Message = "You already have administrator access or a tracked session. Use the extension option if available.";
                    else
                    {
                        int minutes = GetTimeoutForUser(identity);
                        DateTime expiry;
                        if (!AccessPolicy.TryInitialExpiry(DateTime.UtcNow, minutes, Settings.MaximumSessionMinutes, out expiry))
                            result.Message = "The administrator access timeout or maximum session policy is invalid.";
                        else
                        {
                            result.Success = LocalAdministratorGroup.AddUser(identity, expiry, address);
                            if (result.Success) resultingExpiry = expiry;
                            result.Message = result.Success ? "Administrator access granted." : "Windows could not grant administrator access.";
                        }
                    }
                }
                catch (Exception exception)
                {
                    failureType = exception.GetType().Name;
                    // Keep exception details and any machine data out of the user's audit reason.
                    result.Success = false;
                    result.Message = "The service could not complete the request. Check the service event log and refresh status.";
                }
                // Status refresh failure cannot change the outcome of an already committed operation.
                try { result.Status = StatusFor(identity, RemoteAddress); } catch (Exception) { }
                if (!resultingExpiry.HasValue && result.Status != null) resultingExpiry = result.Status.ExpiresUtc;
                ApplicationLog.WriteEvent(audit + "Outcome=" + (result.Success ? "Succeeded" : "RefusedOrFailed") +
                    "; Detail=" + result.Message + "; ExpiresUtc=" +
                    (resultingExpiry.HasValue ? resultingExpiry.Value.ToString("o") : "none") + "; FailureType=" + (failureType ?? "none"),
                    EventID.AccessRequestAudit, result.Success ? EventLogEntryType.Information : EventLogEntryType.Warning);
                return result;
            }
        }
    }
}
