using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The player chosen within the resolving effect (CR 115.10a, 608.2d, 800.4a).</summary>
    public sealed record ChosenPlayer : Affected
    {
        internal override bool OnlyWhileACreature => false;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.ChosenPlayer()";
        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.ChosenPlayer is { IsInGame: true } player ? [player] : [];
    }
}
