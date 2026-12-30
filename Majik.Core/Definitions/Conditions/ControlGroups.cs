using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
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
    public sealed record OpponentControls(ConditionDef Condition, bool Negated = false) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => Condition.AsksOnlyPlayers;
        internal override ObjectFilter AsFilter()
        {
            // A noun independent of its controller can be asked in one scan of the opposing permanents.
            var any = Condition is YouControl(var matching, _)
                && (matching.Reads & CharacteristicSet.Controller) == 0
                && (LiveDefinition.ReadsNoSource(matching) || LiveDefinition.LeavesTheSourceOut(matching))
                ? ObjectFilter.OnTheBattlefield(ObjectFilter.AnOpponentControls & matching)
                : new ObjectFilter.AnyOpponentWith(Condition.AsFilter());
            return Negated ? !any : any;
        }

        internal override bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null)
        {
            if (you.Game is { } game && (roster is null || ReferenceEquals(roster, game.Players)))
                return base.HoldsFor(you, spell, roster);
            if (roster is null) throw new InvalidOperationException("An opponent's board requires the player roster.");
            return roster.Any(player => player is { IsInGame: true } && ContextOpponents.AreOpposed(you, player)
                && Condition.HoldsFor(player, spell, roster)) != Negated;
        }
    }

    /// <summary>CR 109.5, 611.3a. The controller has one matching permanent.</summary>
    public sealed record YouControlExactlyOne(ObjectFilter Filter) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => Effects.LiveDefinition.NeedsNoSource(Filter);
        internal override ObjectFilter AsFilter() => ObjectFilter.YouControlA(Filter) & !ObjectFilter.YouControlAtLeast(2, Filter);
    }
}
