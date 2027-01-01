using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.10a: add the source's current power to itself as this resolves, including negative power.</summary>
    public sealed record DoubleSourcePower(Affected.ThisObject Who) : EffectDef
    {
        internal override string? SelfWords => Who.SelfWords;
        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff | Cards.BotIntent.CombatTrick;
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.DoubleSourcePower({who})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.CurrentSource is { IsPresentOnBattlefield: true } creature && creature.IsEffectivelyCreature())
                creature.ActiveEffects!.Register(PtEffects.Pump(creature, creature.GetEffectivePower(), 0,
                    DurationDef.UntilEndOfTurn, creature, context.Controller), context.Resolution);
            return ValueTask.CompletedTask;
        }
    }
}
