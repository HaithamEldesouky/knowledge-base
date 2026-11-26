namespace ITKnowledgeBase.Services;

/// <summary>The per-user capability names and the claim they travel on from sign-in to
/// <see cref="UserContext"/> — one claim per granted capability. Admin is not a capability:
/// it is the top role, holds all of these implicitly, and is read from the role claim.</summary>
public static class Capabilities
{
    /// <summary>Claim carrying one granted capability; sign-in adds one per grant.</summary>
    public const string ClaimType = "kb:capability";

    /// <summary>Claim stamped on every sign-in whatever was granted, so a user who holds no
    /// capabilities at all is told apart from a cookie issued before capabilities existed.</summary>
    public const string StampClaimType = "kb:capabilities-set";

    /// <summary>The value of the <see cref="StampClaimType"/> claim.</summary>
    public const string Stamp = "1";

    /// <summary>May see content.</summary>
    public const string Read = "read";

    /// <summary>May create and edit content.</summary>
    public const string Write = "write";

    /// <summary>May delete content (a non-admin delete still goes through approval).</summary>
    public const string Delete = "delete";

    /// <summary>May carry out newcomer duties; grants nothing on the main KB.</summary>
    public const string Mentor = "mentor";
}
