using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Goad the creature in the selected slot after the trigger rechecks it (CR 608.2b, 701.15).</summary>
    public sealed record Goad(Affected.Target Who, DurationDef Duration) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Duration == DurationDef.UntilYourNextTurn && Who.SourceIn(writer) is { } who
                ? writer.Using("Majik.Core.Layers", $"new EffectDef.Goad({who}, DurationDef.UntilYourNextTurn)")
                : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Who.Slot) is Permanent creature)
                new GoadEffect(Duration).Apply(context.Resolution, [creature]);
            return ValueTask.CompletedTask;
        }
    }
}
