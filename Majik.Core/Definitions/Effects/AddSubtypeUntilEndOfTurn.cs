using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 205.1b, 613.1d, 514.2: add a subtype in layer 4 until cleanup.
    /// The affected battlefield objects retain their other types.</summary>
    public sealed record AddSubtypeUntilEndOfTurn(Affected Who, CardSubtype Subtype) : EffectDef, IChangesAGroup
    {
        internal override string? SelfWords => Who.SelfWords;
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override string? SourceIn(DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } who
            ? writer.Using("Majik.Core.Cards.Types", $"new EffectDef.AddSubtypeUntilEndOfTurn({who}, CardSubtype.{Subtype})")
            : null;

        internal override ValueTask Resolve(EffectContext context) => Change(Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(group);

        private ValueTask Change(IReadOnlyList<object> group)
        {
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
                if (Affecting.Permanent(affected, Who) is { } permanent)
                    permanent.ActiveEffects!.Register(TypeEffects.AddSubtype(permanent, Subtype, untilEndOfTurn: true));
            return ValueTask.CompletedTask;
        }
    }
}
