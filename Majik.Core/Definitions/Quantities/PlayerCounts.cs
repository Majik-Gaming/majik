using Majik.Core.Combat;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"The number of opponents you have" (CR 102.2): the other players still in the game
    /// (CR 800.4a) as the instruction resolves (CR 608.2h).</summary>
    public sealed record Opponents : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) =>
            you.Game is { } game ? game.Players.Count(player => !ReferenceEquals(player, you) && !player.HasLost) : 0;
    }

    /// <summary>"The number of players you attacked this combat" (CR 508.6): the declared attacks
    /// only, a planeswalker's controller not counted, and a player who has left still counted
    /// (CR 800.4i). Zero outside your combat.</summary>
    public sealed record PlayersAttackedThisCombat : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) => CombatStatus.Of(you)?.OpponentsAttackedBy(you).Count ?? 0;
    }

    /// <summary>"Each player who was dealt combat damage this turn" (CR 510.2).</summary>
    public sealed record PlayersDealtCombatDamageThisTurn : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) => you.Game?.Services.TurnState.PlayersDealtCombatDamageThisTurn ?? 0;
    }
}
