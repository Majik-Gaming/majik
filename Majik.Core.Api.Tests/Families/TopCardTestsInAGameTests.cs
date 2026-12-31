using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Players.Agents;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Exercises library visibility, replacements, special mana values and both bot policies with the printed cards.")]
public sealed class TopCardTestsInAGameTests
{
    [Theory]
    [InlineData(2, "Air Elemental", 5)]
    [InlineData(4, "Air Elemental", 5)]
    [InlineData(2, "Fire // Ice", 4)]
    [InlineData(4, "Everflowing Chalice", 0)]
    [InlineData(4, "Bala Ged Recovery // Bala Ged Sanctuary", 3)]
    [InlineData(2, null, 0)]
    [InlineData(4, null, 0)]
    public async Task UpkeepRevealsAndPutsBeforeLosingLife(int seats, string? name, int manaValue)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        PutCard(game, "Dark Confidant");
        var top = name is null ? null : game.Place(game.Alice, name, ZoneType.Library);
        var before = game.Alice.LifeTotal;
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ => Assert.Equal(ZoneType.Hand, top?.Zone));

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(before - manaValue, game.Alice.LifeTotal);
        Assert.Empty(draws);
        Assert.True(game.Alice.IsInGame);
        if (top is null) Assert.Empty(reveals);
        else
        {
            Assert.Same(top, Assert.Single(reveals).Card);
            Assert.Equal(ZoneType.Hand, top.Zone);
        }
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task APrivateMatchCanBeTakenOrPutOnTheBottom(int seats, bool take)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        PutCard(game, "Cabaretti Ascendancy");
        var top = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var next = game.Place(game.Alice, "Island", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(offered =>
        {
            Assert.Same(top, Assert.Single(offered));
            Assert.True(SeatCardView.Of(game.Alice, top).MayKnowFace);
            Assert.All(game.Players.Skip(1), player => Assert.False(SeatCardView.Of(player, top).MayKnowFace));
            return take ? top : null;
        });
        if (!take) script.QueueLibraryPick(offered => Assert.Single(offered));

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(take ? [next] : new[] { next, top }, game.Alice.Zones.Library.CardsView);
        Assert.Equal(take ? [top] : [], reveals.Where(reveal => reveal.Viewers is null).Select(reveal => reveal.Card));
        Assert.Equal(take ? ZoneType.Hand : ZoneType.Library, top.Zone);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task KinshipMakesSeparateChoicesToLookAndReveal(int seats, bool look, bool reveal)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        PutCard(game, "Ink Dissolver");
        var top = game.Place(game.Alice, "Merfolk Looter", ZoneType.Library);
        foreach (var opponent in game.Players.Skip(1))
            for (var i = 0; i < 4; i++) game.Place(opponent, "Forest", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var script = game.Script(game.Alice);
        script.QueueYesNo(look);
        script.QueueLibraryPick(offered =>
        {
            Assert.Same(top, Assert.Single(offered));
            Assert.True(SeatCardView.Of(game.Alice, top).MayKnowFace);
            Assert.All(game.Players.Skip(1), player => Assert.False(SeatCardView.Of(player, top).MayKnowFace));
            return reveal ? top : null;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(look ? 1 : 0, script.LibraryPicksSeen.Count);
        Assert.Equal(reveal ? [top] : [], reveals.Where(e => e.Viewers is null).Select(e => e.Card));
        Assert.Equal(ZoneType.Library, top.Zone);
        Assert.Equal(look, SeatCardView.Of(game.Alice, top).MayKnowFace);
        if (!reveal)
            Assert.All(game.Players.Skip(1), player => Assert.False(SeatCardView.Of(player, top).MayKnowFace));
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(reveal ? 3 : 0, opponent.Zones.Graveyard.Count));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task KinshipUsesTheSourcesLastCreatureTypes(int seats, bool changedType)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.SetTurn(you);
        var source = (Permanent)PutCard(game, "Ink Dissolver");
        game.Place(you, changedType ? "Llanowar Elves" : "Merfolk Looter", ZoneType.Library);
        foreach (var opponent in game.Players.Skip(1))
            for (var i = 0; i < 3; i++) game.Place(opponent, "Forest", ZoneType.Library);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            if (changedType) game.Services.Effects.Register(TypeEffects.AddSubtype(source, CardSubtype.Elf));
            game.Leave(source, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueLibraryPick(offered => offered.SingleOrDefault());

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(3, opponent.Zones.Graveyard.Count));
    }

    [Fact]
    public async Task SeerRevealsTogetherAndAllLifeChangesPrecedeTheMoves()
    {
        using var game = new TestGame(new(Deck: ["Air Elemental"]), new(Deck: ["Grizzly Bears"]),
            new(Deck: ["Island"]), dave: new());
        game.SetTurn(game.Alice);
        PutCard(game, "Duskmantle Seer");
        var tops = game.Players.Take(3).Select(player => player.Zones.Library.CardsView[0]).ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var life = game.Players.Select(player => player.LifeTotal).ToArray();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ =>
        {
            foreach (var viewer in game.Players)
                Assert.All(tops, top => Assert.True(SeatCardView.Of(viewer, top).MayKnowFace));
        });
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ =>
        {
            Assert.Equal(3, reveals.Count);
            Assert.All(tops, top => Assert.Equal(ZoneType.Library, top.Zone));
            Assert.Equal(life[0] - 5, game.Alice.LifeTotal);
            Assert.Equal(life[1] - 2, game.Bob.LifeTotal);
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(tops, reveals.Select(e => e.Card));
        Assert.Empty(draws);
        Assert.All(tops, top => Assert.Equal(ZoneType.Hand, top.Zone));
        Assert.All(game.Players, player => Assert.True(player.IsInGame));
    }

    [Theory]
    [InlineData(2, "Snow-Covered Forest", "Forest", true, false)]
    [InlineData(4, "Snow-Covered Forest", "Snow-Covered Island", true, true)]
    [InlineData(2, "Snow-Covered Forest", null, true, false)]
    [InlineData(4, "Forest", "Snow-Covered Island", false, false)]
    public async Task ScryingSheetsNeedsSnowManaAndCanTakeAnySnowCard(
        int seats, string manaSource, string? card, bool canPay, bool moves)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var sheets = Assert.IsType<Land>(game.Place(game.Alice, "Scrying Sheets"));
        Assert.True(sheets.HasSupertype(CardSupertype.Snow));
        Assert.Single(sheets.Abilities.OfType<ManaAbility>());
        var ability = Assert.Single(sheets.Abilities.OfType<ActivatedAbility>());
        game.Place(game.Alice, manaSource);
        game.Place(game.Alice, "Island");
        var top = card is null ? null : game.Place(game.Alice, card, ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(offered => offered.SingleOrDefault());
        var reveals = game.Record<CardRevealedEvent>();

        Assert.Equal(canPay, await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal(moves ? [top!] : [], reveals.Where(e => e.Viewers is null).Select(e => e.Card));
        Assert.Equal(moves ? 1 : 0, script.LibraryPicksSeen.Count);
        if (top is not null) Assert.Equal(moves ? ZoneType.Hand : ZoneType.Library, top.Zone);
        Assert.Equal(canPay, sheets.IsTapped);
    }

    [Theory]
    [InlineData(2, "take")]
    [InlineData(2, "decline")]
    [InlineData(4, "miss")]
    [InlineData(4, "empty")]
    [InlineData(4, "replaced")]
    public async Task BlossomPrancerUsesTheActualMoveToChooseItsFallback(int seats, string result)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var top = result == "empty" ? null : game.Place(you, result == "miss" ? "Island" : "Grizzly Bears", ZoneType.Library);
        if (result == "replaced")
            game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == top && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand,
                (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Script(you).QueueLibraryPick(offered => result == "decline" ? null : offered.FirstOrDefault());
        var life = you.LifeTotal;

        await game.EnterAsync(you, "Blossom Prancer");
        await game.ResolveAsync();

        Assert.Equal(life + (result == "take" ? 0 : 4), you.LifeTotal);
        if (top is not null) Assert.Equal(result == "take" ? ZoneType.Hand : result == "replaced" ? ZoneType.Exile : ZoneType.Library, top.Zone);
    }

    [Theory]
    [InlineData("Pulsar Squadron Ace", "Atmospheric Greenhouse", true)]
    [InlineData("Pulsar Squadron Ace", "Atmospheric Greenhouse", false)]
    [InlineData("Rosecot Knight", "Pacifism", true)]
    [InlineData("Rosecot Knight", "Pacifism", false)]
    [InlineData("Contagious Vorrac", "Island", true)]
    [InlineData("Contagious Vorrac", "Island", false)]
    public async Task DecliningALookUsesThePrintedFallbackWithoutAnOrderPrompt(string name, string match, bool take)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var top = game.Place(you, match, ZoneType.Library);
        var witness = Assert.IsType<Creature>(game.Place(you, "Grizzly Bears"));
        witness.Counters.Add(CounterType.PlusOnePlusOne);
        var script = game.Script(you);
        script.QueueLibraryPick(offered =>
        {
            Assert.Same(top, Assert.Single(offered));
            return take ? top : null;
        });
        script.QueueChoice(offered => offered.Where(choice => ReferenceEquals(choice, witness)).ToArray());
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        var source = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(you, name));
        await game.ResolveAsync();

        Assert.Equal(take ? ZoneType.Hand : ZoneType.Library, top.Zone);
        var proliferates = name == "Contagious Vorrac";
        Assert.Equal(proliferates && !take ? 2 : 1, witness.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(!proliferates && !take ? 1 : 0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.DoesNotContain(decisions.Entries, entry => entry.Decision.Context.Reason == DecisionReason.ReorderLibrary);
    }

    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(2, 1, false)]
    [InlineData(4, 6, false)]
    [InlineData(4, 7, true)]
    [InlineData(4, 8, false)]
    public async Task BiblioplexChecksBothHandSizesOnlyWhenActivated(int seats, int hand, bool canActivate)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.SetTurn(you);
        var library = game.Place(you, "The Biblioplex");
        var ability = Assert.Single(library.Abilities.OfType<ActivatedAbility>());
        var top = game.Place(you, "Opt", ZoneType.Library);
        for (var i = 0; i < hand; i++) game.Place(you, "Island", ZoneType.Hand);
        game.AddMana(you, "{2}");
        game.Script(you).QueueLibraryPick(offered => offered.SingleOrDefault());

        Assert.Equal(canActivate, await game.ActivateAsync(you, ability));
        if (canActivate) game.Place(you, "Island", ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(canActivate ? ZoneType.Hand : ZoneType.Library, top.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsUseTheRevealedPayoffToDecideOnKinship(bool desktop, bool shouldReveal)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var other = game.Bob;
        game.SetTurn(you);
        game.SetAgent(you, desktop ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent());
        PutCard(game, "Sensation Gorger");
        for (var i = 0; i < 5; i++)
        {
            game.Place(you, "Goblin Piker", ZoneType.Library);
            game.Place(other, "Island", ZoneType.Library);
            game.Place(shouldReveal ? other : you, "Island", ZoneType.Hand);
        }
        var reveals = game.Record<CardRevealedEvent>();

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Single(reveals, e => e.Viewers is not null);
        Assert.Equal(shouldReveal ? 1 : 0, reveals.Count(e => e.Viewers is null));
        Assert.Equal(shouldReveal ? 4 : 5, you.Zones.Hand.Count);
        Assert.Equal(shouldReveal ? 4 : 0, other.Zones.Hand.Count);
    }

    [Theory]
    [InlineData("Dark Confidant")]
    [InlineData("Dark Tutelage")]
    public void AHiddenTopCardDoesNotChangeTheBotsUpkeepForecast(string name)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = PutCard(game, name, ZoneType.Hand);
        you.LoseLife(you.LifeTotal - 5);
        var land = game.Place(you, "Forest", ZoneType.Library);
        Assert.True(Held());
        var expensive = game.Place(you, "Air Elemental", ZoneType.Library);
        ((Zone)you.Zones.Library).ReorderLibraryTop([expensive, land]);
        Assert.True(Held());
        ((Zone)you.Zones.Library).ReorderLibraryTop([land, expensive]);
        HiddenZoneReveals.RememberLibraryOrder([land], you);
        Assert.False(Held());

        bool Held() => LifeLossRule.RefusesCast(game.Context(you), you, card, definition: null, free: false);
    }

    [Fact]
    public async Task ParleyStillDrawsForAPlayerWithAnEmptyLibrary()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]), new(Deck: ["Island"]),
            new(Deck: ["Air Elemental"]), dave: new());
        var you = game.Alice;
        game.SetTurn(you);
        game.AddMana(you, "{2}{W}");
        var spell = PutCard(game, "Rousing of Souls", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ =>
            Assert.Equal(2, you.Zones.Battlefield.CardsView.Count(card => card.Name == "Spirit Token")));

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        Assert.Equal(game.Players.Take(3), reveals.Select(e => e.Player));
        Assert.Equal(reveals.Select(e => e.Card), draws.Select(e => e.Card));
        Assert.True(game.Players[^1].HasLost);
    }

    private static ICard PutCard(TestGame game, string name, ZoneType zone = ZoneType.Battlefield)
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(result.Card is not null, string.Join("\n", result.Refusals));
        return game.Place(game.Alice, DefinitionBuild.Build(result.Card.Definition, game.Alice), zone);
    }
}
