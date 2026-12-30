using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[Who] becomes an artifact in addition to its other types until end of turn" (CR 205.1b): a layer 4 effect
    /// (CR 613.1d) that ends in cleanup (CR 514.2). The permanent keeps every type, subtype and ability it has.</summary>
    public sealed record GainTypeUntilEndOfTurn(Affected Who, CardType Type) : EffectDef, IChangesAGroup
    {
        internal override string? SelfWords => Who.SelfWords;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } who
            ? writer.Using("Majik.Core.Cards.Types", $"new EffectDef.GainTypeUntilEndOfTurn({who}, CardType.{Type})")
            : null;

        internal override ValueTask Resolve(EffectContext context) => Change(Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(group);

        private ValueTask Change(IReadOnlyList<object> group)
        {
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
                if (Affecting.Permanent(affected, Who) is { } permanent)
                    permanent.ActiveEffects!.Register(TypeEffects.AddType(permanent, Type, untilEndOfTurn: true));
            return ValueTask.CompletedTask;
        }
    }
}
