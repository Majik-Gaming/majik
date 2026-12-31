using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 400.7, 602.5, 608.2h. The specified incarnation of this ability's source entered this turn.</summary>
    public sealed record SourceEnteredThisTurn(string Subject, bool SpellsOutBattlefield = false) : ConditionDef
    {
        public bool Negated { get; init; }

        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter()
        {
            var entry = new ObjectFilter.EnteredThisTurn(SpellsOutBattlefield);
            return Negated ? !entry : entry;
        }

        internal override bool Holds(EffectContext context) =>
            (context.Resolution.SourceObject ?? (context.Source as Permanent)?.Ref) is { } source
            && context.Controller.Game is { } game
            && game.Services.TurnState.DidEnterThisTurn(source) != Negated;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => Negated
            ? static firing => Check(firing, entered: false)
            : static firing => Check(firing, entered: true);

        private static bool Check(TriggeredAbility firing, bool entered) =>
            (firing.SourceObject ?? (firing.Source as Permanent)?.Ref) is { } source
            && firing.Controller.Game is { } game
            && game.Services.TurnState.DidEnterThisTurn(source) == entered;
    }
}
