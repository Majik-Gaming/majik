using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>"That player", the player named by this firing (CR 104.5, 608.2h, 609.3).</summary>
    public sealed record TriggeringPlayer : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override string? SourceIn(DefinitionSourceWriter writer) => "new Affected.TriggeringPlayer()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringPlayer is { HasLost: false } player ? [player] : [];
    }
}
