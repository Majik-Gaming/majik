using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class SoulshiftInAGameTests
{
    private const string Garami = "Forked-Branch Garami";

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Garami, "Soulshift")]
    public async Task StolenGaramiTargetsForItsControllerAndBothChoicesSurviveSerializedReplay()
    {
        static GameFacade Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Murder"], Battlefield: [Garami, "Swamp", "Swamp", "Swamp"], Graveyard: ["Lantern Kami"]),
                new Seat(Graveyard: ["Elder Pine of Jukai", "Burr Grafter", "He Who Hungers", "Grizzly Bears"]),
                new Seat(Graveyard: ["Lantern Kami"]));
            var bearer = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Garami);
            table.Facade.Game.Services.Effects.Register(ControlEffects.Gain(bearer, table.Bob));
            return table.Facade;
        }

        using var live = Position();
        var graveyardChoices = live.Bob.Zones.Graveyard.CardsView.Take(2).ToArray();
        var bearer = Assert.Single(live.Bob.Zones.Battlefield.CardsView, c => c.Name == Garami);
        var murder = Assert.Single(live.Alice.Zones.Hand.CardsView, c => c.Name == "Murder");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(1)).WaitAsync(HangGuard.Bound);
        var cast = false;
        var targetCount = 0;
        var pending = await Read(prompts.Reader);
        while (!pending.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || Firings(live).Length != 2)
        {
            GameCommand command;
            if (!cast && pending.PlayerId == live.Alice.Id && pending.ExpectedKinds.Contains(nameof(CastSpellCommand)))
            {
                command = new CastSpellCommand(murder.InstanceId, [bearer.InstanceId], null, null);
                cast = true;
            }
            else if (pending.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) && pending.PlayerId == live.Bob.Id)
            {
                Assert.Equal(graveyardChoices.Select(c => c.InstanceId).Order(), pending.Candidates!.Select(c => c.InstanceId).Order());
                Assert.Equal(1, pending.TargetsView!.MinTargets);
                Assert.Equal(1, pending.TargetsView.MaxTargets);
                command = new ChooseTargetsCommand([graveyardChoices[targetCount++].InstanceId]);
            }
            else if (pending.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                command = new ChooseTargetsCommand([bearer.InstanceId]);
            else if (pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else
            {
                Assert.DoesNotContain(nameof(ChooseYesNoCommand), pending.ExpectedKinds);
                command = SnapshotReplayTests.NextCommand(live, pending);
            }
            await live.SubmitAsync(command with { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
            pending = await Read(prompts.Reader);
        }

        Assert.Equal(2, targetCount);
        Assert.Contains(bearer, live.Alice.Zones.Graveyard.CardsView);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        Assert.Equal(Firings(live).Select(Signature), Firings(replay).Select(Signature));
        Assert.All(Firings(replay), t => Assert.Same(replay.Bob, t.Controller));
        Assert.Equal(CommandKinds(saved), CommandKinds(replay.SaveSnapshot()));

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replaySub = replay.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));
        await ResolveSoulshift(live, prompts.Reader, pending.PlayerId);
        await ResolveSoulshift(replay, replayPrompts.Reader, replay.Seats.Single(p => replay.RemoteAgentOf(p.Id).HasPending).Id);

        Assert.All(graveyardChoices, c => Assert.Equal(ZoneType.Hand, c.Zone));
        Assert.Equal(Zones(live), Zones(replay));
        Assert.Equal(CommandKinds(live.SaveSnapshot()), CommandKinds(replay.SaveSnapshot()));
    }

    private static async Task ResolveSoulshift(GameFacade game, ChannelReader<PromptDto> prompts, Guid seat)
    {
        GameCommand command = new PassPriorityCommand();
        var decisions = 0;
        while (Firings(game).Length > 0 || command is ChooseYesNoCommand)
        {
            await game.SubmitAsync(command with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var prompt = await Read(prompts);
            seat = prompt.PlayerId;
            if (prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
            {
                Assert.Equal(game.Bob.Id, seat);
                decisions++;
                command = new ChooseYesNoCommand(true);
            }
            else
            {
                Assert.DoesNotContain(nameof(ChooseTargetsCommand), prompt.ExpectedKinds);
                command = SnapshotReplayTests.NextCommand(game, prompt);
            }
        }
        Assert.Equal(2, decisions);
    }

    private static Task<PromptDto> Read(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static TriggeredAbility[] Firings(GameFacade game) => game.LiveStack.GetAll()
        .OfType<TriggeredAbility>().Where(t => t.KeywordName == "Soulshift").ToArray();

    private static (int? N, string Controller, string Target, int Incarnation) Signature(TriggeredAbility t)
    {
        var target = Assert.IsAssignableFrom<ICard>(Assert.Single(Assert.Single(t.ChosenTargets)));
        return (t.KeywordValue, t.Controller.Name, target.Name, Assert.Single(t.HeldTargetsForChange.Objects).Incarnation);
    }

    private static IEnumerable<Type> CommandKinds(GameSnapshot snapshot) => snapshot.Log.Select(entry => entry.Command.GetType());

    private static string Zones(GameFacade game) => JsonSerializer.Serialize(game.Seats.Select(p => new
    {
        Hand = p.Zones.Hand.CardsView.Select(c => c.Name),
        Graveyard = p.Zones.Graveyard.CardsView.Select(c => c.Name),
        Library = p.Zones.Library.CardsView.Select(c => c.Name),
    }));
}
