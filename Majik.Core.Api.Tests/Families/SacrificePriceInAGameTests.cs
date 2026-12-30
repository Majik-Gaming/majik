using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Abilities;
using Majik.Core.StateMachine;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SacrificePriceInAGameTests
{
    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, true)]
    public async Task RogueElephantOffersItsForestOnce(int seats, bool pay, bool sourceLeaves)
    {
        using var game = New(seats);
        var player = game.Alice;
        var forest = game.Place(player, "Forest");
        var rivalForest = game.Place(game.Bob, "Forest");
        var elephant = Entrant(game, "Rogue Elephant", 1);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(player).QueueYesNo(pay);
        Assert.Empty(Offers(log));

        if (sourceLeaves) game.Leave(elephant, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Contains("sacrifice a Forest", Assert.Single(Offers(log)).Question, StringComparison.Ordinal);
        Assert.Equal(sourceLeaves ? ZoneType.Exile : pay ? ZoneType.Battlefield : ZoneType.Graveyard, elephant.Zone);
        Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Battlefield, forest.Zone);
        Assert.Equal(ZoneType.Battlefield, rivalForest.Zone);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(4, 4)]
    public async Task PrimevalForceKeepsTheCreatureForThreeDifferentForests(int seats, int forests)
    {
        using var game = New(seats);
        var player = game.Alice;
        var eligible = Enumerable.Range(0, forests).Select(_ => game.Place(player, "Forest")).ToArray();
        var wrongType = game.Place(player, "Island");
        var log = new DecisionLog();
        log.Attach(game.Game);
        var batch = game.Record<CardsMovedTogetherEvent>();
        game.Script(player).QueueYesNo(true);
        if (forests >= 3)
            game.Script(player).QueueChoice(candidates =>
            {
                Assert.Equal(eligible, candidates.Cast<Card>().OrderBy(card => Array.IndexOf(eligible, card)));
                return [.. eligible.Take(3)];
            });

        var source = Entrant(game, "Primeval Force", 1);
        await game.ResolveAsync();

        Assert.Equal(forests < 3 ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
        Assert.Equal(forests < 3 ? 0 : 1, Offers(log).Count());
        Assert.Equal(ZoneType.Battlefield, wrongType.Zone);
        if (forests < 3) Assert.All(eligible, land => Assert.Equal(ZoneType.Battlefield, land.Zone));
        else
        {
            var simultaneous = Assert.Single(batch, move => move.Moves.Moves.Count == 3);
            Assert.True(eligible.Take(3).ToHashSet().SetEquals(simultaneous.Moves.Moves.Select(move => (Card)move.ArrivedCard)));
            Assert.Equal(ZoneType.Battlefield, eligible[3].Zone);
        }
    }

    [Theory]
    [InlineData(2, 11, true)]
    [InlineData(4, 12, true)]
    [InlineData(4, 13, true)]
    [InlineData(2, 0, false)]
    public async Task DreadnoughtUsesCurrentPowerAndMayPayWithItself(int seats, int total, bool sourceLeaves)
    {
        using var game = New(seats);
        var player = game.Alice;
        var creatures = total == 0 ? [] : new[] { PutCreature(total - 6), PutCreature(6) };
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(player).QueueYesNo(true);
        var source = Entrant(game, "Phyrexian Dreadnought", 2);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);

        await game.ResolveAsync();

        Assert.Equal(total == 11 ? 0 : 1, Offers(log).Count());
        Assert.Equal(sourceLeaves ? ZoneType.Exile : ZoneType.Graveyard, source.Zone);
        Assert.All(creatures, card => Assert.Equal(total >= 12 ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone));

        Permanent PutCreature(int power) => game.Place(player, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature($"Witness with {power} power", "", power, 8).Build(), player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SacredMesaCanCreateItsPaymentInResponse(int seats)
    {
        using var game = New(seats);
        var payer = game.Alice;
        var mesa = game.Place(payer, "Sacred Mesa");
        var create = Assert.Single(mesa.Abilities.OfType<IActivatedAbility>());
        var paid = game.Record<PermanentSacrificedEvent>();
        game.Script(payer).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(payer, "1W");
            return new PriorityAction.ActivateAbility(create, []);
        });
        game.Script(payer).QueueYesNo(true);
        game.SetTurn(payer);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Battlefield, mesa.Zone);
        var sacrifice = Assert.Single(paid);
        Assert.True(sacrifice.WasToken);
        Assert.True(sacrifice.Cause.IsCost);
        Assert.Same(mesa, sacrifice.Cause.Source);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task BothBotsCompareAnArtifactWithTheCardItBuys(bool clientBot, bool cheap)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var payer = game.Alice;
        var artifact = cheap
            ? Assert.Single(TokenFactory.CreateCopies((Permanent)game.Place(game.Bob, "Ornithopter"), payer, 1, game.Services.Zones))
            : game.Place(payer, "Mind Stone");
        var library = payer.Zones.Library.Count;
        Entrant(game, "Benthic Criminologists", 1);
        var log = new DecisionLog();
        log.Attach(game.Game);
        IPlayerAgent bot = clientBot ? new BotPlayerAgent(payer, new BotConfig("Burn", Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(payer, bot);

        await game.ResolveAsync();

        var offer = Assert.Single(Offers(log));
        Assert.Equal(cheap, Assert.IsType<bool>(Assert.Single(log.Entries,
            entry => entry.Decision is YesNo decision && decision.Offer == offer).Answer));
        Assert.Equal(library - (cheap ? 1 : 0), payer.Zones.Library.Count);
        Assert.Equal(!cheap, artifact.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2, 2, true, false)]
    [InlineData(4, 1, true, true)]
    [InlineData(4, 2, false, false)]
    [InlineData(2, 2, true, true)]
    public async Task SpringbloomDruidBuysOneSearch(int seats, int basics, bool pay, bool replacement)
    {
        using var game = New(seats);
        var payer = game.Alice;
        var cost = game.Place(payer, "Forest");
        var spare = game.Place(payer, "Island");
        var nonbasic = game.Place(payer, "Command Tower", ZoneType.Library);
        var lands = Enumerable.Range(0, basics).Select(_ => game.Place(payer, "Mountain", ZoneType.Library)).ToArray();
        if (replacement) await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var log = new DecisionLog();
        log.Attach(game.Game);
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Script(payer).QueueYesNo(pay);
        if (pay)
        {
            game.Script(payer).QueueChoice(_ => [cost]);
            foreach (var land in lands) game.Script(payer).QueueLibraryPick(_ => land);
        }

        Entrant(game, "Springbloom Druid", 1);
        await game.ResolveAsync();

        Assert.Single(Offers(log));
        Assert.Equal(pay ? replacement ? ZoneType.Exile : ZoneType.Graveyard : ZoneType.Battlefield, cost.Zone);
        Assert.Equal(ZoneType.Battlefield, spare.Zone);
        Assert.Equal(ZoneType.Library, nonbasic.Zone);
        Assert.Equal(pay ? 1 : 0, shuffles.Count(shuffle => shuffle.Player == payer));
        Assert.All(lands, land =>
        {
            Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Library, land.Zone);
            if (pay) Assert.True(((Permanent)land).IsTapped);
        });
    }

    [Fact]
    public async Task SpringbloomDruidCannotOfferAnOpponentsLand()
    {
        using var game = New(4);
        var otherLand = game.Place(game.Bob, "Forest");
        var witness = game.Place(game.Alice, "Mountain", ZoneType.Library);
        var log = new DecisionLog();
        log.Attach(game.Game);

        Entrant(game, "Springbloom Druid", 1);
        await game.ResolveAsync();

        Assert.Empty(Offers(log));
        Assert.Equal(ZoneType.Library, witness.Zone);
        Assert.Equal(ZoneType.Battlefield, otherLand.Zone);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData("Rogue Elephant", 5031, false)]
    [InlineData("Springbloom Druid", 6036, true)]
    public async Task SeededFourSeatBotGamePlaysThroughThePrice(string name, int seed, bool clientBot)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat, playersGame: true);
        using var faults = EngineDiagnostics.Collect();
        var payer = game.Alice;
        var land = game.Place(payer, "Forest");
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot ? BotSeat.Create(player, "Default", seed, "heuristic") : new HeuristicBotAgent());
        var paid = game.Record<PermanentSacrificedEvent>();
        var source = await game.EnterAsync(payer, name);
        await game.PlayFromStartAsync(turns: 5);

        Assert.Empty(faults.Faults);
        Assert.Contains(paid, payment => payment.SacrificedCard == land && payment.Cause.Source == source);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
    }

    [Theory]
    [InlineData("When this creature enters", "sacrifice it unless you sacrifice three Forests and pay {1}")]
    [InlineData("When this creature enters", "sacrifice it unless you sacrifice any number of creatures with total power 12 or greater, then draw a card")]
    [InlineData("Whenever this creature attacks", "you may sacrifice another creature or artifact. If you do, draw a card and flip a coin")]
    [InlineData("Whenever you cast a spell", "you may sacrifice it. If you do, draw a card")]
    [InlineData("Whenever you cast a noncreature spell", "you may sacrifice this creature. If you do, draw a card and flip a coin")]
    public void RefusesAnUnreadRiderOrUnboundReference(string head, string words) =>
        Assert.Null(TriggerProductGame.TryFrame(head, words));

    private static TestGame New(int seats) => new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);

    private static Permanent Entrant(TestGame game, string name, int line)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var creature = CardDefinition.Creature(name, printed.ManaCost ?? "",
            int.Parse(printed.Power!, System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(printed.Toughness!, System.Globalization.CultureInfo.InvariantCulture))
            .WithAbility(TriggeredLineFamily.PrintedFrame(name, line).Value);
        var card = (Permanent)DefinitionBuild.Build(creature.Build(), game.Alice);
        game.Place(game.Alice, card, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);
        return card;
    }

    private static IEnumerable<Majik.Core.Players.Agents.PaymentOffer> Offers(DecisionLog log) =>
        log.Entries.Select(entry => entry.Decision).OfType<YesNo>().Select(question => question.Offer)
            .OfType<Majik.Core.Players.Agents.PaymentOffer>();
}
