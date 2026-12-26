using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 603.6a, 613.1f and 613.4c — a basic-land search and delirium-dependent vigilance and modifier.</summary>
[CardName("Spineseeker Centipede")]
public static class SpineseekerCentipedeFactory
{
    public const string CardName = "Spineseeker Centipede";
    public const int DeliriumThreshold = 4;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource("spineseeker-centipede");

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(new PowerToughnessModifier(
            static ctx => IsDeliriumActive(ctx.You) ? 1 : 0,
            static ctx => IsDeliriumActive(ctx.You) ? 2 : 0)
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });

        Permanent source = card;
        var search = new Effect("Search for a basic land", async ctx =>
            await LibrarySearch.RevealToHandAndShuffleAsync(ctx, ctx.You(ctx.Source ?? source),
                static card => CurrentCharacteristics.HasType(card, CardType.Land) && CurrentCharacteristics.HasSupertype(card, CardSupertype.Basic),
                "basic land card to put into your hand", CardName, "spineseeker-centipede").ConfigureAwait(false));
        card.AddAbility(new TriggeredAbility(card, owner, Triggers.OnEnterBattlefieldSelf(card),
            effects: [search], activeZones: [ZoneType.Battlefield]));

        card.AddAbility(new ConditionalSelfGrant(
            new KeywordAbility("Vigilance", card, owner), static source => source.Controller is { } controller && IsDeliriumActive(controller),
            keyword: null, "Delirium — This creature gets +1/+2 and has vigilance as long as there are four or more card types among cards in your graveyard.", "Vigilance"));
        return card;
    }

    public static bool IsDeliriumActive(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return Majik.Core.Rules.CardTypeCount.Distinct(
            controller.Zones.Graveyard.GetCards()) >= DeliriumThreshold;
    }
}
