using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return one still-legal target from a graveyard to its owner's hand (CR 400.3, 608.2b).</summary>
    public sealed record ReturnCardFromGraveyard(int TargetSlot) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Draw;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ReturnCardFromGraveyard({DefinitionLiterals.Number(TargetSlot)})";

        internal override ValueTask Resolve(EffectContext context) =>
            context.Target(TargetSlot) is { } target ? Return(context, [target], new ReturnTo.Hand()) : ValueTask.CompletedTask;
    }
}
