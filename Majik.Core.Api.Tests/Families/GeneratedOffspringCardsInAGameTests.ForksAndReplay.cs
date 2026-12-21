using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;
using static Majik.Core.Api.Tests.Families.PrintedOffspringInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GeneratedOffspringCardsInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BanditSpellCopiesInheritOnlyTheOriginalsOwnPaidChoice(bool pay)
    {
        using var game = new TestGame(carol: new());
        var card = (Permanent)game.Place(game.Alice, Bandit, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        await Cast(game, game.Alice, card, pay);
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        SpellCopier.PushCopyOfTopSpell(stack, original, game.Carol);
        SpellCopier.PushCopyOfTopSpell(stack, Assert.IsType<Spell>(stack.Top), game.Carol);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Bob, counter, original));

        var fork = Fork(game);
        await Resolve(fork);
        await game.ResolveAsync();
        foreach (var seat in new[] { game.Carol, fork.Game.Players[2] })
        {
            var copies = Children(seat, Bandit);
            Assert.Equal(pay ? 4 : 2, copies.Length);
            Assert.Equal(2, copies.Count(copy => Stats(copy) == (2, 2) && copy.WasOffspringPaid == pay));
            Assert.Equal(pay ? 2 : 0, copies.Count(copy => Stats(copy) == (1, 1) && !copy.WasOffspringPaid));
        }
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand);
        game.AddMana(game.Alice, "RRR");
        await Cast(game, game.Alice, card, pay: false);
        await game.ResolveAsync();
        Assert.False(card.WasOffspringPaid);
        Assert.Empty(Children(game.Alice, Bandit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BanditsDepartedObjectKeepsItsOwnFiringInWaitingAndStackedForks(bool stacked)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Bandit, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        await Cast(game, game.Alice, card, pay: true);
        await Enter(game);
        var entrant = card.Ref;
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Leave(card, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.NotEqual(entrant, card.Ref);

        var fork = Fork(game);
        Assert.Equal(stacked ? 0 : 1, fork.Game.Services.Triggers.PendingCount);
        if (stacked)
            Assert.Equal(entrant, Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top).SourceObject);
        await Resolve(fork);
        await game.ResolveAsync();
        foreach (var seat in new[] { game.Alice, fork.Game.Players[0] })
            AssertBandit(Assert.Single(Children(seat, Bandit)), size: 1);
        Assert.Empty(Children(game.Bob, Bandit));
        Assert.Empty(Children(fork.Game.Players[1], Bandit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalAndPaidOffersReplayThroughTheFirstStrikeReceipts(bool pay)
    {
        const int seed = 702175;
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 5, rng: new GameRandom(seed));
        var offer = await Next(livePrompts);
        var chosen = false;
        while (live.LiveStack.Top is not TriggeredAbility { TriggeringAmount: not null })
        {
            var cast = offer.LegalActions?.CastOptions?.FirstOrDefault(option =>
                option.Id == (pay ? "normal-offspring:0" : "normal"));
            var attackers = live.Alice.Zones.Battlefield.GetCards().Where(card => card.Name == Bandit)
                .Where(card => offer.AttackOptions?.Any(option => option.AttackerId == card.InstanceId) == true).ToArray();
            GameCommand command;
            if (!chosen && cast is not null && offer.PlayerId == live.Alice.Id)
            {
                Assert.Equal(pay ? "{3}{R}" : "{2}{R}", cast.ManaCost);
                command = new CastSpellCommand(cast.CardInstanceId, [], null, null, CastOptionId: cast.Id);
                chosen = true;
            }
            else if (attackers.Length > 0)
                command = new DeclareAttackersCommand([.. attackers.Select(card => new AttackerDeclarationDto(card.InstanceId, live.Bob.Id))]);
            else if (offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else
                command = SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, livePrompts, offer, command);
        }

        Assert.True(chosen);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(pay ? [1, 2] : new[] { 2 }, Receipts(live).Select(receipt => receipt.Amount!.Value).Order());
        Assert.Equal(Receipts(live), Receipts(replay));
        Assert.Equal(await Finish(live, livePrompts, offer), await Finish(replay, replayPrompts, restored));

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Hand: [Bandit], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]),
                new Seat()).Facade;
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
        {
            while (game.CurrentPhase == StepStateType.CombatDamage)
                prompt = await Answer(game, queue, prompt, new PassPriorityCommand());
            var tokens = Children(game.Alice, PredefinedToken.Treasure.TokenName);
            Assert.Equal(pay ? 3 : 2, tokens.Length);
            Assert.All(tokens, token => Assert.True(token.IsTapped));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    private static (ObjectRef? Source, Guid Controller, Guid? Target, int? Amount)[] Receipts(GameFacade game) =>
        [.. game.LiveStack.TargetableEntries().OfType<StackEntry>().Select(entry => entry.Object).OfType<TriggeredAbility>()
            .Select(trigger => (trigger.SourceObject, trigger.Controller.Id, trigger.TriggeringPlayer?.Id, trigger.TriggeringAmount))];

    private static SandboxGame Fork(TestGame game)
    {
        var fork = SandboxGame.From(game.Players, new GameRandom(702175), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        return fork;
    }

    private static async Task Resolve(SandboxGame fork)
    {
        using var scope = fork.UncheckedDriver.Open();
        await fork.UncheckedDriver.PriorityRoundAsync();
    }
}
