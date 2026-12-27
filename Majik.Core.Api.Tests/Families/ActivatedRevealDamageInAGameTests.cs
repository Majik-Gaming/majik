using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using WholeCardGames = Majik.Core.Api.Tests.WholeCards.WholeCards;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(ActivatedRevealDamageFamily.FamilyName)]
public sealed partial class ActivatedRevealDamageInAGameTests
{
    internal const string Alexander = "Alexander, Ship's Fool";
    private const string FamilyId = "line." + ActivatedRevealDamageFamily.FamilyName;
    private const int Seed = 6603;

    [Fact]
    [SecondEffectCase]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task ThePrintedAbilityDamagesItsOnlyOpponentThroughHexproofAndPrevention()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]),
            new(Deck: ["Air Elemental", "Island"]));
        game.SetTurn(game.Bob);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        game.Place(game.Bob, "Leyline of Sanctity");
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
        var hits = game.Record<DamageDealtEvent>();
        var random = GameRandomRegistry.ForPublic(game.Alice);

        Assert.True(await Activate(game, game.Alice, source));
        Assert.True(source.IsTapped);
        Assert.False(await Activate(game, game.Alice, source));
        Assert.Empty(hits);
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(game.Bob, hit.TargetPlayer);
        Assert.Same(source, hit.SourceCard);
        Assert.Equal(3, hit.Amount);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.False(random.HasDrawn);
        Assert.Contains(game.Bob.Zones.Hand.CardsView, card => card.Name == "Air Elemental");
    }

    [Theory]
    [InlineData("Air Elemental")]
    [InlineData("Island")]
    public async Task FourSeatsSeeTheWholeBatchBeforeDrawsAndTiedMaximaCauseOneHit(string thirdTop)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]),
            new(Deck: ["Grizzly Bears", "Forest"]), new(Deck: [thirdTop, "Forest"]),
            dave: new(Deck: ["Air Elemental", "Forest"]), seed: Seed);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        var tops = game.Players.Select(p => p.Zones.Library.CardsView[0]).ToArray();
        var seen = new List<string>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            foreach (var viewer in game.Players)
            {
                Assert.All(tops, card => Assert.True(SeatCardView.Of(viewer, card).MayKnowFace));
                Assert.All(game.Players, p => Assert.False(SeatCardView.Of(viewer, p.Zones.Library.CardsView[1]).MayKnowFace));
                Assert.Equal(e.Card.Name, EventPayloadBuilder.Build(e, viewer).GetProperty("cardName").GetString());
            }
            seen.Add("reveal " + e.Card.Name);
        });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => seen.Add("draw " + e.Card.Name));
        var hits = game.Record<DamageDealtEvent>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => seen.Add("damage"));

        Assert.True(await Activate(game, game.Alice, source));
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(game.Players[1 + new GameRandom(Seed).Next(3)], hit.TargetPlayer);
        Assert.Equal(5, hit.Amount);
        Assert.Equal(tops.Select(card => "reveal " + card.Name)
            .Concat(tops.Select(card => "draw " + card.Name)).Append("damage"), seen);
        Assert.All(game.Players, p => Assert.False(SeatCardView.Of(game.Alice, p.Zones.Library.CardsView[0]).MayKnowFace));
    }

    [Theory]
    [InlineData("Fire // Ice", 4)]
    [InlineData("Wear // Tear", 3)]
    [InlineData("Valki, God of Lies // Tibalt, Cosmic Impostor", 2)]
    [InlineData("Stonecoil Serpent", 0)]
    [InlineData(null, 0)]
    [SecondEffectCase]
    public async Task LibraryCharacteristicsAndNoCardGiveTheRulesManaValue(string? top, int expected)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]),
            top is null ? new() : new(Deck: [top, "Forest"]), new(Deck: ["Island", "Island"]), seed: Seed);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        var hits = game.Record<DamageDealtEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var random = GameRandomRegistry.ForPublic(game.Alice);

        Assert.True(await Activate(game, game.Alice, source));
        await game.ResolveAsync();

        Assert.Equal(top is null ? 2 : 3, reveals.Count);
        Assert.Equal(top is null, game.Bob.HasLost);
        if (expected == 0) Assert.Empty(hits);
        else Assert.Equal(expected, Assert.Single(hits).Amount);
        Assert.Equal(expected > 0, random.HasDrawn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public async Task ACopyOrAnotherPaidActivationRevealsFreshTopsAndGetsItsOwnOpponent(bool copy)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]),
            new(Deck: ["Air Elemental", "Forest"]), new(Deck: ["Forest", "Grizzly Bears"]),
            dave: new(Deck: ["Forest", "Forest"]), seed: Seed);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        var hits = game.Record<DamageDealtEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var random = new GameRandom(Seed);

        Assert.True(await Activate(game, game.Alice, source));
        if (copy)
        {
            using var scope = game.Game.EnterScope();
            OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
                game.Alice, game.Services.EventBus);
        }
        else
        {
            await game.ResolveAsync();
            var helper = (Permanent)game.Place(game.Alice, "Seeker of Skybreak");
            var untap = Assert.Single(helper.Abilities.OfType<ActivatedAbility>());
            Assert.True(await game.ActivateAsync(game.Alice, untap, source));
            await game.ResolveAsync();
            Assert.False(source.IsTapped);
            Assert.True(await Activate(game, game.Alice, source));
        }

        await game.ResolveAsync();

        Assert.Equal([5, 2], hits.Select(hit => hit.Amount));
        Assert.Equal(new[] { game.Players[1 + random.Next(3)], game.Players[1 + random.Next(3)] },
            hits.Select(hit => hit.TargetPlayer));
        Assert.All(hits, hit => Assert.Same(source, hit.SourceCard));
        Assert.Equal(8, reveals.Count);
        Assert.True(source.IsTapped);
    }

    [Fact]
    public async Task ACounteredAbilityStillPaysTheTapAndRevealsNothing()
    {
        using var game = new TestGame(new(Deck: ["Forest"]), new(Deck: ["Air Elemental"]));
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        var reveals = game.Record<CardRevealedEvent>();
        Assert.True(await Activate(game, game.Alice, source));
        await ScenarioKit.Cast(game, game.Bob, "Disallow", "1UU",
            Assert.Single(game.Services.Stack.TargetableOnStack()));
        await game.ResolveAsync();

        Assert.True(source.IsTapped);
        Assert.Empty(reveals);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task AChangedControllerUsesTheirOwnOpponentsAndALostSourceKeepsLifelink()
    {
        using var game = new TestGame(new(Deck: ["Forest"]), new(Deck: ["Forest"]), new(Deck: ["Air Elemental"]), seed: Seed);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Lifelink"));
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Deathtouch"));
        var original = source.Ref;
        DamageIntent? damage = null;
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) =>
            {
                damage = intent;
                return false;
            }, (intent, _) => intent));
        var hits = game.Record<DamageDealtEvent>();

        Assert.True(await Activate(game, game.Bob, source));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.NotSame(game.Bob, hit.TargetPlayer);
        Assert.Equal(5, hit.Amount);
        Assert.Equal(source.InstanceId, hit.SourceInstanceId);
        Assert.Equal(original, damage?.SourceInfo?.Object);
        Assert.True(damage?.SourceInfo?.Deathtouch);
        Assert.Contains(ManaColor.Red, damage!.SourceColors);
        Assert.Contains(ManaColor.White, damage.SourceColors);
        Assert.Equal(25, game.Bob.LifeTotal);
        Assert.Equal(35, game.Alice.LifeTotal + game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCompleteCardPassesProductionAdmission(int seats) =>
        Assert.Empty(CardPlayability.RefusedIn([Alexander], EmbeddedCardRepository.Shared, seats));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryPrintedLinePlaysWithTheCompleteCard(int seats)
    {
        if (seats == 4)
            await WholeCardGames.PlayAtFourSeats(Alexander);
        else
        {
            await new CharacteristicsInAGameTests().EveryCard_HasItsPrintedCharacteristics_AndCost(Alexander);
            Assert.Equal(2, (await WholeCardGames.Play(Alexander)).ByFamily);
        }
    }

    private static Task<bool> Activate(TestGame game, Player controller, Permanent source)
    {
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.Empty(ability.TargetRequests);
        return game.ActivateAsync(controller, ability);
    }
}
