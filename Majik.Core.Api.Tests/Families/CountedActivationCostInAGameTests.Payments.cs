using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedActivationCostInAGameTests
{
    [Theory]
    [InlineData(0, "5U", "{5}{U}")]
    [InlineData(1, "4U", "{4}{U}")]
    [InlineData(3, "2U", "{2}{U}")]
    [InlineData(5, "U", "{U}")]
    [InlineData(8, "U", "{U}")]
    public async Task OnlyOtherArtifactsReduceTheGenericPart(int artifacts, string payable, string price)
    {
        using var game = Position(4);
        var source = Put(game, Logbook);
        for (var i = 0; i < artifacts; i++) Put(game, i == 0 ? Logbook : "Ornithopter");
        game.Place(game.Bob, "Ornithopter");
        game.Place(game.Carol, "Ornithopter");
        game.Place(game.Game.PlayersAsSetUp[3], "Ornithopter");
        var ability = Ability(source);
        game.SetTurn(game.Bob, StepStateType.End);
        if (artifacts >= 5)
        {
            Assert.False(Offered(game, game.Alice, ability));
            Assert.False(await game.ActivateAsync(game.Alice, ability));
        }
        game.AddMana(game.Alice, payable);
        Assert.True(Offered(game, game.Alice, ability));
        Assert.Equal(price, ActivationLegality.PreviewManaCost(ability, game.Alice).ToBraceString());
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(source.IsTapped);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Equal(0, game.Alice.Zones.Hand.Count);
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task ArtifactTokensAndCurrentTypesCountForTheCurrentController()
    {
        using var game = Position(4);
        var source = Put(game, Logbook);
        var thopter = Put(game, "Ornithopter");
        var token = Assert.Single(TokenFactory.CreateCopies(thopter, game.Bob, zones: game.Services.Zones));
        Assert.True(token.IsToken);
        Assert.True(token.IsEffectivelyCreature());
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Artifact));
        Assert.False(land.IsEffectivelyCreature());
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.SetTurn(game.Bob);

        // CR 109.5, 611.3a. Bob has two other artifacts, including the token and the changed land.
        game.AddMana(game.Bob, "3U");
        var ability = Ability(source);
        Assert.True(Offered(game, game.Bob, ability));
        Assert.False(Offered(game, game.Alice, ability));
        Assert.Equal("{3}{U}", ActivationLegality.PreviewManaCost(ability, game.Bob).ToBraceString());
        Assert.True(await game.ActivateAsync(game.Bob, ability));
        await game.ResolveAsync();
        Assert.Equal(1, game.Bob.Zones.Hand.Count);
        Assert.Equal(0, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task SacrificingAnArtifactForManaKeepsTheLockedPrice()
    {
        using var game = Position(2);
        var source = Put(game, Logbook);
        var petal = Put(game, "Lotus Petal");
        for (var i = 0; i < 4; i++) Put(game, "Ornithopter");
        game.Script(game.Alice).QueueManaFrom(petal);
        var receipts = game.Record<CostsPaidEvent>();
        var ability = Ability(source);
        Assert.True(Offered(game, game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal("{U}", Assert.Single(game.Script(game.Alice).PaymentsAsked).Cost.Mana.ToBraceString());
        Assert.Equal(ZoneType.Graveyard, petal.Zone);
        // CR 601.2f. With the Petal gone the count is four, and the price paid is still the locked one.
        Assert.Equal("{1}{U}", ActivationLegality.PreviewManaCost(ability, game.Alice).ToBraceString());
        Assert.Equal("{U}", Assert.Single(Assert.Single(receipts).Costs.OfType<ManaCostCost>()).Cost.ToBraceString());
        Assert.Equal(0, game.Alice.ManaPool.Total);
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task CancellingThenLosingAnArtifactChangesTheNextPrice()
    {
        using var game = Position(4);
        var source = Put(game, Logbook);
        for (var i = 0; i < 4; i++) Put(game, "Ornithopter");
        var last = Put(game, "Ornithopter");
        var ability = Ability(source);
        var island = Put(game, "Island");
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.ActivateAsync(game.Alice, ability));
        Assert.False(source.IsTapped);
        Assert.False(island.IsTapped);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Equal(0, game.Services.Stack.Count);

        game.Leave(last, ZoneType.Graveyard);
        Assert.False(Offered(game, game.Alice, ability));
        Assert.False(await game.ActivateAsync(game.Alice, ability));
        game.AddMana(game.Alice, "1");
        Assert.True(Offered(game, game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(new[] { "{U}", "{1}{U}" },
            game.Script(game.Alice).PaymentsAsked.Select(request => request.Cost.Mana.ToBraceString()));
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task ACopyUsesItsOwnControllerAndAnAbilityOnTheStackSurvivesItsSource()
    {
        using var game = Position(4);
        var original = Put(game, Logbook);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, zones: game.Services.Zones));
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Ornithopter");
        game.Services.Effects.Register(AbilityEffects.LoseAll(original));
        Assert.Empty(original.EffectiveAbilities.OfType<IActivatedAbility>());
        var ability = Ability(copy);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "2U");
        Assert.True(Offered(game, game.Bob, ability));
        Assert.True(await game.ActivateAsync(game.Bob, ability));
        Assert.True(copy.IsTapped);
        game.Leave(copy, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(1, game.Bob.Zones.Hand.Count);
    }

    [Fact]
    public async Task TheReturnedSourceStartsUntappedAndPricesAgainstTheNewBoard()
    {
        using var game = Position(2);
        var source = Put(game, Logbook);
        for (var i = 0; i < 4; i++) Put(game, "Ornithopter");
        var last = Put(game, "Ornithopter");
        game.AddMana(game.Alice, "U");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(source)));

        // CR 400.7, 113.7a. The old activation draws even though its source changes objects.
        var objectBefore = source.Ref;
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield, game.Alice);
        game.Leave(last, ZoneType.Graveyard);
        Assert.NotEqual(objectBefore, source.Ref);
        Assert.False(source.IsTapped);
        game.AddMana(game.Alice, "U");
        Assert.False(Offered(game, game.Alice, Ability(source)));
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public void GenericManaAddedToThePriceIsIncludedBeforeReduction()
    {
        using var game = Position(2);
        var source = Put(game, Logbook);
        for (var i = 0; i < 6; i++) Put(game, "Ornithopter");
        var what = Activatable.Of(Ability(source));
        // The activation pipeline currently has no source of global taxes. Supply the added cost at the total step.
        var total = ActivationTotal.Of(what, [.. what.Costs, new ManaCostCost(ManaCost.Parse("{2}"))], game.Alice, []);
        Assert.Equal("{1}{U}", total.Mana.ToBraceString());
    }

    [Fact]
    public async Task TheNumberOnTheLineAppliesToEachMatchingObject()
    {
        const string name = "Counted cost fixture";
        const string line = "{5}{U}, {T}: Draw a card. This ability costs {2} less to activate for each other artifact you control.";
        using var game = Position(2);
        var printing = new CardEntity { Name = name, Layout = "normal", TypeLine = "Artifact", ManaCost = "{3}", OracleText = line };
        var family = new SimpleActivationFamily();
        var frame = family.Define(family.Read(printing, line)!)!.Value.Single();
        var definition = CardDefinition.Artifact(name, "{3}").WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        Put(game, "Ornithopter");
        Put(game, "Ornithopter");
        game.AddMana(game.Alice, "1U");
        var ability = Ability(source);
        Assert.True(Offered(game, game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(source.IsTapped);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task TheBotUsesTheDrawWithExactlyItsReducedMana()
    {
        using var game = Position(2);
        var source = Put(game, Logbook);
        for (var i = 0; i < 3; i++) Put(game, "Ornithopter");
        game.SetTurn(game.Bob, StepStateType.End);
        game.AddMana(game.Alice, "2U");
        // The heuristic holds selection sinks for the opponent's end step.
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, BotSeat.ConfigFor("Default", seed: 82, "heuristic")));
        await game.ResolveAsync();
        Assert.True(source.IsTapped);
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
        Assert.Equal(0, game.Alice.ManaPool.Total);
    }

    [Fact]
    public async Task TheBotTakesADrawThatHasBecomeFreeOnItsOwnTurn()
    {
        using var game = Position(2);
        var source = Put(game, "Waterbending Scroll");
        for (var i = 0; i < 6; i++) Put(game, "Island").Tap();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, BotSeat.ConfigFor("Default", seed: 82, "heuristic")));
        // A draw that costs mana waits for the opponent's end step. Six Islands leave nothing to pay (CR 118.7a).
        await game.ResolveAsync();
        Assert.True(source.IsTapped);
        // The Island it draws may be played at once, so the library shows the draw.
        Assert.Equal(1, game.Alice.Zones.Library.Count);
    }

    private static TestGame Position(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        foreach (var player in game.Players)
        {
            game.Place(player, "Island", ZoneType.Library);
            game.Place(player, "Island", ZoneType.Library);
        }
        return game;
    }

    private static Permanent Put(TestGame game, string card) => (Permanent)game.Place(game.Alice, card);
    private static ActivatedAbility Ability(Permanent source) => Assert.Single(source.Abilities.OfType<ActivatedAbility>());
    private static bool Offered(TestGame game, Player player, ActivatedAbility ability) =>
        Majik.Core.Api.PriorityLegalActions.Build(game.Context(player), game.Services.Effects)
            .ActivatableAbilities.Any(option => option.AbilityId == ability.Id);
}
