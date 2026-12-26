using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CastManaDrawInAGameTests
{
    [Theory]
    [InlineData(Truths, 2, "BGU", 3, 3)]
    [InlineData(Truths, 4, "BGU", 3, 3)]
    [InlineData(Spectrum, 2, "UBRG", 2, 0)]
    [InlineData(Spectrum, 4, "UBRG", 2, 0)]
    public async Task NestedForksKeepTheReceiptAndResolveIndependently(string name, int seats, string mana, int hand, int loss)
    {
        using var game = NewGame(seats);
        await ScenarioKit.Cast(game, game.Alice, name, mana);
        var parent = Fork(game.Game);
        var child = Fork(parent.Game);
        var source = (Spell)game.Services.Stack.Top!;

        await Resolve(child);
        ((Spell)parent.Game.Services.Stack.Top!).ManaSpent.Should().Be(source.ManaSpent);
        game.Alice.Zones.Hand.Count.Should().Be(0);

        await Resolve(parent);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(hand);
        game.Alice.LifeTotal.Should().Be(20 - loss);

        static SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(91),
            static _ => new ScriptedAgent { PlainAnswers = true }, from.Services.Stack, from.Services.TurnState, from.Services.Cards!);

        async Task Resolve(SandboxGame fork)
        {
            fork.State.IsComplete.Should().BeTrue();
            ((Spell)fork.Game.Services.Stack.Top!).ManaSpent.Should().Be(source.ManaSpent);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            fork.Game.Players[0].Zones.Hand.Count.Should().Be(hand);
            fork.Game.Players[0].LifeTotal.Should().Be(20 - loss);
        }
    }

    [Theory]
    [InlineData(Truths, 2, 3, 3, 3)]
    [InlineData(Truths, 4, 3, 3, 3)]
    [InlineData(Spectrum, 2, 4, 2, 0)]
    [InlineData(Spectrum, 4, 4, 2, 0)]
    public async Task ReplayRestoresThePaidSpellAndItsOutcome(string name, int seats, int colors, int netHand, int loss)
    {
        const int seed = 352985622;
        GameFacade Position()
        {
            string[] lands = name == Truths ? ["Swamp", "Forest", "Island"] : ["Island", "Swamp", "Mountain", "Forest"];
            return (seats == 2 ? LiveTable.Create(new Seat(Hand: [name], Battlefield: lands), new Seat())
                : LiveTable.Create(new Seat(Hand: [name], Battlefield: lands), new Seat(), new Seat(), new Seat())).Facade;
        }

        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        var card = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == name);
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not Spell)
        {
            offer.ExpectedKinds.Should().NotContain(nameof(ChooseXCommand));
            var command = offer.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                ? LiveTable.Cast(card) : Plain(offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var spell = (Spell)live.LiveStack.Top!;
        spell.ManaSpent.DistinctColors.Should().HaveCount(colors);
        spell.ChosenX.Should().BeNull();
        live.GetStateFor(live.Alice.Id)!.Stack.Should().ContainSingle().Which.Description.Should().Be(name);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(save, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var restoredOffer = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restoredOffer = newer;
        ((Spell)replay.LiveStack.Top!).ManaSpent.Should().Be(spell.ManaSpent);
        (await Finish(replay, replayPrompts, restoredOffer)).Should().Equal(await Finish(live, prompts, offer));

        async Task<PromptDto> Next(Channel<PromptDto> queue) => await queue.Reader.ReadAsync(stop.Token);

        async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }, stop.Token).WaitAsync(stop.Token);
            return await Next(queue);
        }

        async Task<Guid[]> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            var startingHand = facade.Alice.Zones.Hand.Count;
            var startingLife = facade.Alice.LifeTotal;
            while (facade.LiveStack.Count > 0 || facade.LiveStack.CurrentlyResolving is not null)
                prompt = await Answer(facade, queue, prompt, Plain(prompt));
            facade.Alice.Zones.Hand.Count.Should().Be(startingHand + netHand);
            facade.Alice.LifeTotal.Should().Be(startingLife - loss);
            return facade.Alice.Zones.Hand.CardsView.Select(card => card.InstanceId).ToArray();
        }

        static GameCommand Plain(PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand))) return new MulliganCommand(true);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            if (prompt.ChoiceView is { } choice)
                return new ChoiceCommand(choice.Kind, [prompt.ChoiceOptions!.First().Id]);
            return new PassPriorityCommand();
        }
    }
}
