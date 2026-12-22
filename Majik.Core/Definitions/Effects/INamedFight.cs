using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

/// <summary>A fight whose two fighters the instruction itself names, so its controller can be offered it (CR 603.5,
/// 701.14). The answer to the offer is asked only while both fighters are still creatures (CR 701.14b).</summary>
internal interface INamedFight
{
    /// <summary>What the offer asks when a fighter has no name to show.</summary>
    string Question { get; }

    /// <summary>Whether <paramref name="frame"/>'s trigger and targets are ones this fight is offered with.</summary>
    bool OfferedBy(TriggeredAbilityDef frame);

    /// <summary>The fighters now, or null when either is gone or is no creature. <paramref name="source"/> is the object
    /// that has the ability.</summary>
    Fx.FightPair? Fighters(ResolutionContext context, ICard source);

    /// <summary>Whether taking the fight is good for <paramref name="controller"/>, for the player or bot that is asked.</summary>
    BotIntent IntentFor(Fx.FightPair pair, Player controller);
}
