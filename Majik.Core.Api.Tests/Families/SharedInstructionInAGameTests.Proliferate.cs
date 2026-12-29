using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Keywords;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedInstructionInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task BastionChoosesFromTheCountersPresentAtResolution(int seats, bool choose)
    {
        const string name = "Karn's Bastion";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var bastion = (Permanent)game.Place(game.Alice, name);
        var opponent = game.Players.Last();
        var added = (Permanent)game.Place(opponent, "Grizzly Bears");
        var removed = (Permanent)game.Place(game.Alice, "Hill Giant");
        var unchosen = (Permanent)game.Place(game.Alice, "Craw Wurm");
        removed.Counters.Add(CounterType.PlusOnePlusOne);
        unchosen.Counters.Add(CounterType.PlusOnePlusOne);
        opponent.AddPoisonCounters(1);
        opponent.GainEnergy(1);
        var actions = game.Record<KeywordActionEvent>();
        game.AddMana(game.Alice, "4");

        var activation = Assert.Single(bastion.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, activation));
        Assert.True(bastion.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Empty(actions);

        removed.Counters.Remove(CounterType.PlusOnePlusOne);
        added.Counters.Add(CounterType.Hexproof);
        added.Counters.Add(CounterType.PlusOnePlusOne);
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Equal(3, options.Count);
            Assert.Contains(added, options);
            Assert.Contains(unchosen, options);
            Assert.Contains(opponent, options);
            return choose ? [added, opponent] : [];
        });

        await game.ResolveAsync();
        Assert.Equal(KeywordActionFamilies.Proliferate, Assert.Single(actions).Action);
        Assert.Equal(0, removed.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, unchosen.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(choose ? 2 : 1, added.Counters.Count(CounterType.Hexproof));
        Assert.Equal(choose ? 2 : 1, added.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(choose ? 2 : 1, opponent.PoisonCounters);
        Assert.Equal(choose ? 2 : 1, opponent.EnergyCounters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSacrificedSourceCanStillProliferateBeforePoisonEndsTheGame(int seats)
    {
        const string name = "Copper Longlegs";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        var opponent = game.Players.Last();
        opponent.AddPoisonCounters(9);
        opponent.GainEnergy(1);
        var stun = (Permanent)game.Place(game.Alice, "Hill Giant");
        stun.Counters.Add(CounterType.Stun);
        game.Services.Replacements.Register(new LambdaReplacement<PlayerCounterAddIntent>(
            (intent, _) => intent.Target == opponent && intent.Type == CounterType.Energy && intent.PutBy == game.Alice,
            (intent, _) => intent with { Amount = 2 }));
        var completed = false;
        game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
        {
            if (action.Action != KeywordActionFamilies.Proliferate) return;
            Assert.False(opponent.HasLost);
            Assert.Equal(10, opponent.PoisonCounters);
            Assert.Equal(3, opponent.EnergyCounters);
            Assert.Equal(2, stun.Counters.Count(CounterType.Stun));
            completed = true;
        });
        game.Script(game.Alice).QueueChoice(options => options);
        game.AddMana(game.Alice, "1G");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.False(completed);

        await game.ResolveAsync();
        Assert.True(completed);
        game.CheckStateBasedActions();
        Assert.True(opponent.HasLost);
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 5)]
    public async Task TheAffectedPlayerOrdersItsProliferateReplacements(bool addFirst, int total)
    {
        const string name = "Contagion Clasp";
        using var game = new TestGame(carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        target.Counters.Add(CounterType.PlusOnePlusOne);
        var replacements = game.Services.Replacements;
        replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == target, (intent, _) => intent with { Amount = intent.Amount * 2 }, tag: "Double"));
        replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == target, (intent, _) => intent with { Amount = intent.Amount + 1 }, tag: "Add one"));
        var orders = 0;
        replacements.OrderChooser = (affected, options) =>
        {
            Assert.Same(game.Bob, affected);
            Assert.Equal(2, options.Count);
            orders++;
            var first = addFirst ? "Add one" : "Double";
            var selected = options.ToList().FindIndex(label => label.StartsWith(first, StringComparison.Ordinal));
            Assert.InRange(selected, 0, options.Count - 1);
            return selected;
        };
        game.Script(game.Alice).QueueChoice(options => options);
        game.AddMana(game.Alice, "4");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(1, orders);
        Assert.Equal(total, target.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 614.16, 616.1: the player who proliferates puts the counters, on permanents and on players, one kind after another.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePlayerWhoProliferatesPutsEveryCounter(bool own)
    {
        const string name = "Karn's Bastion";
        using var game = new TestGame(carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        game.Place(own ? game.Alice : game.Bob, "Vorinclex, Monstrous Raider");
        var bastion = (Permanent)game.Place(game.Alice, name);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bear.Counters.Add(CounterType.PlusOnePlusOne);
        bear.Counters.Add(CounterType.Stun);
        game.Alice.GainEnergy(1);
        game.Carol.AddPoisonCounters(1);
        int[] Counts() => [bear.Counters.Count(CounterType.PlusOnePlusOne), bear.Counters.Count(CounterType.Stun),
            game.Alice.EnergyCounters, game.Carol.PoisonCounters];
        var before = Counts();
        game.Script(game.Alice).QueueChoice(options => options);
        game.AddMana(game.Alice, "4");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(bastion.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(before.Select(count => count + (own ? 2 : 0)), Counts());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProliferatingLoyaltyAndLoreReachesTheNextChapter(int seats)
    {
        const string name = "Karn's Bastion";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var bastion = (Permanent)game.Place(game.Alice, name);
        var walker = (Permanent)await game.EnterAsync(game.Alice, "Jace Beleren");
        var loyalty = walker.Counters.Count(CounterType.Loyalty);
        Assert.True(loyalty > 0);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, ChapterSagaGame.Chapters);
        await game.ResolveAsync();
        Assert.Equal(1, ChapterSagaGame.Lore(saga));
        Assert.Equal((1, 0, 0), ChapterSagaGame.Army(game.Alice));

        game.Script(game.Alice).QueueChoice(options => [walker, saga]);
        game.AddMana(game.Alice, "4");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(bastion.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(loyalty + 1, walker.Counters.Count(CounterType.Loyalty));
        Assert.Equal(2, ChapterSagaGame.Lore(saga));
        Assert.Equal((1, 1, 0), ChapterSagaGame.Army(game.Alice));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TappingKiloForAnotherCardsCostProliferatesOnce(int seats)
    {
        const string name = "Kilo, Apogee Mind";
        const string outlet = "Prosperous Partnership";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = Generated(name), [outlet] = Generated(outlet),
        });
        var kilo = (Permanent)game.Place(game.Alice, name);
        var source = (Permanent)game.Place(game.Alice, outlet);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Hill Giant");
        game.Alice.GainEnergy(1);
        var actions = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueChoice(options => options);
        game.Script(game.Alice).QueueChoice(options => options);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        Assert.True(kilo.IsTapped);
        Assert.Empty(actions);
        await game.ResolveAsync();

        Assert.Equal(KeywordActionFamilies.Proliferate, Assert.Single(actions).Action);
        Assert.Equal(2, game.Alice.EnergyCounters);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Treasure Token");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChoirmasterProliferatesForEachOfItsControllersCommanders(int seats)
    {
        const string name = "Norn's Choirmaster";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        game.Place(game.Alice, name);
        game.Place(game.Alice, "Plains", ZoneType.Library);
        var first = WatchedEntersOrAttacksEventGame.Designated(game, game.Alice, ZoneType.Hand, "Rograkh, Son of Rohgahh");
        var second = WatchedEntersOrAttacksEventGame.Designated(game, game.Alice, ZoneType.Hand, "Akiri, Line-Slinger");
        var opponent = WatchedEntersOrAttacksEventGame.Designated(game, game.Bob, ZoneType.Hand);
        game.Alice.GainEnergy(1);
        var actions = game.Record<KeywordActionEvent>();
        for (var i = 0; i < 4; i++) game.Script(game.Alice).QueueChoice(_ => [game.Alice]);

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(first, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            game.Services.Zones.MoveCard(opponent, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
            game.Services.Zones.MoveCard(second, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        }
        await game.ResolveAsync();
        Assert.Equal(3, game.Alice.EnergyCounters);
        Assert.Equal(2, actions.Count);

        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(5, game.Alice.EnergyCounters);
        Assert.Equal(4, actions.Count);
        Assert.All(actions, action => Assert.Equal(KeywordActionFamilies.Proliferate, action.Action));
    }

    [Theory]
    [InlineData("Plaguemaw Beast")]
    [InlineData("Throne of Geth")]
    public async Task ASourceCanTapAndThenSacrificeItselfForProliferate(string name)
    {
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        game.Place(game.Alice, name == "Throne of Geth" ? "Mind Stone" : "Grizzly Bears");
        source.ClearSummoningSickness();
        game.Alice.GainEnergy(1);
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Contains(source, options);
            return [source];
        });
        game.Script(game.Alice).QueueChoice(options => [game.Alice]);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        await game.ResolveAsync();

        Assert.Equal(2, game.Alice.EnergyCounters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGeneratedSpellProliferatesBeforeItDraws(int seats)
    {
        const string name = "Contentious Plan";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        game.SetTurn(game.Alice);
        game.Alice.GainEnergy(1);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var top = game.Place(game.Alice, "Island", ZoneType.Library);
        var energyAtDraw = 0;
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Card == top) energyAtDraw = game.Alice.EnergyCounters;
        });
        game.Script(game.Alice).QueueChoice(options => options);
        game.AddMana(game.Alice, "1U");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(2, energyAtDraw);
        Assert.Equal(ZoneType.Hand, top.Zone);
    }
}
