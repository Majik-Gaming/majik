using FluentAssertions;
using Majik.Bot.Decks;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ActivatedFlyingSweepFamily.FamilyName)]
public sealed partial class ActivatedFlyingSweepInAGameTests
{
    private const string Harbinger = "Harbinger of the Hunt";
    private const string Scourge = "Scourge of Kher Ridges";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    [Theory]
    [InlineData(Harbinger)]
    [InlineData(Scourge)]
    [Validates(Harbinger, 1)]
    [Validates(Scourge, 1)]
    public Task FlyingLetsTheDragonAttackOverGroundedBlockers(string card) =>
        CombatKeywordLinesInAGameTests.Plays(card, "flying");

    [Theory]
    [InlineData(Harbinger, "2R", 1)]
    [InlineData(Scourge, "1R", 2)]
    [Validates(Harbinger, 2)]
    [Validates(Scourge, 2)]
    public async Task TheGroundSweepHitsEachCreatureWithoutFlyingIncludingTheSourceIfGrounded(string card, string cost, int damage)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, card);
        var grounded = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        var flyer = (Permanent)game.Place(game.Carol, "Serra Angel");
        var lifted = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var noncreature = (Permanent)game.Place(game.Bob, "Sol Ring");
        var hits = game.Record<DamageDealtEvent>();

        var (groundSweep, _) = Abilities(source);
        Assert.False(await game.ActivateAsync(game.Alice, groundSweep));
        game.AddMana(game.Alice, cost);
        Assert.True(await game.ActivateAsync(game.Alice, groundSweep));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Empty(hits);

        game.Services.Effects.Register(AbilityEffects.Grant(lifted, "Flying"));
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Lifelink"));
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(source, "Flying"));
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(flyer, "Flying"));
        await game.ResolveAsync();

        CheckHits(hits, source, damage, source, grounded, flyer);
        Assert.Equal(20 + 3 * damage, game.Alice.LifeTotal);
        Assert.Equal(0, noncreature.MarkedDamage);
        Assert.Equal(0, lifted.MarkedDamage);
    }

    [Theory]
    [InlineData(Harbinger, "2G", 1)]
    [InlineData(Scourge, "5R", 6)]
    [Validates(Harbinger, 3)]
    [Validates(Scourge, 3)]
    public async Task TheFlyingSweepHitsEachOtherCreatureWithFlyingAcrossFourSeats(string card, string cost, int damage)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, card);
        var friendly = (Permanent)game.Place(game.Alice, "Ancient Silver Dragon");
        var grounded = (Permanent)game.Place(game.Bob, "Serra Angel");
        var lifted = (Permanent)game.Place(game.Carol, "Ghalta, Primal Hunger");
        var flyingNoncreature = (Permanent)game.Place(game.Players[3], "Ornithopter");
        var hits = game.Record<DamageDealtEvent>();

        var (_, flyingSweep) = Abilities(source);
        game.AddMana(game.Alice, cost);
        Assert.True(await game.ActivateAsync(game.Alice, flyingSweep));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Empty(hits);

        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(grounded, "Flying"));
        game.Services.Effects.Register(AbilityEffects.Grant(lifted, "Flying"));
        game.Services.Effects.Register(TypeEffects.NotACreature(flyingNoncreature));
        await game.ResolveAsync();

        CheckHits(hits, source, damage, friendly, lifted);
        Assert.Equal(0, source.MarkedDamage);
        Assert.Equal(0, grounded.MarkedDamage);
    }

    [Theory]
    [InlineData(Harbinger)]
    [InlineData(Scourge)]
    public void BothPrintedActivationsRoundTripWithoutTargetsOrExtraText(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new ActivatedFlyingSweepFamily();
        var lines = PrintedLines.Of(card).Where(line => line.Number is 2 or 3).ToArray();
        Assert.Equal(2, lines.Length);
        foreach (var line in lines)
        {
            var reading = Assert.IsType<LineReading>(family.Read(card, line));
            Assert.Equal(line.RecordText, family.TryRender(reading));
            Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
            Assert.Null(family.Read(card, line.RecordText + " Draw a card."));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void BothCompleteCardsPassProductionAdmission(int seats) =>
        Assert.Empty(CardPlayability.RefusedIn([Harbinger, Scourge], EmbeddedCardRepository.Shared, seats));

    private static (ActivatedAbility GroundSweep, ActivatedAbility FlyingSweep) Abilities(Permanent source)
    {
        var abilities = source.Abilities.OfType<ActivatedAbility>().ToArray();
        Assert.Equal(2, abilities.Length);
        Assert.All(abilities, ability => Assert.Empty(ability.TargetRequests));
        return (abilities[0], abilities[1]);
    }

    private static void CheckHits(IEnumerable<DamageDealtEvent> hits, Permanent source, int damage, params Permanent[] recipients)
    {
        hits.Select(hit => hit.TargetCard).Should().BeEquivalentTo(recipients);
        hits.Should().OnlyContain(hit => hit.SourceCard == source && hit.Amount == damage);
        Assert.All(recipients, recipient => Assert.Equal(damage, recipient.MarkedDamage));
    }
}
