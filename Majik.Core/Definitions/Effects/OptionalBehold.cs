using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 118.12, 701.4: the ability's controller may behold the named quality
    /// during resolution. The following instruction runs only when the payment succeeds.</summary>
    public sealed record OptionalBehold(BeholdQuality Quality, string Benefit, BotIntent BenefitIntent, EffectDef Then) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;

        internal override IEnumerable<LinkDef> Links => Then.Links;
        internal override BotIntent Intent => BenefitIntent | Then.Intent;
        internal override string? SelfWords => Then.SelfWords;
        internal override bool ReadsAnnouncedX => Then.ReadsAnnouncedX;
        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then.CausesWatchedAction(trigger);

        internal override bool ContainsModalChoice => Then.ContainsModalChoice;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (await Behold.MayAsync(context.Resolution, context.Controller, Quality, Benefit, Intent).ConfigureAwait(false) is not null)
                await Then.Resolve(context).ConfigureAwait(false);
        }
    }
}
