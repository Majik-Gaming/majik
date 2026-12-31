using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"The number of cards in your hand", read for the resolving controller (CR 402.1, 608.2h).</summary>
    public sealed record HandSize : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) => you.Zones.Hand.Count;

        // CR 601.2a: the spell is not in the hand that is counted.
        internal override bool AboveZero(Game.SpellEmptinessProbe probe) =>
            probe.Caster.Zones.Hand.CardsView.Any(card => !ReferenceEquals(card, probe.Spell));

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.HandSize()";
    }

    /// <summary>"The number of opponents you have" (CR 102.2, 102.3): the opposing players still in the game
    /// (CR 800.4a) as the instruction resolves (CR 608.2h).</summary>
    public sealed record Opponents : QuantityDef
    {
        internal override bool CanReadForPlayer => true;
        internal override string CountedNoun(bool plural) => plural ? "opponents you have" : "opponent";
        internal override int? OpponentMultiplier => 1;

        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) =>
            you.Game is { } game ? ContextOpponents.Of(game.Players, you).Count() : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.Opponents()";
    }

    /// <summary>"The number of players you attacked this combat" (CR 508.6): the declared attacks
    /// only, a planeswalker's controller not counted, and a player who has left still counted
    /// (CR 800.4i). Zero outside your combat.</summary>
    public sealed record PlayersAttackedThisCombat : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) => CombatStatus.Of(you)?.OpponentsAttackedBy(you).Count ?? 0;

        internal override string SourceCountWords => "the number of players you attacked this combat";

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.PlayersAttackedThisCombat()";
    }

    /// <summary>"The number of opponents you attacked this turn" (CR 508.6): every combat of the turn, declared
    /// attacks on a player only, a player who has left still counted (CR 800.4i).</summary>
    public sealed record OpponentsAttackedThisTurn : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override bool CanReadForPlayer => true;

        internal override int For(Player you) => you.Game?.Services.TurnState.OpponentsAttackedThisTurnBy(you) ?? 0;

        internal override string CountedNoun(bool plural) => plural ? "opponents you attacked this turn" : "opponent you attacked this turn";

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.OpponentsAttackedThisTurn()";
    }

    /// <summary>"Each nontoken creature that died this turn" (CR 700.4, 608.2h).</summary>
    public sealed record NontokenCreaturesDiedThisTurn : QuantityDef
    {
        internal override int Evaluate(EffectContext context) =>
            context.Resolution.Game?.TurnState?.NontokenCreaturesDiedThisTurn ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            "new QuantityDef.NontokenCreaturesDiedThisTurn()";
    }

    /// <summary>"Each player who was dealt combat damage this turn" (CR 510.2).</summary>
    public sealed record PlayersDealtCombatDamageThisTurn : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) => you.Game?.Services.TurnState.PlayersDealtCombatDamageThisTurn ?? 0;
    }
}
