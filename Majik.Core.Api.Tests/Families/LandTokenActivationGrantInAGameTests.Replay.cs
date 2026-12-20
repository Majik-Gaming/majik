using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LandTokenActivationGrantInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFacadeCanActivateTheGrantAndForkAndReplayKeepItsBearer(int seats)
    {
        const int seed = 349125;
        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var owner = new Seat(Battlefield: [Stash, "Forest"]);
            return seats == 2 ? LiveTable.Create(owner, new Seat()) : LiveTable.Create(owner, new Seat(), new Seat(), new Seat());
        }

        var live = Position();
        using var facade = live.Facade;
        live.KeepOpeningHands = true;
        var land = (Permanent)live.In(live.Alice, ZoneType.Battlefield, "Forest");
        GameSnapshot? saved = null;
        SandboxGame? fork = null;
        Guid? entry = null;
        live.Observe = prompt =>
        {
            if (saved is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || facade.LiveStack.Top is not StackActivation) return;
            entry = facade.LiveStack.TopEntryId;
            saved = facade.SaveSnapshot();
        };

        await live.RunAsync(live.InMain(() =>
        {
            fork = SandboxGame.From(facade.Seats, new GameRandom(seed),
                _ => new ScriptedAgent { PlainAnswers = true }, facade.LiveStack, facade.Game.Services.TurnState);
            return new ActivateAbilityCommand(land.InstanceId, Assert.Single(Grants(land)).Id);
        }));
        Assert.Empty(live.Problems);
        Assert.Single(Treasures(live.Alice));
        Assert.NotNull(saved);
        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        var forkLand = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[land.InstanceId]);
        Assert.NotSame(land, forkLand);
        var forkController = forkLand.Controller!;
        Assert.Empty(Treasures(forkController));
        using (fork.Driver.Open())
        {
            var activation = Assert.Single(Grants(forkLand));
            Assert.True(await fork.Driver.ActAsync(forkController, new PriorityAction.ActivateAbility(activation, [])));
            Assert.Equal(forkLand.Ref, Assert.IsType<StackActivation>(fork.Game.Services.Stack.Top).SourceObject);
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Single(Treasures(forkController));
        Assert.Single(Treasures(live.Alice));

        var encoded = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(encoded, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(entry, replay.LiveStack.TopEntryId);
        Assert.Equal(land.Ref, Assert.IsType<StackActivation>(replay.LiveStack.Top).SourceObject);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var seat = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
        while (replay.LiveStack.Count > 0)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            seat = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
        }
        Assert.Single(Treasures(replay.Seats[0]));
    }
}
