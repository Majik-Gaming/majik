using Majik.Core.Abilities;

namespace Majik.Core.Game;

/// <summary>Only proof games allocate this. A fork or restored game starts without observers.</summary>
internal sealed record ProofObservers(Action<ModalResolution>? Modal = null, IActivationProbe? Activation = null);

/// <summary>Observe resolution after legal targets have been rechecked (CR 608.2b).</summary>
internal interface IActivationProbe
{
    /// <summary>CR 608.2: about to resolve. The effects to run in place of the ability's own; null runs its own.</summary>
    List<IEffect>? Resolving(ActivatedAbility onStack);

    /// <summary>The effects ran to completion.</summary>
    void Resolved(ActivatedAbility onStack);

    /// <summary>As above, for a firing of a triggered ability (CR 603, 608.2).</summary>
    List<IEffect>? Resolving(TriggeredAbility firing);

    void Resolved(TriggeredAbility firing);
}
