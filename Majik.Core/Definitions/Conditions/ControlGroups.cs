using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 109.5. Each noun must have a match, which can be a different permanent.</summary>
    public sealed record YouControlBoth(ObjectFilter First, ObjectFilter Second) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => Effects.LiveDefinition.NeedsNoSource(First)
            && Effects.LiveDefinition.NeedsNoSource(Second);

        internal override ObjectFilter AsFilter() => ObjectFilter.YouControlA(First) & ObjectFilter.YouControlA(Second);
    }

    /// <summary>CR 102.2, 800.4a. One opponent still in the game must satisfy the entire control condition.</summary>
    public sealed record OpponentControls(ConditionDef Condition) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => Condition.AsksOnlyPlayers;
        internal override ObjectFilter AsFilter() => new ObjectFilter.AnyOpponentWith(Condition.AsFilter());

        internal override bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null)
        {
            if (you.Game is { } game && (roster is null || ReferenceEquals(roster, game.Players)))
                return base.HoldsFor(you, spell, roster);
            if (roster is null) throw new InvalidOperationException("An opponent's board requires the player roster.");
            return roster.Any(player => player is { IsInGame: true } && ContextOpponents.AreOpposed(you, player)
                && Condition.HoldsFor(player, spell, roster));
        }
    }
}
