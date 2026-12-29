using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.TestSupport;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ActivatedCounterFollowUpInAGameTests
{
    internal static async Task Plays(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            await Play(name, seats, entries: 0, doubled: false, prevent: false, draw: false);
            await Play(name, seats, entries: 2, doubled: false, prevent: false, draw: true);
            await Play(name, seats, entries: 1, doubled: true, prevent: false, draw: true);
            await Play(name, seats, entries: 2, doubled: false, prevent: true, draw: false);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Guinan, Ancient Advisor", 2, 0, false, false, false)]
    [InlineData("Guinan, Ancient Advisor", 4, 2, false, false, true)]
    [InlineData("Guinan, Ancient Advisor", 2, 1, true, false, true)]
    [InlineData("Guinan, Ancient Advisor", 4, 2, false, true, false)]
    public Task DrawsForCountersActuallyPlaced(string name, int seats, int entries, bool doubled, bool prevent, bool draw) =>
        Play(name, seats, entries, doubled, prevent, draw);

    // CR 614.1c, 614.12: it enters with its counters, so it is a recent entrant, and they are not counters "put this way".
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureThatEnteredWithCountersGetsOneMore_AndItsOwnDoNotCountForTheDraw(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, "Guinan, Ancient Advisor"));
        foreach (var name in new[] { "Grizzly Bears", "Hill Giant" })
            ((Permanent)game.Place(you, name)).Counters.Add(CounterType.PlusOnePlusOne, 1);
        game.Place(you, "Forest", ZoneType.Library);
        game.AddMana(you, "1");

        var avatar = EnteredThisTurnInAGameTests.Build(game, "Avatar of the Resolute");
        await game.EnterAsync(you, avatar);
        Assert.Equal(2, avatar.Counters.Count(CounterType.PlusOnePlusOne));

        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(3, avatar.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyCountsAndDrawsForItsOwnController(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var copier = game.Players[^1];
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, "Guinan, Ancient Advisor"));
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        var originalEntrant = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
        var copiedEntrant = (Permanent)await game.EnterAsync(copier, "Grizzly Bears");
        await game.EnterAsync(copier, "Hill Giant");
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(copier, "Island", ZoneType.Library);
        game.AddMana(you, "1");

        Assert.True(await game.ActivateAsync(you, ability));
        OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
            copier, game.Services.EventBus);
        await game.ResolveAsync();

        Assert.Equal(1, originalEntrant.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, copiedEntrant.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Single(copier.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsWaitForACreatureThatCanReceiveCounters(int seats, bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, "Guinan, Ancient Advisor"));
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(you);
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        game.AddMana(you, "1");
        await game.EnterAsync(game.Players[^1], "Grizzly Bears");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        await game.EnterAsync(you, "Ornithopter");
        await game.EnterAsync(you, "Memnite");
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(ability, action.Ability);
    }

    private static async Task Play(string name, int seats, int entries, bool doubled, bool prevent, bool draw)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, name));
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        var older = (Permanent)game.Place(you, "Hill Giant");
        older.Counters.Add(CounterType.PlusOnePlusOne, 3);
        if (doubled) game.Place(you, "Doubling Season");
        var bodies = new List<Permanent>();
        for (var i = 0; i < entries; i++)
            bodies.Add((Permanent)await game.EnterAsync(i == 0 ? foe : you, "Grizzly Bears"));
        var toBlock = prevent ? bodies[^1] : null;
        if (toBlock is not null)
            game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
                (intent, _) => ReferenceEquals(intent.Target, toBlock),
                (intent, _) => intent with { Amount = 0 }));
        foreach (var permanent in bodies)
            if (permanent.Controller != you)
                game.Services.Effects.Register(ControlEffects.Gain(permanent, you));
        game.AddMana(you, "1");
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        var events = game.Record<CounterAddedEvent>();
        var visibleAtFirstPlacement = -1;
        game.Services.EventBus.Subscribe<CounterAddedEvent>(_ =>
        {
            if (visibleAtFirstPlacement < 0)
                visibleAtFirstPlacement = bodies.Sum(body => body.Counters.Count(CounterType.PlusOnePlusOne));
        });

        Assert.True(await game.ActivateAsync(you, ability));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(draw ? 1 : 0, you.Zones.Hand.Count);
        Assert.Equal(3, older.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(entries - (prevent ? 1 : 0), events.Count);
        Assert.Equal(events.Count == 0 ? -1 : events.Sum(placed => placed.Amount), visibleAtFirstPlacement);
        Assert.Equal(events.Count, events.Select(placed => placed.Target).Distinct().Count());
        foreach (var body in bodies)
            Assert.Equal(body == toBlock ? 0 : doubled ? 2 : 1, body.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
