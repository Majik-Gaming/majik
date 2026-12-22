using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may put a (kind of card) from your hand onto the battlefield" (CR 400.2, 608.2d): the controller
    /// privately chooses one card of that kind, within the mana value bound if there is one (CR 202.3, X is 0 in a hand), and
    /// the instruction puts it onto the battlefield with the normal entry and replacement rules (CR 303.4f, 614). The one
    /// node for this choice: a line that says more about the entry adds a field here.</summary>
    /// <param name="What">The kind of card, read from its characteristics in the hand.</param>
    /// <param name="MaximumManaValue">"With mana value ... or less", read once as the instruction begins; null when the
    /// line states no bound.</param>
    public sealed record MayPutFromHand(CostSpellFilter What, QuantityDef? MaximumManaValue = null) : EffectDef
    {
        /// <summary>The entry records the ability that made it, for a trigger that says "unless it was put onto the
        /// battlefield with this ability".</summary>
        public bool StampsEntry { get; init; }

        internal override BotIntent Intent => BotIntent.CheatIntoPlay;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (SpellCostReductionFamily.SourceOf(What, writer.Namespaces) is not { } what) return null;
            var stamps = StampsEntry ? " { StampsEntry = true }" : "";
            if (MaximumManaValue is null) return $"new EffectDef.MayPutFromHand({what}){stamps}";
            return MaximumManaValue.SourceIn(writer) is { } bound
                ? $"new EffectDef.MayPutFromHand({what}, {bound}){stamps}" : null;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (you.HasLost) return;

            var cap = MaximumManaValue?.Evaluate(context);
            bool Eligible(Card card)
            {
                IReadOnlySet<ManaColor>? colors = null;
                return What.Matches(card, ref colors) && (cap is null || SpellManaValue.Of(card) <= cap);
            }

            var hand = you.Zones.Hand;
            var allowed = hand.CardsView.OfType<Card>().Where(Eligible).ToDictionary(card => card, card => card.Ref);
            if (allowed.Count == 0) return;

            var answer = await resolution.Decisions.MayFromHandAsync(you, [.. allowed.Keys], Intent, resolution.Ct)
                .ConfigureAwait(false);
            if (you.HasLost || answer is not Card chosen || !allowed.TryGetValue(chosen, out var reference)
                || chosen.Ref != reference || chosen.Zone != ZoneType.Hand || !hand.CardsView.Contains(chosen)
                || !Eligible(chosen)) return;

            // CR 603.3a, 707.10: "this ability" is the source object and its copy effect, whoever controls the firing.
            var entry = StampsEntry && resolution.SourceObject is { } source
                ? ZoneService.PutOntoBattlefieldWithAsync(chosen, you, resolution, new(source, resolution.CopyEffect))
                : ZoneService.PutOntoBattlefieldAsync(chosen, you, resolution);
            await entry.ConfigureAwait(false);
        }
    }
}
