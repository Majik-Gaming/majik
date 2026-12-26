using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Goad the legal creatures in a target slot or the group picked at resolution (CR 608.2b–c, 701.15).</summary>
    public sealed record Goad(Affected Who, DurationDef Duration) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Duration == DurationDef.UntilYourNextTurn && Who.SourceIn(writer) is { } who
                ? writer.Using("Majik.Core.Layers", $"new EffectDef.Goad({who}, DurationDef.UntilYourNextTurn)")
                : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var recipients = Who.Resolve(context);
            new GoadEffect(Duration).Apply(context.Resolution, recipients);
            return ValueTask.CompletedTask;
        }
    }
}
