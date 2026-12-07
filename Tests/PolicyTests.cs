// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
using System;
using System.Threading.Tasks;
using SinclairCC.MakeMeAdmin;

internal static class PolicyTests
{
    private static int assertions;
    private static void Check(bool result, string name)
    {
        assertions++;
        if (!result) throw new Exception("FAIL: " + name);
    }

    public static int Main()
    {
        string normalized;
        foreach (string value in new[] { null, "", "  \r\n\t", "\u2003\u00a0", "abc\0def", "abc\u001bdef" })
            Check(!AccessPolicy.TryNormalizeReason(value, 333, out normalized), "reject invalid reason");
        Check(AccessPolicy.TryNormalizeReason("  Install approved tool  ", 333, out normalized) && normalized == "Install approved tool", "trim reason");
        Check(AccessPolicy.TryNormalizeReason(new string('a', 333), 333, out normalized), "exact reason limit");
        Check(!AccessPolicy.TryNormalizeReason(new string('a', 334), 333, out normalized), "over reason limit");
        Check(!AccessPolicy.TryNormalizeReason(new string('a', 2001), int.MaxValue, out normalized), "hard reason cap");
        Check(AccessPolicy.ReasonLimit(0) == 333 && AccessPolicy.ReasonLimit(-1) == 333, "invalid reason policy fallback");
        Check(AccessPolicy.AuditReason("a\r\nb\t\\c") == "a\\r\\nb\\t\\\\c", "audit cannot inject lines");
        Check(AccessPolicy.AuditReason("test; Outcome=Succeeded") == "test\\u003b Outcome\\u003dSucceeded", "audit cannot inject fields");
        for (int local = 0; local < 2; local++)
            for (int remote = 0; remote < 2; remote++)
                for (int remoteAllowed = 0; remoteAllowed < 2; remoteAllowed++)
                    Check(AccessPolicy.IsAuthorized(local == 1, remote == 1, remoteAllowed == 1) ==
                        (local == 1 && (remote == 0 || remoteAllowed == 1)), "local and remote authorization intersection");

        DateTime start = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        DateTime now = start.AddMinutes(2), expiry = start.AddMinutes(10), revised;
        Check(AccessPolicy.TryInitialExpiry(start, 10, 30, out revised) && revised == start.AddMinutes(10), "initial configured timeout");
        Check(AccessPolicy.TryInitialExpiry(start, 60, 30, out revised) && revised == start.AddMinutes(30), "initial override respects total cap");
        Check(AccessPolicy.TryInitialExpiry(start, 4, 30, out revised) && revised == start.AddMinutes(4), "shorter initial timeout retained");
        Check(AccessPolicy.TryInitialExpiry(start, int.MaxValue, 30, out revised) && revised == start.AddMinutes(30), "large override cannot bypass cap");
        Check(!AccessPolicy.TryInitialExpiry(start, 0, 30, out revised), "invalid initial timeout denies");
        Check(!AccessPolicy.TryInitialExpiry(start, 10, 0, out revised), "invalid initial cap denies");
        Check(!AccessPolicy.TryInitialExpiry(start, 10, 10081, out revised), "oversized initial cap denies");
        Check(!AccessPolicy.TryInitialExpiry(DateTime.MaxValue, 10, 30, out revised), "initial expiry overflow denies");
        Check(AccessPolicy.TryExtend(now, start, expiry, expiry, true, 5, 30, 0, 2, out revised) && revised == start.AddMinutes(15), "extend from current expiry");
        Check(AccessPolicy.TryExtend(now, start, expiry, expiry, true, 60, 12, 0, 2, out revised) && revised == start.AddMinutes(12), "clamp to session cap");
        Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, false, 5, 30, 0, 2, out revised), "disabled extensions");
        Check(!AccessPolicy.TryExtend(expiry, start, expiry, expiry, true, 5, 30, 0, 2, out revised), "exact expiry cannot revive");
        Check(!AccessPolicy.TryExtend(expiry.AddHours(1), start, expiry, expiry, true, 5, 30, 0, 2, out revised), "sleep beyond expiry cannot revive");
        Check(!AccessPolicy.TryExtend(now, null, expiry, expiry, true, 5, 30, 0, 2, out revised), "legacy unknown start cannot extend");
        Check(!AccessPolicy.TryExtend(now, start, null, expiry, true, 5, 30, 0, 2, out revised), "automatic access cannot extend");
        Check(!AccessPolicy.TryExtend(now, start, expiry, expiry.AddSeconds(1), true, 5, 30, 0, 2, out revised), "stale expected expiry");
        Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, true, 5, 30, 0, 0, out revised), "zero renewal allowance denies");
        Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, true, 5, 30, 2, 2, out revised), "renewal cap");
        Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, true, 5, 10, 0, 2, out revised), "session cap reached");
        Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, true, 5, 9, 0, 2, out revised), "existing session above a lowered cap cannot extend");
        foreach (int duration in new[] { int.MinValue, -1, 0, 1441, int.MaxValue })
            Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, true, duration, 30, 0, 2, out revised), "invalid extension duration");
        foreach (int cap in new[] { int.MinValue, -1, 0, 10081, int.MaxValue })
            Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, true, 5, cap, 0, 2, out revised), "invalid maximum duration");
        Check(!AccessPolicy.TryExtend(now, now.AddMinutes(1), expiry, expiry, true, 5, 30, 0, 2, out revised), "start in future denies");
        Check(!AccessPolicy.TryExtend(now, start, expiry, expiry, true, 5, 30, int.MaxValue, int.MaxValue, out revised), "counter cannot overflow");

        // Model the production read/check/save critical section: a duplicate expected expiry
        // can succeed once, even when submitted simultaneously from multiple clients.
        object transaction = new object();
        DateTime stored = expiry;
        int renewals = 0, successes = 0;
        Parallel.For(0, 100, i =>
        {
            lock (transaction)
            {
                DateTime candidate;
                if (AccessPolicy.TryExtend(now, start, stored, expiry, true, 5, 30, renewals, 2, out candidate))
                { stored = candidate; renewals++; successes++; }
            }
        });
        Check(successes == 1 && stored == start.AddMinutes(15) && renewals == 1, "concurrent duplicate requests");
        while (AccessPolicy.TryExtend(now, start, stored, stored, true, 5, 30, renewals, 1000, out revised))
        { stored = revised; renewals++; }
        Check(stored == start.AddMinutes(30), "repeated fresh requests cannot exceed total cap");

        Check(AccessPolicy.RemainingText(expiry, now, TimeSpan.FromSeconds(3)) == "00:07:57", "service clock with monotonic elapsed");
        Check(AccessPolicy.RemainingText(expiry, expiry.AddHours(1), TimeSpan.Zero) == "00:00:00", "remaining time clamps at zero");
        Check(AccessPolicy.RemainingText(expiry, expiry.AddMilliseconds(-1), TimeSpan.Zero) == "00:00:01", "partial second rounds up");
        Check(AccessPolicy.RemainingText(start.AddHours(48), start, TimeSpan.Zero) == "48:00:00", "multi-day countdown");
        Console.WriteLine("PASS: " + assertions + " policy assertions (no machine privileges changed).");
        return 0;
    }
}
