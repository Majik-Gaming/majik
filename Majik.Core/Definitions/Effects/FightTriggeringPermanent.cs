using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.14, 400.7. The creature the trigger named fights the creature in its one target slot.</summary>
    internal sealed record FightTriggeringPermanent : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.FightTriggeringPermanent()";

        internal override ValueTask Resolve(EffectContext context) =>
            Fighters(context.Resolution) is { } pair ? Fx.FightTogetherAsync([pair], context.Resolution) : ValueTask.CompletedTask;

        internal static Fx.FightPair? Fighters(ResolutionContext context)
        {
            if (context.TriggeringObject is not { Card: Permanent entrant } named
                || context.ChosenTargets is not [[Permanent target]]) return null;
            var pair = new Fx.FightPair(new(entrant, named.Object), new(target));
            return pair.First.Current is not null && pair.Second.Current is not null ? pair : null;
        }
    }
}
