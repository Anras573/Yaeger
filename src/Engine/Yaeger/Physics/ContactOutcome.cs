namespace Yaeger.Physics;

/// <summary>What the resolution step did with a detected contact. Recorded for debug dumps.</summary>
internal enum ContactOutcome : byte
{
    Resolved,

    /// <summary>One side is a trigger, so the contact is only reported.</summary>
    Trigger,

    /// <summary>A one-way platform let the other side through.</summary>
    PassedOneWay,

    /// <summary>Neither side is a dynamic body, so there is nothing to push.</summary>
    NoDynamicBody,

    /// <summary>The contact had no usable normal.</summary>
    InvalidNormal,
}
