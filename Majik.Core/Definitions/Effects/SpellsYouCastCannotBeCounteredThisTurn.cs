using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Creature spells you cast this turn can't be countered" (CR 101.2, 611.2a, 514.2). It is no property of
    /// a spell or of the mana spent: <see cref="CounterRules.CanBeCountered"/> asks as something counters.</summary>
    public sealed record SpellsYouCastCannotBeCounteredThisTurn(CardType Type) : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => writer.Using("Majik.Core.Cards.Types",
            $"new EffectDef.SpellsYouCastCannotBeCounteredThisTurn(CardType.{Type})");

        internal override ValueTask Resolve(EffectContext context)
        {
            CastingRestrictions.AddUncounterableCastsForTurn(context.Controller, Type);
            return ValueTask.CompletedTask;
        }
    }
}
