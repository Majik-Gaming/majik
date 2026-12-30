using Majik.Core.Abilities;
using Majik.Core.CardData.SpellTemplates.Templates.Bespoke;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public enum HandCardGoes
{
    Discard,
    Exile,
    ExileInSeparateSentence,
}

public abstract partial record EffectDef
{
    /// <summary>The targeted player reveals their entire hand. The controller chooses one eligible card to
    /// discard or exile (CR 608.2b, 608.2d, 701.9a, 701.20a, 701.13a).</summary>
    public sealed record ChooseFromRevealedHand(int Slot, ObjectFilter Quality, HandCardGoes To) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.HandHate;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Filter(Quality) is { } quality
                ? $"new EffectDef.ChooseFromRevealedHand({DefinitionLiterals.Number(Slot)}, {quality}, HandCardGoes.{To})"
                : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Slot) is not Player { HasLost: false } player) return;
            var resolution = context.Resolution;
            var bus = ResolvingGame.EventBus(resolution, null);
            using var showing = RevealHelper.RevealHand(bus, player, context.SourceName);
            var hand = player.Zones.Hand.GetCards().ToArray();
            var scope = context.Scope;
            var candidates = hand.OfType<Card>().Where(card => LiveDefinition.Matches(Quality, scope, card))
                .ToDictionary(card => (ICard)card, card => card.Ref);
            var action = To == HandCardGoes.Discard ? "discard" : "exile";
            var pick = await RevealAndChoose.ChooseAmongRevealedAsync(resolution, context.Controller, hand,
                candidates.Keys.ToArray(), optional: false, $"{context.SourceName}: choose a card to {action}", Intent)
                .ConfigureAwait(false);
            resolution.Ct.ThrowIfCancellationRequested();
            // CR 400.7, 800.4a. A choice applies to the same card in the same player's hand.
            if (context.Controller.HasLost || player.HasLost || pick is not Card { Zone: ZoneType.Hand } chosen
                || !candidates.TryGetValue(pick, out var reference) || chosen.Ref != reference) return;
            if (To == HandCardGoes.Discard)
                Fx.DiscardCard(player, chosen, wasCost: false, bus, source: context.SourceCard);
            else
                await Fx.MoveToExileAsync(chosen, resolution).ConfigureAwait(false);
        }
    }
}
