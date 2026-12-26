using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may reselect which player or permanent [attacking creature] is attacking" (CR 508.7), "you may"
    /// asked for each creature in turn of the resolving ability's controller.</summary>
    public sealed record ReselectAttack(Affected Who) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.ReselectAttack({who})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            foreach (var creature in Who.Resolve(context).OfType<Permanent>().ToList())
                await AttackReselection.OfferAsync(context.Resolution, context.Controller, creature).ConfigureAwait(false);
        }
    }
}
