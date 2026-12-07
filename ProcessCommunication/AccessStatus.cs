// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
namespace SinclairCC.MakeMeAdmin
{
    using System;
    using System.Runtime.Serialization;

    [DataContract]
    public sealed class AccessStatus
    {
        [DataMember] public bool HasAccess { get; set; }
        [DataMember] public DateTime ServerUtc { get; set; }
        [DataMember] public DateTime? ExpiresUtc { get; set; }
        [DataMember] public bool CanExtend { get; set; }
    }

    [DataContract]
    public sealed class AccessRequestResult
    {
        [DataMember] public bool Success { get; set; }
        [DataMember] public string Message { get; set; }
        [DataMember] public AccessStatus Status { get; set; }
    }
}
