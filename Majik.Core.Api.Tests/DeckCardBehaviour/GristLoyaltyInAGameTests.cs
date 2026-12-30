using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GristLoyaltyInAGameTests
{
    internal const string Grist = "Grist, the Hunger Tide";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates(Grist, 4)]
    public async Task CountedLifeLossSparesTeammate(int seats, bool opponentLeaves = false)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = seats == 4 ? new TestGame(carol: new(), dave: new(), seatTeams: teams) : NewGame(seats);
        var walker = (Permanent)game.Place(game.Alice, Grist);
        game.Place(game.Alice, Grist, ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var last = game.Players[^1];
        game.Place(last, "Grizzly Bears", ZoneType.Graveyard);
        walker.Counters.Add(CounterType.Loyalty, 3);
        game.SetTurn(game.Alice);

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(
            walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == -5), [])))
            .Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(1);
        if (opponentLeaves) game.Game.Leave(last, Majik.Core.Game.LeaveReason.Conceded);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(seats == 4 ? 20 : 18, "a teammate is not an opponent (CR 102.3)");
        if (seats == 4)
        {
            game.Carol.LifeTotal.Should().Be(18);
            last.LifeTotal.Should().Be(opponentLeaves ? 20 : 18);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    [Validates(Grist, 2)]
    public async Task MillRepeatsForEachInsectIncludingAChangelingAndAnotherGrist(int seats, bool leaves,
        bool returns = false)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Grist);
        game.Place(game.Alice, "Universal Automaton", ZoneType.Library);
        game.Place(game.Alice, Grist, ZoneType.Library);
        game.SetTurn(game.Alice);

        (await Activate(game, walker, 1)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(4);
        if (leaves) game.Leave(walker, ZoneType.Graveyard);
        if (returns)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Zones.MoveCardAsync(walker, ZoneType.Graveyard, ZoneType.Battlefield,
                ResolutionContext.For(game.Alice, null, null, chosenTargets: null), game.Alice);
        }
        await game.ResolveAsync();

        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        tokens.Should().HaveCount(3, "the last pass makes a token even with an empty library");
        foreach (var token in tokens)
        {
            token.HasSubtype(CardSubtype.Insect).Should().BeTrue();
            (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 1));
            CardColors.GetColors(token).Should().BeEquivalentTo([ManaColor.Black, ManaColor.Green]);
        }
        game.Alice.Zones.Library.CardsView.Should().BeEmpty();
        walker.Counters.Count(CounterType.Loyalty).Should().Be(returns ? 3 : leaves ? 0 : 6);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [Validates(Grist, 3)]
    public async Task SacrificeIsOptionalAndTheReflexiveTargetIsChosenOnlyAfterPayment(int seats, bool sacrifice)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Grist);
        var fodder = game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain((Permanent)fodder, game.Alice));
        var victim = game.Place(game.Bob, Grist);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueYesNo(sacrifice);
        if (sacrifice)
        {
            game.Script(game.Alice).QueueChoice(candidates => [candidates.Single(card => ReferenceEquals(card, fodder))]);
            game.Script(game.Alice).OtherTargets = request =>
            {
                fodder.Zone.Should().Be(ZoneType.Graveyard);
                request.LegalCandidates.Should().Contain(victim).And.NotContain(fodder);
                return [victim];
            };
        }

        (await Activate(game, walker, -2)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(1);
        fodder.Zone.Should().Be(ZoneType.Battlefield);
        victim.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();

        var zone = sacrifice ? ZoneType.Graveyard : ZoneType.Battlefield;
        fodder.Zone.Should().Be(zone);
        victim.Zone.Should().Be(zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WithNoCreatureToSacrificeOnlyTheLoyaltyCostIsPaid(int seats)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Grist);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);

        (await Activate(game, walker, -2)).Should().BeTrue();
        await game.ResolveAsync();

        walker.GetEffectiveLoyalty().Should().Be(1);
        victim.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(Grist, 2)]
    [InlineData(Grist, 3)]
    [InlineData(Grist, 4)]
    [InlineData(KarnLoyaltyInAGameTests.Karn, 2)]
    [InlineData(KarnLoyaltyInAGameTests.Karn, 3)]
    public void TheLoyaltyLineReadsAndRenders(string name, int number)
    {
        var card = Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Majik.Core.CardText.PrintedLines.Of(card).Single(row => row.Number == number);
        var frame = Majik.Core.CardText.Grammar.Engine.ReadAbilitySyntax<Majik.Core.Definitions.LoyaltyAbilityDef>(
            line.RecordText, card, out var grammar);
        frame.Should().NotBeNull(line.RecordText);
        grammar.Render(Majik.Core.CardText.NodeKind.Ability, frame!).Should().Be(line.RecordText);
    }

    [Fact]
    [Validates(Grist, 2)]
    public async Task MillStopsAtTheFirstNonInsect()
    {
        using var game = NewGame(2);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Grist);
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var insect = game.Place(game.Alice, "Universal Automaton", ZoneType.Library);
        game.SetTurn(game.Alice);

        (await Activate(game, walker, 1)).Should().BeTrue();
        await game.ResolveAsync();

        walker.GetEffectiveLoyalty().Should().Be(4);
        game.Alice.Zones.Battlefield.CardsView.Count(card => card is Permanent { IsToken: true }).Should().Be(1);
        bear.Zone.Should().Be(ZoneType.Graveyard);
        insect.Zone.Should().Be(ZoneType.Library);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Grist, 2)]
    public async Task DoublingSeasonDoublesEachBatchAndTheCounterFromResolution(int seats)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Grist);
        await game.EnterAsync(game.Alice, "Doubling Season");
        game.Place(game.Alice, "Universal Automaton", ZoneType.Library);
        game.SetTurn(game.Alice);

        (await Activate(game, walker, 1)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(4, "Doubling Season applies only to counters placed by an effect");
        await game.ResolveAsync();

        walker.GetEffectiveLoyalty().Should().Be(6);
        game.Alice.Zones.Battlefield.CardsView.Count(card => card is Permanent { IsToken: true }).Should().Be(4);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForkedLoyaltyAbilityCanSacrificeWhileTheOriginalDeclines(int seats)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Grist);
        var fodder = game.Place(game.Alice, "Grizzly Bears");
        var victim = game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        (await Activate(game, walker, -2)).Should().BeTrue();

        var script = new ScriptedAgent { PlainAnswers = true };
        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(73),
            seat => seat.Id == game.Alice.Id ? script : new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
        var forkedFodder = fork.State.CardMap[fodder.InstanceId];
        var forkedVictim = fork.State.CardMap[victim.InstanceId];
        script.QueueYesNo(true);
        script.OtherTargets = request =>
        {
            forkedFodder.Zone.Should().Be(ZoneType.Graveyard);
            request.LegalCandidates.Should().Contain(forkedVictim);
            return [forkedVictim];
        };

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        forkedFodder.Zone.Should().Be(ZoneType.Graveyard);
        forkedVictim.Zone.Should().Be(ZoneType.Graveyard);

        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();
        fodder.Zone.Should().Be(ZoneType.Battlefield);
        victim.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static TestGame NewGame(int seats) =>
        Table.New(atLeast: seats);

    private static Task<bool> Activate(TestGame game, Permanent walker, int price) =>
        game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(
            walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == price), []));
}
