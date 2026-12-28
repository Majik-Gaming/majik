using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may reselect which player or permanent [attacking creature] is attacking" (CR 508.7), "you may"
    /// asked for each creature in turn of the resolving ability's controller.</summary>
    public sealed record ReselectAttack(Affected Who) : EffectDef
    {
        internal static readonly Selector AttackingCreature =
            Selector.Permanents(ObjectFilter.Attacking & ObjectFilter.Is(CardType.Creature));
        internal static readonly Affected.Each AllAttackers = new(AttackingCreature, distributive: true);

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.ReselectAttack({who})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var chooser = context.Controller;
            if (CombatStatus.Of(chooser) is not { } combat) return;
            var offers = new AttackReselection.Offers(combat, chooser);
            var attackers = Who == AllAttackers ? offers.AllAttackers() : Who.Resolve(context).OfType<Permanent>()
                .Select(card => new AttackReselection.Candidate(card, card.Ref)).ToArray();
            foreach (var attacker in attackers)
            {
                if (chooser.HasLost) break;
                await offers.OfferAsync(context.Resolution, attacker).ConfigureAwait(false);
            }
        }
    }
}
