using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("a game saved at the question of the action, and its take-back")]
public sealed class CounterActionReplayTests
{
    [Fact]
    public async Task AReplayResolvesTheSavedBolsterTrigger()
    {
        static LiveTable Build() => LiveTable.Create(
            new Seat(Hand: ["Doom Blade"],
                Battlefield: ["Swamp", "Swamp", "Abzan Skycaptain", "Grizzly Bears", "Hill Giant"]),
            new Seat(), new Seat());

        var table = Build();
        var removal = table.In(table.Alice, ZoneType.Hand, "Doom Blade");
        var captain = table.In(table.Alice, ZoneType.Battlefield, "Abzan Skycaptain");
        table.TargetAnswer = _ => new ChooseTargetsCommand([captain.InstanceId]);
        GameSnapshot? saved = null;
        table.CancelPrompt = _ =>
        {
            if (saved is null && captain.Zone == ZoneType.Graveyard && table.Facade.LiveStack.Count == 1)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(removal)));

        Assert.Empty(table.Problems);
        Assert.Equal((2, 0), Counters(table.Facade));
        Assert.NotNull(saved);
        using var replay = await GameFacade.FromSnapshot(saved, () => Build().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(1, replay.LiveStack.Count);
        Assert.Equal((0, 0), Counters(replay));
        while (replay.LiveStack.Count > 0)
        {
            var seat = replay.Seats.First(player => replay.RemoteAgentOf(player.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(Counters(table.Facade), Counters(replay));
    }

    [Theory]
    [InlineData("Sandcrafter Mage", "tied for least toughness", 1)]
    [InlineData("Fortress Kin-Guard", "Choose No to create", 1)]
    [InlineData("Sourbread Auntie", "If you do, create two", 1)]
    [InlineData("Sourbread Auntie", "-1/-1", 2)]
    [InlineData("High Perfect Morcant", "Choose a creature you control to receive 1 -1/-1 counter.", 1)]
    [InlineData("High Perfect Morcant", "Chosen: ", 1)]
    public async Task AGameSavedAtTheQuestionAsksItAgainAndEndsTheSame(string name, string words, int nth)
    {
        string[] board = ["Plains", "Mountain", "Mountain", "Swamp", "Forest", "Grizzly Bears", "Hill Giant"];
        LiveTable Build()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7));
            return LiveTable.Create(new Seat(Hand: [name], Battlefield: board),
                new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]), new Seat(Battlefield: ["Hill Giant", "Rumbling Baloth"]));
        }
        var table = Build();
        var card = table.In(table.Alice, ZoneType.Hand, name);
        GameSnapshot? saved = null;
        PromptDto? asked = null;
        var seen = 0;
        table.CancelPrompt = prompt =>
        {
            if (saved is null && Words(prompt).Contains(words, StringComparison.Ordinal) && ++seen == nth)
            {
                asked = prompt;
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            }
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var prompts = new List<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Build().Facade, facade => facade.SubscribePrompts(prompt =>
        {
            lock (prompts) prompts.Add(prompt);
        })).WaitAsync(HangGuard.Bound);
        PromptDto Open()
        {
            lock (prompts) return prompts[^1];
        }
        Assert.Equal((asked!.PlayerId, Words(asked)), (Open().PlayerId, Words(Open())));
        Assert.Equal(asked.Candidates?.Select(option => option.InstanceId), Open().Candidates?.Select(option => option.InstanceId));
        while (!Open().ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            await replay.SubmitAsync(Reply(Open()) with { PlayerId = Open().PlayerId }).WaitAsync(HangGuard.Bound);
        Assert.Equal(Board(table.Facade), Board(replay));

        static string Words(PromptDto prompt) => $"{prompt.Label}|{prompt.YesNoView?.Question}";
        static GameCommand Reply(PromptDto prompt) => prompt.YesNoView is not null ? new ChooseYesNoCommand(true)
            : prompt.ChoiceView is { Kind: "YesNo" } yesNo ? new ChoiceCommand(yesNo.Kind, [], YesNo: true)
            : new ChoiceCommand(prompt.ChoiceView!.Kind, [prompt.Candidates![0].InstanceId]);
        static string[] Board(GameFacade game) => [.. game.Seats.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Select(permanent => $"{seat.Name} {permanent.Name} {permanent.GetEffectivePower()}/{permanent.GetEffectiveToughness()}")).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public async Task TakingBackAnActivationAtTheBlightChoicePutsNoCounter()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Sting-Slinger", "Hill Giant", "Mountain", "Mountain"]), new Seat());
        var slinger = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Sting-Slinger");
        slinger.ClearSummoningSickness();
        var ability = slinger.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single();
        var asked = 0;
        table.CancelAt = prompt => prompt.Candidates is { Count: 2 } && ++asked > 0;

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(slinger.InstanceId, ability.Id)));

        Assert.Empty(table.Problems);
        Assert.Equal(1, asked);
        Assert.All(table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), permanent =>
        {
            Assert.Equal(0, permanent.Counters.Count(CounterType.MinusOneMinusOne));
            Assert.False(permanent.IsTapped);
        });
        Assert.Equal(20, table.Bob.LifeTotal);
    }

    private static (int Bears, int Giant) Counters(GameFacade game) =>
        (ReadCounter(game, "Grizzly Bears"), ReadCounter(game, "Hill Giant"));

    private static int ReadCounter(GameFacade game, string name) =>
        ((Permanent)game.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == name))
        .Counters.Count(CounterType.PlusOnePlusOne);
}
