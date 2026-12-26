using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntrantNamesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGameForkUsesTheEntrantsLastBattlefieldNameAndItsOwnBoard(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var model = (Permanent)game.Place(game.Bob, Bear);
        var clone = await EnterClone(game, model);
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();
        game.Leave(clone, ZoneType.Graveyard);

        var fork = SandboxGame.From(game.Players, new GameRandom(3529), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkedAlice = fork.State.PlayerFor(game.Alice);
        var forkedModel = (Permanent)fork.State.PlayerFor(game.Bob).Zones.Battlefield.CardsView.Single(card => card.Name == Bear);
        using (fork.Driver.Open())
        {
            TokenFactory.CreateCopies(forkedModel, forkedAlice, 1, fork.Game.Services.Zones);
            await fork.Driver.PriorityRoundAsync();
        }

        await game.ResolveAsync();
        Drawn(forkedAlice).Should().Be(0);
        Drawn(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingWithTheFiringOnTheStackReplaysTheDraw(int seats)
    {
        LiveTable Build()
        {
            var alice = new Seat(Hand: [Bear], Battlefield: ["Forest", "Forest", Project, "Soul Warden"]);
            var configured = seats == 2
                ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            configured.KeepOpeningHands = true;
            return configured;
        }

        var table = Build();
        var entrant = table.In(table.Alice, ZoneType.Hand, Bear);
        GameSnapshot? snapshot = null;
        ObjectRef? originalObject = null;
        var handAtSnapshot = 0;
        int? handAfterResolution = null;
        table.CancelPrompt = _ =>
        {
            if (snapshot is null && table.Facade.LiveStack.GetAll().OfType<TriggeredAbility>()
                    .FirstOrDefault(firing => firing.Source is ICard { Name: Project }) is { } onStack)
            {
                originalObject = onStack.TriggeringObject!.Object;
                handAtSnapshot = Drawn(table.Alice);
                snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            }
            if (snapshot is not null && table.Facade.LiveStack.Count == 0)
                handAfterResolution ??= Drawn(table.Alice);
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(entrant)));

        table.Problems.Should().BeEmpty();
        snapshot.Should().NotBeNull();
        using var replay = await GameFacade.FromSnapshot(snapshot!, () => Build().Facade).WaitAsync(HangGuard.Bound);
        var pending = replay.LiveStack.GetAll().OfType<TriggeredAbility>()
            .Single(firing => firing.Source is ICard { Name: Project });
        pending.TriggeringObject!.Object.Incarnation.Should().Be(originalObject!.Value.Incarnation);
        pending.TriggeringObject.OnTheBattlefield.Should().NotBeNull();

        while (replay.LiveStack.Count > 0)
        {
            var seat = replay.Seats.First(player => replay.RemoteAgentOf(player.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }

        Drawn(replay.Alice).Should().Be(handAtSnapshot + 1);
        handAfterResolution.Should().Be(Drawn(replay.Alice));
        replay.Alice.LifeTotal.Should().Be(21);
    }
}
