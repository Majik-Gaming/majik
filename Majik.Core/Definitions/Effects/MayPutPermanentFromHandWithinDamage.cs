using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 400.2, 202.3e, 608.2d. Privately choose one permanent card whose mana value
    /// is at most the damage saved in this firing. The instruction puts that card onto the
    /// battlefield, with the normal entry and replacement rules (CR 303.4f–g, 614).</summary>
    public sealed record MayPutPermanentFromHandWithinDamage : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CheatIntoPlay;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.MayPutPermanentFromHandWithinDamage()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (you.HasLost || resolution.TriggeringAmount is not > 0) return;

            var cap = resolution.TriggeringAmount.Value;
            bool Eligible(Card card) => CurrentTypes.IsPermanentCard(card) && SpellManaValue.Of(card) <= cap;

            var hand = you.Zones.Hand;
            var allowed = hand.CardsView.OfType<Card>().Where(Eligible).ToDictionary(card => card, card => card.Ref);
            if (allowed.Count == 0) return;

            var answer = await resolution.Decisions.MayFromHandAsync(you, [.. allowed.Keys], Intent, resolution.Ct)
                .ConfigureAwait(false);
            if (you.HasLost || answer is not Card chosen || !allowed.TryGetValue(chosen, out var reference)
                || chosen.Ref != reference || chosen.Zone != ZoneType.Hand || !hand.CardsView.Contains(chosen)
                || !Eligible(chosen)) return;

            await ZoneService.PutOntoBattlefieldAsync(chosen, you, resolution).ConfigureAwait(false);
        }
    }
}
