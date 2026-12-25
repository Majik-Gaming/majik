using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 608.2g, 118.9. Offer one spell from the controller's current hand
    /// during resolution, with a limit on the mana value of the resulting spell.</summary>
    public sealed record CastFromHandForFree(int MaximumManaValue) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) => MaximumManaValue is >= 0 and < int.MaxValue
            ? $"new EffectDef.CastFromHandForFree({MaximumManaValue})"
            : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (you.HasLost || MaximumManaValue is < 0 or int.MaxValue
                || resolution.Game is not { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot }) return;

            var free = EffectCast.WithoutPaying(MaximumManaValue + 1);
            var allowed = you.Zones.Hand.CardsView.OfType<Card>()
                .Where(card => whyNot(you, card, free) is null).ToDictionary(card => card, card => card.Ref);
            if (allowed.Count == 0) return;

            var answer = await resolution.Decisions.MayCastFromHandAsync(
                you, resolution.Game, free, [.. allowed.Keys], BotIntent.CardAdvantage, resolution.Ct).ConfigureAwait(false);
            if (you.HasLost || answer is not Card chosen || !allowed.TryGetValue(chosen, out var reference)
                || chosen.Ref != reference || chosen.Zone != ZoneType.Hand) return;

            // The cast lists the ways again (ResolvingCasts), so one that became illegal meanwhile is not made.
            await cast(you, chosen, free, resolution.Ct).ConfigureAwait(false);
        }
    }
}
