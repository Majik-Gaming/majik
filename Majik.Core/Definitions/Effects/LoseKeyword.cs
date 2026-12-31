using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>A named keyword is removed from the event's creature in layer 6 until cleanup (CR 400.7, 514.2, 613.1f).</summary>
    internal sealed record LoseKeyword(string Keyword) : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.LoseKeyword({DefinitionLiterals.Literal(Keyword)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Resolution.TriggeringObject is { Card: Cards.Permanent { IsPresentOnBattlefield: true } creature } subject
                && creature.Ref == subject.Object)
                creature.ActiveEffects!.Register(AbilityEffects.RemoveUntilEndOfTurn(creature, Keyword));
            return ValueTask.CompletedTask;
        }
    }
}
