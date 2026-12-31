using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The filtered attackers named by the event, still the same objects (CR 400.7, 508.3, 611.2c).</summary>
    public sealed record DeclaredAttackers(bool SaysThey = false) : Affected
    {
        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            [.. context.Resolution.TriggeringObjects.Select(subject => subject.OnTheBattlefield).OfType<object>()];

        internal override bool OnlyWhileACreature => false;

        internal override string InstructionWords(IRenderer renderer) => SaysThey ? "they" : "those creatures";

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            SaysThey ? "new Affected.DeclaredAttackers(SaysThey: true)" : "new Affected.DeclaredAttackers()";
    }
}
