using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The same line at a table: what other seats see, a seat leaving at the prompt, save and replay, a fork,
/// a bot, a copy and a new controller.</summary>
public sealed partial class LookAndTakeActivationInAGameTests
{
    // Distinct names, none of them in a deck filler, so a name in a view is one of these cards.
    private static readonly string[] Table =
        ["Grizzly Bears", "Shivan Dragon", "Hill Giant", "Craw Wurm", "Llanowar Elves", "Wood Elves", "Scavenging Ooze",
         "Reclamation Sage", "Elvish Mystic"];

    [Fact]
    public async Task OtherSeatsSeeOnlyTheRevealedCard()
    {
        var run = await Play(Position(), pick: prompt => prompt.Candidates!.Single().InstanceId);

        Assert.Empty(run.Table.Problems);
        Assert.Equal(run.Table.Alice.Id, run.Prompt.PlayerId);
        Assert.Equal(7, run.Prompt.LibraryView!.Count);
        var reveal = Assert.Single(run.Reveals);
        Assert.Equal("Shivan Dragon", reveal.Card.Name);
        Assert.Null(reveal.Viewers);
        // What the other seat and a spectator are sent: the state while the prompt is open, and every event.
        foreach (var view in new[] { run.OpponentView }.Concat(run.OtherEvents))
            foreach (var hidden in Table.Where(name => name != "Shivan Dragon"))
                Assert.DoesNotContain(hidden, view, StringComparison.Ordinal);
        Assert.Contains(run.OtherEvents, sent => sent.Contains("Shivan Dragon", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ItSavesAtThePromptAndReplaysTheSeededOrder()
    {
        var run = await Play(Position(), pick: _ => null);

        Assert.Empty(run.Table.Problems);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(run.Saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sub = replay.SubscribePrompts(p =>
        {
            if (p.LibraryView is null) next.TrySetResult();
        });

        // The save was taken while the look was waiting: answer it in the replayed game.
        await replay.SubmitAsync(new ChooseLibraryPickCommand(null) { PlayerId = replay.Alice.Id }).WaitAsync(HangGuard.Bound);
        await next.Task.WaitAsync(HangGuard.Bound);

        Assert.Equal(run.Order, Names(replay));
    }

    [Fact]
    public async Task AForkLooksWithItsOwnRandomOrderAndLeavesTheLiveGameAlone()
    {
        using var game = new TestGame(seed: 342);
        var (orb, library) = Arrange(game, game.Alice, Table);
        game.AddMana(game.Alice, "{R}");
        var before = game.Alice.Zones.Library.CardsView.ToArray();

        var orders = new List<Guid[]>();
        for (var i = 0; i < 2; i++)
        {
            var fork = SandboxGame.From(game.Players, new GameRandom(342), _ =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                agent.QueueLibraryPick(_ => null);
                return agent;
            }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            var player = fork.State.PlayerFor(game.Alice);
            var source = (Permanent)fork.State.CardMap[orb.InstanceId];
            using (fork.Driver.Open())
            {
                Assert.True(await fork.Driver.ActAsync(player,
                    new PriorityAction.ActivateAbility(Assert.Single(source.Abilities.OfType<ActivatedAbility>()), [])));
                await fork.Driver.PriorityRoundAsync();
            }
            orders.Add(player.Zones.Library.CardsView.Select(c => c.InstanceId).ToArray());
        }

        Assert.Equal(orders[0], orders[1]);
        Assert.Equal(library.Skip(7).Select(c => c.InstanceId), orders[0].Take(2));
        Assert.Equal(before, game.Alice.Zones.Library.CardsView);
        Assert.False(orb.IsTapped);
    }

    [Fact]
    public async Task ASeatThatLeavesAtThePromptStopsTheAbility()
    {
        var table = Position(seats: 3);
        using var facade = table.Facade;
        var orb = table.In(table.Alice, ZoneType.Battlefield, Orb);
        var asked = false;
        table.CancelPrompt = prompt =>
        {
            if (prompt.LibraryView is null) return false;
            asked = true;
            _ = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(prompt => Activation(table, prompt, orb.InstanceId, ref _activatedAtThree));

        Assert.True(asked);
        Assert.Empty(table.Problems);
        Assert.True(table.Alice.HasLost);
        Assert.Empty(table.Alice.Zones.Hand.GetCards());
    }

    private bool _activatedAtThree;

    [Fact]
    public async Task ABotAnswersTheSamePrompt()
    {
        using var game = new TestGame();
        var (orb, library) = Arrange(game, game.Alice, Table);
        game.SetAgent(game.Alice, new HeuristicBotAgent());

        await Activate(game, game.Alice, orb);
        await game.ResolveAsync();

        Assert.Equal([library[1]], game.Alice.Zones.Hand.GetCards());
        Assert.Equal(8, game.Alice.Zones.Library.CardsView.Count());
    }

    [Fact]
    public async Task ACopyAndANewControllerLookAtTheirOwnLibrary()
    {
        using var game = new TestGame();
        var (orb, _) = Arrange(game, game.Alice, Table);
        var bobs = game.Place(game.Bob, "Shivan Dragon", ZoneType.Library);
        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), chosenTargets: null);
        var copy = (Permanent)Assert.Single(await TokenFactory.CreateCopiesAsync(orb, game.Bob, context));

        game.Script(game.Bob).QueueLibraryPick(cards => cards.Single());
        await Activate(game, game.Bob, copy);
        await game.ResolveAsync();
        Assert.Equal([bobs], game.Bob.Zones.Hand.GetCards());

        game.Services.Effects.Register(ControlEffects.Gain(orb, game.Bob));
        var next = game.Place(game.Bob, "Shivan Dragon", ZoneType.Library);
        game.Script(game.Bob).QueueLibraryPick(cards => cards.Single());
        await Activate(game, game.Bob, orb);
        await game.ResolveAsync();

        Assert.Equal([bobs, next], game.Bob.Zones.Hand.GetCards());
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
    }

    private sealed record Run(
        LiveTable Table, PromptDto Prompt, List<CardRevealedEvent> Reveals, string OpponentView, List<string> OtherEvents,
        GameSnapshot Saved, string[] Order);

    private static async Task<Run> Play(LiveTable table, Func<PromptDto, Guid?> pick)
    {
        var facade = table.Facade;
        var orb = table.In(table.Alice, ZoneType.Battlefield, Orb);
        var reveals = new List<CardRevealedEvent>();
        facade.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);
        PromptDto? asked = null;
        string? opponent = null;
        var sent = new List<string>();
        // Events up to the resolution: the cleanup discard after it is public and names a card.
        var resolved = false;
        using var events = facade.SubscribeEnvelopes(e =>
        {
            lock (sent)
                if (!resolved)
                    sent.AddRange(new[] { e.Spectator ?? e.Public, e.PerPlayer?.GetValueOrDefault(table.Bob.Id) ?? e.Public }
                    .Select(view => JsonSerializer.Serialize(view)));
        });
        GameSnapshot? saved = null;
        table.LibraryPickAnswer = prompt =>
        {
            asked = prompt;
            opponent = JsonSerializer.Serialize(facade.GetStateFor(table.Bob.Id));
            saved = facade.SaveSnapshot();
            return new ChooseLibraryPickCommand(pick(prompt));
        };
        var activated = false;
        string[]? order = null;

        await table.RunAsync(prompt =>
        {
            var command = Activation(table, prompt, orb.InstanceId, ref activated);
            if (command is null && asked is not null && order is null && facade.LiveStack.IsEmpty)
            {
                lock (sent) resolved = true;
                order = Names(facade);
            }
            return command;
        });

        return new Run(table, asked!, reveals, opponent!, sent, saved!, order!);
    }

    private static GameCommand? Activation(LiveTable table, PromptDto prompt, Guid orb, ref bool activated)
    {
        if (activated || !table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal
            || legal.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == orb) is not { } activation)
            return null;
        activated = true;
        return new ActivateAbilityCommand(orb, activation.AbilityId);
    }

    private static string[] Names(GameFacade facade) =>
        facade.Alice.Zones.Library.CardsView.Select(card => card.Name).ToArray();

    private static LiveTable Position(int seats = 2)
    {
        // The opening hand takes the first seven, so the seven looked at are the first seven of Table.
        var alice = new Seat(Battlefield: [Orb, "Mountain"], Library: [.. Enumerable.Repeat("Forest", 7), .. Table], Wastes: 0);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat());
        table.KeepOpeningHands = true;
        table.Seed = 34873;
        return table;
    }
}
