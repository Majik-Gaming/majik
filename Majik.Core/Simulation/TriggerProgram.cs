using System.Collections.Frozen;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Simulation;

/// <summary>
/// Where a firing of a triggered ability is when a game is copied (#6048, step 5a of #5533).
/// </summary>
internal enum TriggerSite
{
    /// <summary>Triggered and waiting to be put on the stack (CR 603.3).</summary>
    Waiting,
    /// <summary>On a stack the caller supplied.</summary>
    StackSupplied,
    /// <summary>On the stack the copied game is seated with, when the caller supplied none.</summary>
    StackSeated,
}

/// <summary>How a firing goes into a copy of the game.</summary>
internal enum TriggerCarry
{
    /// <summary>Not at all: it is reported where the route reports.</summary>
    Unsupported,
    /// <summary>Its behaviour is copied, the way an inherent rules trigger always has been.</summary>
    Rebind,
    /// <summary>A <see cref="TriggerProgram"/> builds it again for the copy's seats and cards
    /// (<see cref="TriggerBinder"/>).</summary>
    Build,
}

/// <summary>The identity a firing had in the game it is copied from (CR 113.7a, 603.3): the copy's
/// ability takes it and none from the copy's own id sequence, replay slots or clock (#6048).</summary>
internal readonly record struct TriggerIdentity(Guid Id, DateTime Timestamp, int? ReplaySlot);

/// <summary>
/// Where a triggered ability's behaviour came from, as data (#6048): the exact builder that made it
/// and its parameter. A copy of the game builds the same ability again for its own bearer and seats
/// from this, instead of copying the closures of the live ability (CR 113.7a, 603.3a). It holds no
/// object, service, delegate or effect of any game, so every copy shares it.
/// </summary>
/// <remarks>
/// The origin is set where the ability is built (<see cref="Melee.Build"/>) and travels with it
/// through every copy of the ability: a firing (<c>NewFiring</c>), a copied ability
/// (<c>RebindTo</c>), a copy of the game. An ability with no program, or one this build does not
/// restore, is still selected by the markers it has always had, behind <see cref="Select"/>.
/// </remarks>
/// <param name="Keyword">The keyword whose builder in <see cref="KeywordTriggers"/> made it.</param>
/// <param name="Value">The number of a keyword that takes one, else null.</param>
internal sealed record TriggerProgram(string Keyword, int? Value = null)
{
    // Each program is restored only once its whole behaviour is known to be: its condition, its
    // effect, and that the ability carries no target, mode, division, "may" or limit of its own.
    private static readonly FrozenDictionary<string, Func<Permanent, Player, TriggerIdentity?, TriggeredAbility>> Restored =
        new Dictionary<string, Func<Permanent, Player, TriggerIdentity?, TriggeredAbility>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Melee"] = Melee.Build,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>The program of the keyword trigger <paramref name="keyword"/> (<see cref="KeywordTriggers"/>).</summary>
    internal static TriggerProgram OfKeyword(string keyword, int? value = null) => new(keyword, value);

    /// <summary>Whether a copy of the game can build this program for its own bearer.</summary>
    internal bool CanBuild => Restored.ContainsKey(Keyword);

    /// <summary>The ability this program stands for, with <paramref name="bearer"/> as its source and,
    /// when <paramref name="identity"/> is given, the identity of the firing a copy of the game carries.</summary>
    internal TriggeredAbility Build(Permanent bearer, Player builtFor, TriggerIdentity? identity = null) =>
        Restored[Keyword](bearer, builtFor, identity);

    /// <summary>
    /// The one decision, for every route a firing goes into a copy by: whether it is carried, and how.
    /// What each marker allowed before is unchanged; a program adds to it, never a marker.
    /// </summary>
    internal static TriggerCarry Select(TriggeredAbility firing, TriggerSite site)
    {
        if (firing.Program is { CanBuild: true } && firing.CarriesOnlyItsProgram) return TriggerCarry.Build;
        var rebinds = site switch
        {
            // CR 113.7a, 603.3 — a queued firing is independent of the grant that produced it.
            TriggerSite.Waiting => firing.Condition is ICopiableRulesTrigger || firing.GrantedByConditionalSelfGrant,
            TriggerSite.StackSupplied => firing.RebindStackEntry || firing.Condition is ICopiableRulesTrigger,
            _ => firing.Condition is ICopiableRulesTrigger,
        };
        return rebinds ? TriggerCarry.Rebind : TriggerCarry.Unsupported;
    }
}

/// <summary>
/// One firing of a triggered ability as a game copy reads it from the game it copies (#6048):
/// where it is (waiting, or stack entry <paramref name="EntryId"/>), the identity it was given, the
/// object and controller it triggered for (CR 603.3a, 603.10a), what its event named, and what its
/// copy effect and grant made of it. References are the copied game's; the binder maps them.
/// </summary>
internal readonly record struct TriggerOccurrence(
    Guid Id, DateTime Timestamp, int? ReplaySlot, Guid? EntryId,
    ObjectRef? SourceObject, Player? Controller, int? Transforms, Layers.DurationHistory? History,
    TriggerFiring Firing, Layers.Timestamp CopyEffect, int? CopiedFlipFace, bool GrantedByConditionalSelfGrant);
