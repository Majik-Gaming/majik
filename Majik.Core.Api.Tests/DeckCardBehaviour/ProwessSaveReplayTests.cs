using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class ProwessSaveReplayTests
{
    private const string Bearer = "Double prowess";
    private const string Bauble = "Mishra's Bauble";

    private static LiveTable Position()
    {
        var table = LiveTable.Create(new Seat(Hand: [Bauble]), new Seat());
        var definition = CardDefinition.Creature(Bearer, "R", 2, 2)
            .WithKeyword("Prowess").WithKeyword("Prowess");
        table.Facade.Game.Place(table.Alice, DefinitionBuild.Build(definition, table.Alice), ZoneType.Battlefield);
        return table;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplayedProwessAgreesAtPriorityAndThroughCleanup(bool pending)
    {
        var table = Position();
        using var facade = table.Facade;
        var bearer = (Creature)table.In(table.Alice, ZoneType.Battlefield, Bearer);
        var bauble = table.In(table.Alice, ZoneType.Hand, Bauble);
        GameSnapshot? snapshot = null;
        GameSnapshot? afterCleanup = null;
        (string, string)[]? stack = null;
        table.Observe = p =>
        {
            if (!p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (facade.CurrentTurn == 2)
            {
                afterCleanup ??= facade.SaveSnapshot();
                Assert.Equal((2, 2), (bearer.Power, bearer.Toughness));
                return;
            }
            if (snapshot is not null || p.PlayerId != table.Alice.Id || !table.IsMain
                || table.StackCount != (pending ? 3 : 0)
                || (!pending && bauble.Zone != ZoneType.Battlefield)) return;
            Assert.Equal(pending ? (2, 2) : (4, 4), (bearer.Power, bearer.Toughness));
            snapshot = facade.SaveSnapshot();
            stack = StackOf(facade);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(bauble)), maxTurns: 2);
        Assert.Empty(table.Problems);
        Assert.NotNull(afterCleanup);
        Assert.NotNull(snapshot);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var rebuilt = Assert.Single(restored.Alice.Zones.Battlefield.GetCards().OfType<Creature>(), c => c.Name == Bearer);
        Assert.Equal(pending ? (2, 2) : (4, 4), (rebuilt.Power, rebuilt.Toughness));
        if (pending)
            Assert.Equal(2, restored.LiveStack.GetAll().OfType<TriggeredAbility>()
                .Count(t => t.KeywordName == "Prowess" && ReferenceEquals(t.Controller, restored.Alice)));
        Assert.Equal(stack, StackOf(restored));
        Assert.Equal(CommandKinds(saved), CommandKinds(restored.SaveSnapshot()));

        await PlayThroughCleanup(restored, rebuilt);
        Assert.Equal((2, 2), (rebuilt.Power, rebuilt.Toughness));
        Assert.Empty(restored.LiveStack.GetAll());
        Assert.Equal(CommandKinds(afterCleanup), CommandKinds(restored.SaveSnapshot()));
    }

    private static IEnumerable<Type> CommandKinds(GameSnapshot save) => save.Log.Select(a => a.Command.GetType());

    private static (string, string)[] StackOf(GameFacade game) => game.LiveStack.GetAll()
        .Select(o => (o is TriggeredAbility t ? t.KeywordName! : ((Majik.Core.Spells.Spell)o).Card.Name, o.Controller.Name)).ToArray();

    private static async Task PlayThroughCleanup(GameFacade game, Creature bearer)
    {
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var seat = game.Seats.Single(s => game.RemoteAgentOf(s.Id).HasPending).Id;
        GameCommand answer = new PassPriorityCommand();
        while (game.CurrentTurn == 1)
        {
            await game.SubmitAsync(answer with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (game.CurrentTurn == 1 && game.CurrentPhase == StepStateType.End)
                Assert.Equal((4, 4), (bearer.Power, bearer.Toughness));
            seat = next.PlayerId;
            answer = next.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([])
                : new PassPriorityCommand();
        }
    }
}
