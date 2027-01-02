using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedInstructionInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStackedProliferateTriggerResolvesInTheFork(bool copyToBob)
    {
        const string name = "Evolution Sage";
        using var game = new TestGame(carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        game.Place(game.Alice, name);
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Alice.GainEnergy(1);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        if (copyToBob)
        {
            game.Bob.GainEnergy(1);
            var entry = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableEntries()));
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
            game.Script(game.Bob).QueueChoice(_ => [game.Bob]);
        }
        var ids = game.Services.Stack.GetAll().Select(entry => entry.Id).ToArray();
        Assert.Equal(copyToBob ? 2 : 1, ids.Length);
        var fork = SandboxGame.From(game.Players, new GameRandom(12), chooser =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueChoice(_ => [chooser]);
            return agent;
        }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);

        Assert.True(fork.State.IsComplete);
        Assert.Equal(ids, fork.Game.Services.Stack.GetAll().Select(entry => entry.Id));
        var you = fork.State.PlayerFor(game.Alice);
        Assert.Equal(1, you.EnergyCounters);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(2, you.EnergyCounters);
        Assert.Equal(1, game.Alice.EnergyCounters);

        game.Script(game.Alice).QueueChoice(_ => [game.Alice]);
        await game.ResolveAsync();
        Assert.Equal(you.EnergyCounters, game.Alice.EnergyCounters);
        var copiedBob = fork.State.PlayerFor(game.Bob);
        Assert.Equal(copyToBob ? 2 : 0, copiedBob.EnergyCounters);
        Assert.Equal(copiedBob.EnergyCounters, game.Bob.EnergyCounters);
        Assert.True(fork.Game.Services.Stack.IsEmpty);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsChooseOnlyFavorableProliferation(bool client)
    {
        const string name = "Contagion Clasp";
        using var game = new TestGame(seed: 337, carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 337))
            : new HeuristicBotAgent());
        var source = (Permanent)game.Place(game.Alice, name);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var against = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var mixed = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        mixed.Counters.Add(CounterType.Stun);
        mixed.Counters.Add(CounterType.PlusOnePlusOne);
        against.Counters.Add(CounterType.PlusOnePlusOne);
        game.Alice.AddPoisonCounters(1);

        Assert.Equal(0, InstructionWorth.ActivationGain(ability, game.Context()));
        game.Carol.AddPoisonCounters(2);
        Assert.True(InstructionWorth.ActivationGain(ability, game.Context()) > 0);
        game.AddMana(game.Alice, "4");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal(3, game.Carol.PoisonCounters);
        Assert.Equal(1, game.Alice.PoisonCounters);
        Assert.Equal(1, mixed.Counters.Count(CounterType.Stun));
        Assert.Equal(1, mixed.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, against.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAddToTheirOwnChargeAndPoisonAnOpponentWithEnergy(bool client)
    {
        const string name = "Karn's Bastion";
        using var game = new TestGame(seed: 338, carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 338))
            : new HeuristicBotAgent());
        var ability = Assert.Single(((Permanent)game.Place(game.Alice, name)).Abilities.OfType<ActivatedAbility>());
        var own = (Permanent)game.Place(game.Alice, "Coretapper");
        var theirs = (Permanent)game.Place(game.Bob, "Coretapper");
        own.Counters.Add(CounterType.Charge);
        theirs.Counters.Add(CounterType.Charge);
        Assert.True(InstructionWorth.ActivationGain(ability, game.Context()) > 0);
        game.Bob.AddPoisonCounters(1);
        game.Bob.GainEnergy(3);

        game.AddMana(game.Alice, "4");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal(2, own.Counters.Count(CounterType.Charge));
        Assert.Equal(1, theirs.Counters.Count(CounterType.Charge));
        Assert.Equal(2, game.Bob.PoisonCounters);
        Assert.Equal(4, game.Bob.EnergyCounters);
    }

    [Fact]
    public void ACreatureIsNotTradedForTreasureWithNothingToCast()
    {
        const string name = "Ruthless Knave";
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        var outlet = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability =>
            ability.Definition is ActivatedAbilityDef { Effect: EffectDef.CreatePredefinedTokens });
        game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        game.AddMana(game.Alice, "2B");

        Assert.False(CreatureSacrificeActivationPolicy.WorthActivating(outlet, game.Alice, game.Players));
    }

    [Fact]
    public void TreasureTapCostKeepsAttackersAndBlockersAvailable()
    {
        const string name = "Prosperous Partnership";
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears");

        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        Assert.Equal(0, InstructionWorth.ActivationGain(activation, game.Context()));
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        Assert.True(InstructionWorth.ActivationGain(activation, game.Context()) > 0);
        game.Place(game.Bob, "Craw Wurm");
        Assert.Equal(0, InstructionWorth.ActivationGain(activation, game.Context()));
    }

    [Theory]
    [InlineData("{4}, {T}: Proliferate, then roll a die.")]
    [InlineData("{3}, {T}: That player investigates.")]
    [InlineData("{T}: Each opponent creates a Treasure token.")]
    [InlineData("{T}: Create a Treasure token for each creature you control with flying.")]
    [InlineData("{T}: Create a Treasure token, then roll a die.")]
    public void SharedInstructionsRefuseUnprovedSubjectsAndRiders(string words)
    {
        var row = new CardEntity { Name = "Instruction fixture", TypeLine = "Artifact", OracleText = words };
        Assert.Null(new SimpleActivationFamily().Read(row, words));
    }
}
