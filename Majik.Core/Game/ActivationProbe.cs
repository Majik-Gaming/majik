using Majik.Core.Abilities;

namespace Majik.Core.Game;

/// <summary>Optional evidence about the activated abilities one game uses, for the proof replay (#6317).
/// No shipped game has one: each activation and resolution costs one null test and nothing else.
/// A game's copy does not get its source's probe, so what a fork does is never observed.</summary>
internal interface IActivationProbe
{
    /// <summary>CR 601.2i: the object is on the stack, its targets chosen and its costs paid.</summary>
    void Activated(ActivatedAbility onStack);

    /// <summary>CR 608.2: about to resolve. The effects to run in place of the ability's own; null runs its own.</summary>
    List<IEffect>? Resolving(ActivatedAbility onStack);

    /// <summary>The effects ran to completion.</summary>
    void Resolved(ActivatedAbility onStack);
}
