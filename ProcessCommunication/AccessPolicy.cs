// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
namespace SinclairCC.MakeMeAdmin
{
    using System;
    using System.Globalization;

    /// <summary>Shared validation and calculations. Only the service supplies policy and times.</summary>
    public static class AccessPolicy
    {
        public static int ReasonLimit(int configuredLimit)
        {
            return configuredLimit > 0 ? Math.Min(configuredLimit, 2000) : 333;
        }

        public static bool TryNormalizeReason(string reason, int limit, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > ReasonLimit(limit)) return false;
            foreach (char c in reason)
            {
                if (char.IsControl(c) && c != '\r' && c != '\n' && c != '\t') return false;
            }
            normalized = reason.Trim();
            return true;
        }

        public static string AuditReason(string normalized)
        {
            return normalized == null ? "[invalid or missing]" : normalized.Replace("\\", "\\\\")
                .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t")
                .Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029")
                .Replace(";", "\\u003b").Replace("=", "\\u003d");
        }

        public static bool IsAuthorized(bool localAllowed, bool remoteRequest, bool remoteAllowed)
        {
            return localAllowed && (!remoteRequest || remoteAllowed);
        }

        public static bool TryInitialExpiry(DateTime nowUtc, int timeoutMinutes, int maximumMinutes, out DateTime expiryUtc)
        {
            expiryUtc = default(DateTime);
            if (timeoutMinutes < 1 || maximumMinutes < 1 || maximumMinutes > 10080) return false;
            try { expiryUtc = nowUtc.AddMinutes(Math.Min(timeoutMinutes, maximumMinutes)); }
            catch (ArgumentOutOfRangeException) { return false; }
            return true;
        }

        public static bool TryExtend(DateTime nowUtc, DateTime? startedUtc, DateTime? expiryUtc,
            DateTime expectedExpiryUtc, bool allowed, int extensionMinutes, int maximumMinutes,
            int renewalsUsed, int renewalsAllowed, out DateTime revisedUtc)
        {
            revisedUtc = default(DateTime);
            if (!allowed || !startedUtc.HasValue || !expiryUtc.HasValue ||
                startedUtc.Value > nowUtc || startedUtc.Value >= expiryUtc.Value ||
                expiryUtc.Value <= nowUtc || expiryUtc.Value != expectedExpiryUtc ||
                extensionMinutes < 1 || extensionMinutes > 1440 || maximumMinutes < 1 || maximumMinutes > 10080 ||
                renewalsUsed < 0 || renewalsUsed == int.MaxValue || renewalsAllowed <= renewalsUsed) return false;

            DateTime cap = startedUtc.Value.AddMinutes(maximumMinutes);
            if (expiryUtc.Value >= cap) return false;
            revisedUtc = expiryUtc.Value.AddMinutes(extensionMinutes);
            if (revisedUtc > cap) revisedUtc = cap;
            return revisedUtc > expiryUtc.Value;
        }

        public static string RemainingText(DateTime expiryUtc, DateTime serviceUtc, TimeSpan elapsed)
        {
            double seconds = Math.Max(0, Math.Ceiling((expiryUtc - serviceUtc - elapsed).TotalSeconds));
            TimeSpan remaining = TimeSpan.FromSeconds(seconds);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}",
                (int)remaining.TotalHours, remaining.Minutes, remaining.Seconds);
        }
    }
}
