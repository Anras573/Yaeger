using System.Collections.Immutable;

namespace WargameTutor.Rules;

/// <summary>Order a unit to fire one of its weapons at an enemy unit.</summary>
public sealed record ShootAction(string ShooterId, string WeaponId, string TargetId);

/// <summary>The outcome of attempting an action.</summary>
public abstract record ActionResult
{
    private ActionResult() { }

    /// <summary>The action happened. <paramref name="Steps"/> explains it, in order.</summary>
    public sealed record Resolved(GameState State, ImmutableArray<AttackStep> Steps) : ActionResult;

    /// <summary>The action was illegal. No dice were rolled and the state is unchanged.</summary>
    public sealed record Rejected(IllegalAction Reason) : ActionResult;
}

/// <summary>Why an action is not allowed, as data a lesson can turn into feedback.</summary>
public abstract record IllegalAction
{
    private IllegalAction() { }

    public sealed record ShooterDestroyed : IllegalAction;

    public sealed record TargetDestroyed : IllegalAction;

    public sealed record TargetIsFriendly : IllegalAction;

    /// <summary>No model is close enough. Distance is that of the closest model.</summary>
    public sealed record OutOfRange(float DistanceInches, int MaximumInches) : IllegalAction;
}
