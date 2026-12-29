using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ShockLandEntryInAGameTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(1, false)]
    public async Task AsItEnters_OnlyItsControllerCanPay_AndOnlyIfTheyCanAffordIt(int life, bool pay)
    {
        using var game = new TestGame(alice: new(Life: life));
        var land = (Permanent)game.Place(game.Alice, "Sacred Foundry", ZoneType.Hand);
        var seat = new RemoteAgent(game.Alice);
        game.SetAgent(game.Alice, seat);
        var arrived = game.Record<CardMovedEvent>();

        var entering = game.ActAsync(game.Alice, new PriorityAction.PlayLand(land));
        if (life == 2)
        {
            seat.HasPending.Should().BeTrue("a player may pay all of their life under Rule 119.4");
            seat.PendingPayload!.YesNoView!.SourceCardName.Should().Be(land.Name);
            seat.PendingPayload.YesNoView.Question.Should().Be("Pay 2 life for Sacred Foundry to enter untapped?");
            land.Zone.Should().Be(ZoneType.Hand, "Rule 614.12a asks before entry");
            seat.Submit(new ChooseYesNoCommand(pay) { PlayerId = game.Alice.Id });
        }
        else seat.HasPending.Should().BeFalse();

        (await entering).Should().BeTrue();
        seat.HasPending.Should().BeFalse("the land asks at most once");
        arrived.Should().ContainSingle(e => e.Card == land && e.ToZone == ZoneType.Battlefield);
        land.IsTapped.Should().Be(!pay);
        game.Alice.LifeTotal.Should().Be(pay ? 0 : life);
        if (pay)
        {
            await game.ResolveAsync();
            game.Alice.HasLost.Should().BeTrue("Rule 704.5a applies after the land enters");
        }
    }

    [Fact]
    public async Task TwoLandsEnteringTogetherCanSpendTheSamePlayersLifeOnlyOnce()
    {
        using var game = new TestGame(alice: new(Life: 3));
        var fountain = (Permanent)game.Place(game.Alice, "Hallowed Fountain", ZoneType.Hand);
        var vents = (Permanent)game.Place(game.Alice, "Steam Vents", ZoneType.Hand);
        var paid = game.Record<LifePaidEvent>();
        var asked = RecordEntryChoices(game);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(fountain, ZoneType.Battlefield), new(vents, ZoneType.Battlefield)],
                new ResolutionContext(game.Alice, null, game.Context(), []));

        asked.Should().Equal([game.Alice]);
        paid.Should().ContainSingle().Which.Amount.Should().Be(2);
        game.Alice.LifeTotal.Should().Be(1);
        new[] { fountain, vents }.Count(land => land.IsTapped).Should().Be(1);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task PlayersPayOnlyForTheirOwnLandEnteringInTheBatch(int seats)
    {
        using var game = new TestGame(carol: new(), dave: seats == 4 ? new() : null);
        var entrants = game.Players.Select(seat => (Permanent)game.Place(seat, "Hallowed Fountain", ZoneType.Hand)).ToList();
        var paid = game.Record<LifePaidEvent>();
        var prompts = Channel.CreateUnbounded<Player>();
        var remotes = new Dictionary<Player, RemoteAgent>();
        foreach (var seat in game.Players)
        {
            var remote = new RemoteAgent(seat);
            remote.PromptRequested += _ => prompts.Writer.TryWrite(seat);
            game.SetAgent(seat, remote);
            remotes.Add(seat, remote);
        }
        game.SetTurn(game.Carol);

        using (game.Game.EnterScope())
        {
            var entering = game.Services.Zones.MoveCardsToAsync(
                [.. entrants.Select(land => new Majik.Core.Services.ZoneMove(land, ZoneType.Battlefield))],
                new ResolutionContext(game.Carol, null, game.Context(game.Carol), [])).AsTask();
            foreach (var seat in game.Players.Skip(2).Concat(game.Players.Take(2)))
            {
                var asked = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                asked.Should().BeSameAs(seat, "Rule 101.4 starts with the active player, then goes in turn order");
                remotes.Where(pair => pair.Value.HasPending).Select(pair => pair.Key).Should().Equal([seat]);
                remotes[seat].PendingPayload!.YesNoView!.SourceCardName.Should().Be("Hallowed Fountain");
                remotes[seat].Submit(new ChooseYesNoCommand(seat != game.Bob) { PlayerId = seat.Id });
            }
            await entering.WaitAsync(HangGuard.Bound);
        }

        foreach (var seat in game.Players)
            entrants.Single(land => land.Controller == seat).IsTapped.Should().Be(seat == game.Bob);
        paid.Select(e => e.Player).Should().BeEquivalentTo(game.Players.Where(seat => seat != game.Bob));
    }

    [Fact]
    public void EntryWithoutADecisionContext_LeavesLifeUnpaid()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Enter(game.Alice, "Watery Grave");

        land.IsTapped.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory, SecondEffectCase]
    [InlineData(2, "Blood Moon")]
    [InlineData(4, "Blood Moon")]
    [InlineData(2, "Magus of the Moon")]
    [InlineData(4, "Magus of the Moon")]
    public async Task ATypeChangingEffectRemovesThePaymentAndTappedEntry(int seats, string effect)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, effect);
        var asked = RecordEntryChoices(game);
        var land = (Permanent)await game.EnterAsync(game.Alice, "Steam Vents");

        asked.Should().BeEmpty();
        land.IsTapped.Should().BeFalse();
        EffectiveManaAbilities.For(land, game.Services.Effects, game.Alice).Should().ContainSingle()
            .Which.ManaGenerated.ToBraceString().Should().Be("{R}");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenCopyAsksItsControllerToPayAgain(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var model = game.Place(game.Bob, "Steam Vents");
        var will = game.Place(game.Alice, "Will of the Temur", ZoneType.Hand);
        game.AddMana(game.Alice, "{C}{C}{C}{C}{C}{U}");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueYesNo(true);
        var asked = RecordEntryChoices(game);

        (await game.CastAsync(game.Alice, will, model)).Should().BeTrue();
        await game.ResolveAsync();

        asked.Should().Equal([game.Alice]);
        game.Alice.LifeTotal.Should().Be(18);
        game.Bob.LifeTotal.Should().Be(20);
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should()
            .ContainSingle(land => land.IsToken && land.Name == model.Name).Which.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotDeclinesToSpendItsLastTwoLife(bool useBotSeat)
    {
        using var game = new TestGame(alice: new(Life: 2));
        game.SetAgent(game.Alice, useBotSeat ? BotSeat.Create(game.Alice, "Default", 7) : new HeuristicBotAgent());
        var land = (Permanent)await game.EnterAsync(game.Alice, "Steam Vents");

        land.IsTapped.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(2);
    }

    [Fact]
    public async Task AnOpponentsEffectPutsItOntoTheBattlefield_ItsControllerIsAskedAndPays()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Steam Vents", ZoneType.Graveyard);
        game.Script(game.Alice).QueueYesNo(true);
        var asked = RecordEntryChoices(game);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync([new(land, ZoneType.Battlefield, game.Alice)],
                new ResolutionContext(game.Bob, null, game.Context(game.Bob), []));

        asked.Should().Equal([game.Alice], "Rule 614.12a: the choice is the entering land's controller's, whoever moves it");
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((18, 20));
        land.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PayingDoesNotUntapALandAnEffectPutsOntoTheBattlefieldTapped(bool pay)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Steam Vents", ZoneType.Library);
        game.Script(game.Alice).QueueYesNo(pay);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync([new(land, ZoneType.Battlefield, game.Alice, EntersTapped: true)],
                new ResolutionContext(game.Alice, null, game.Context(game.Alice), []));

        land.IsTapped.Should().BeTrue("Rule 616.1: the payment only answers the land's own line");
        game.Alice.LifeTotal.Should().Be(pay ? 18 : 20);
    }

    private static List<Player> RecordEntryChoices(TestGame game)
    {
        var asked = new List<Player>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is YesNo { Context.Reason: DecisionReason.AsEnters } choice) asked.Add(choice.For);
        };
        return asked;
    }
}
