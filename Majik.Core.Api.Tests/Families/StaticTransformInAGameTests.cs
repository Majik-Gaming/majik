using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.CardText;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class StaticTransformInAGameTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task TheAttachmentTimestampOrdersTypesAndAbilities(int seats, bool frogFirst)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: seat, bob: seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var host = (Permanent)game.Place(game.Bob, "Hope of Ghirapur");
        var frog = "Enchanted creature loses all abilities and is a blue Frog creature with base power and toughness 1/1.";
        var knight = "Enchanted creature gets +2/+2, has first strike, and is a Knight in addition to its other types.";

        var first = await Attach(game, host, frogFirst ? frog : knight);
        var second = await Attach(game, host, frogFirst ? knight : frog);

        Assert.True(CurrentCharacteristics.HasSubtype(host, CardSubtype.Frog));
        Assert.Equal(frogFirst, CurrentCharacteristics.HasSubtype(host, CardSubtype.Knight));
        Assert.False(CurrentCharacteristics.HasType(host, CardType.Artifact)); // CR 205.1a: “Frog creature” sets the card type too.
        Assert.True(host.HasEffectiveSupertype(CardSupertype.Legendary));
        Assert.Equal(ManaColor.Blue, Assert.Single(game.Services.Effects.EffectiveColors(host)));
        Assert.Equal(frogFirst, host.HasEffectiveKeyword("First strike"));
        Assert.False(host.HasEffectiveKeyword("Flying"));
        Assert.Equal((3, 3), (host.GetEffectivePower(), host.GetEffectiveToughness()));

        ScenarioKit.Leave(game, second);
        Assert.Equal(frogFirst, CurrentCharacteristics.HasSubtype(host, CardSubtype.Frog));
        Assert.Equal(!frogFirst, host.HasEffectiveKeyword("First strike"));
        ScenarioKit.Leave(game, first);
        Assert.True(CurrentCharacteristics.HasType(host, CardType.Artifact));
        Assert.True(host.HasEffectiveKeyword("Flying"));
        Assert.Equal((1, 1), (host.GetEffectivePower(), host.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKeywordCounterAndAnAttachmentUseTheirOwnTimestamps(bool counterFirst)
    {
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (counterFirst) CountersService.Add(host, CounterType.Flying);
        var aura = await Attach(game, host, "Enchanted creature loses flying.");
        if (!counterFirst) CountersService.Add(host, CounterType.Flying);
        Assert.Equal(!counterFirst, host.HasEffectiveKeyword("Flying"));
        ScenarioKit.Leave(game, aura);
        Assert.True(host.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData("Enchanted creature has base power and toughness 0/4, has defender, and loses all other abilities.")]
    [InlineData("Enchanted creature loses all other abilities, has defender, and has base power and toughness 0/4.")]
    public async Task TheGiftOutlivesTheLossWhateverThePrintedOrder(string line)
    {
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Bob, "Serra Angel");
        await Attach(game, host, line);
        Assert.True(host.HasEffectiveKeyword("Defender")); // CR 613.1f
        Assert.False(host.HasEffectiveKeyword("Flying"));
        Assert.Equal((0, 4), (host.GetEffectivePower(), host.GetEffectiveToughness()));
    }

    [Fact]
    public void ALinkedAttachmentThatWouldTakeItsOwnGiftOrLackASizeIsRefused()
    {
        LayerPart loss = new LayerPart.Abilities(AbilityChange.RemoveAll);
        LayerPart gift = new LayerPart.Abilities(AbilityChange.AddKeywords(["Defender"]));
        LayerPart frog = new LayerPart.Type(TypeChange.SetCreatureForm(CardSubtype.Frog));
        LayerPart size = new LayerPart.PtSet(PtFormula.Of(1, 1));
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Bob, "Serra Angel");

        void Enter(params LayerPart[] parts)
        {
            var aura = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Enchantment("Pacifism", "{W}")
                .WithSubtype(CardSubtype.Aura).WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
                .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, parts))).Build(), game.Alice), ZoneType.Hand);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(host));
        }

        Assert.Throws<NotSupportedException>(() => Enter(gift, loss));
        Assert.Throws<NotSupportedException>(() => Enter(frog));
        Enter(frog, loss, gift, size);
        Assert.True(host.HasEffectiveKeyword("Defender"));
        Assert.Equal((1, 1), (host.GetEffectivePower(), host.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData("Enchanted creature loses flying.")]
    [InlineData("Enchanted creature gets -2/-0 and loses all abilities.")]
    [InlineData("Formidable — Enchanted creature has base power and toughness 0/4, has defender, and loses all other abilities.")]
    [InlineData("Enchanted creature is a Turtle with base power and toughness 0/1. It can't attack and loses all abilities.")]
    public void TheReadingRoundTripsAndRefusesAnUnknownRider(string line)
    {
        var family = new AttachedLayerTransformationFamily();
        CardEntity Card(string printed) => new()
        {
            Name = "Renamed Aura", Layout = "normal", TypeLine = "Enchantment — Aura", OracleText = "Enchant creature\n" + printed,
        };
        var reading = Assert.IsType<LineReading>(family.Read(Card(line), line));
        Assert.Equal(line, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), Card(line)));
        var longer = line[..^1] + " and draws a card.";
        Assert.Null(family.Read(Card(longer), longer));
    }

    private static async Task<Permanent> Attach(TestGame game, Permanent host, string line)
    {
        const string name = "Pacifism";
        var card = new CardEntity { Name = name, Layout = "normal", TypeLine = "Enchantment — Aura", OracleText = "Enchant creature\n" + line };
        var family = new AttachedLayerTransformationFamily();
        var definition = CardDefinition.Enchantment(name, "{W}").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        if (family.Read(card, line) is { } reading && family.Define(reading) is { } abilities)
            foreach (var ability in abilities) definition.WithAbility(ability);

        var aura = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        await game.CastAsync(game.Alice, aura, host);
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        return aura;
    }
}
