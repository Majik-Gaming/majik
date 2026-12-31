using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>The publicly known recipients of a speculative watched-attack instruction.</summary>
internal readonly record struct AttackInstructionWorth(
    Player Actor, Player Controller, Player? AttackerController, Player? Defender, Player? NamedPlayer,
    Permanent? Attacker = null, bool Optional = false)
{
    internal int ForController(int value) => ContextOpponents.AreOpposed(Actor, Controller) ? -value : value;

    internal Player? Recipient(Drawers? who) => who switch
    {
        null or Drawers.You => Controller,
        Drawers.ObjectController => AttackerController,
        Drawers.DefendingPlayer => Defender,
        Drawers.TriggeringPlayer => NamedPlayer,
        _ => null,
    };
}
