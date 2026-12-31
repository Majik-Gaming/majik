using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Commands;
using Majik.Core.Game;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Activate only if <condition>" on the activated frame (CR 602.5b, #6545 step 1, the slot #6175 also uses): the condition
/// is a <see cref="ConditionDef"/> in <see cref="TimingDef.If"/>, asked for the player who would activate the ability as the
/// ability is offered, activated or paid for, and never again once it is on the stack (it is no intervening "if", CR 603.4).
/// </summary>
public sealed class ActivatedConditionTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Family = "frame.activated";
    private const string Conditioned = "conditioned";
    private const string Pump = "{1}: Creatures you control get +7/+7 until end of turn.";
    private const string Four = "if you control a creature with power 4 or greater";
    private const string Another = "if you control another creature with power 4 or greater";

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Conditioned)]
    public async Task IsOfferedOnlyWhileTheConditionHolds()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(Four));
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "3");
        Assert.False(Offered(game, game.Alice, ability));
        await Refused(game, game.Alice, ability);

        CountersService.Add(giant, CounterType.PlusOnePlusOne, 1);
        Assert.True(Offered(game, game.Alice, ability));
        CountersService.Remove(giant, CounterType.PlusOnePlusOne);
        Assert.False(Offered(game, game.Alice, ability));
        await Refused(game, game.Alice, ability);

        CountersService.Add(giant, CounterType.PlusOnePlusOne, 1);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.Equal(9, source.GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Conditioned)]
    public void OnlyThePlayerWhoWouldActivateCounts()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var line = Line(Four);
        var alices = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, line);
        var carols = Install((Permanent)game.Place(game.Carol, "Grizzly Bears"), game.Carol, line);
        foreach (var seat in game.Players) game.AddMana(seat, "2");
        CountersService.Add((Permanent)game.Place(game.Bob, "Hill Giant"), CounterType.PlusOnePlusOne, 1);
        foreach (var active in game.Players)
        {
            game.SetTurn(active);
            Assert.False(Offered(game, game.Alice, alices));
            Assert.False(Offered(game, game.Carol, carols));
        }

        CountersService.Add((Permanent)game.Place(game.Carol, "Hill Giant"), CounterType.PlusOnePlusOne, 1);
        foreach (var active in game.Players)
        {
            game.SetTurn(active);
            Assert.False(Offered(game, game.Alice, alices));
            Assert.True(Offered(game, game.Carol, carols));
        }
    }

    [Fact]
    public void ALayerEffectCountsWhileItLasts()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Four));
        game.AddMana(game.Alice, "1");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        Assert.False(Offered(game, game.Alice, ability));
        var anthem = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        Assert.Equal(4, giant.GetEffectivePower());
        Assert.True(Offered(game, game.Alice, ability));
        game.Leave(anthem, ZoneType.Graveyard);
        Assert.Equal(3, giant.GetEffectivePower());
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public void AnOpponentsCreatureNeverCounts()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Four));
        game.AddMana(game.Alice, "1");
        CountersService.Add((Permanent)game.Place(game.Bob, "Hill Giant"), CounterType.PlusOnePlusOne, 1);
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public void AnotherLeavesTheSourceOut()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
        var ability = Install(source, game.Alice, Line(Another));
        game.AddMana(game.Alice, "1");
        Assert.False(Offered(game, game.Alice, ability));
        var other = (Permanent)game.Place(game.Alice, "Hill Giant");
        Assert.False(Offered(game, game.Alice, ability));
        CountersService.Add(other, CounterType.PlusOnePlusOne, 1);
        Assert.True(Offered(game, game.Alice, ability));
    }

    [Fact]
    public async Task ALongerOrderOfTheSameClausesIsOfferedTheSameWay()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var sorcery = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Four + " and only as a sorcery"));
        var once = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line("once each turn and only " + Four));
        game.AddMana(game.Alice, "4");
        game.SetTurn(game.Alice);
        Assert.False(Offered(game, game.Alice, sorcery));
        Assert.False(Offered(game, game.Alice, once));
        CountersService.Add(giant, CounterType.PlusOnePlusOne, 1);
        Assert.True(Offered(game, game.Alice, sorcery));
        Assert.True(Offered(game, game.Alice, once));
        game.SetTurn(game.Alice, StepStateType.BeginningOfCombat);
        Assert.False(Offered(game, game.Alice, sorcery));
        Assert.True(Offered(game, game.Alice, once));
        Assert.True(await game.ActivateAsync(game.Alice, once));
        Assert.False(Offered(game, game.Alice, once));
    }

    [Fact]
    public async Task AVehicleIsNoCreatureUntilItIsCrewed()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Four));
        var vehicle = (Permanent)game.Place(game.Alice, "Skysovereign, Consul Flagship");
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "1");
        // CR 301.7: printed power 6, and still no creature.
        Assert.False(Offered(game, game.Alice, ability));
        var crew = vehicle.Abilities.OfType<ActivatedAbility>().First(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);
        Assert.True(await game.ActivateAsync(game.Alice, crew));
        await game.ResolveAsync();
        Assert.True(Offered(game, game.Alice, ability));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Conditioned)]
    public async Task TheConditionIsNotAskedAgainOnceTheAbilityIsOnTheStack()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(Four));
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(giant, CounterType.PlusOnePlusOne, 1);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        game.Leave(giant, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(9, source.GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Conditioned)]
    public async Task TheSourceLeavingBeforeResolutionDoesNotUndoIt()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(Four));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(9, ally.GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Conditioned)]
    public async Task ACreatureSacrificedAsTheCostMayBeTheOneThatMakesItLegal()
    {
        using var scene = new Scene();
        var game = scene.Game;
        await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var source = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(Four, "Sacrifice this creature" + Pump[3..]));
        Assert.True(Offered(game, game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(ZoneType.Exile, source.Zone);
        await game.ResolveAsync();
        Assert.Equal(9, ally.GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Conditioned)]
    public async Task ANewControllerCountsItsOwnCreaturesAndNotTheOldOnes()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(Four));
        CountersService.Add((Permanent)game.Place(game.Alice, "Hill Giant"), CounterType.PlusOnePlusOne, 1);
        var theirs = (Permanent)game.Place(game.Carol, "Hill Giant");
        game.AddMana(game.Alice, "2");
        game.AddMana(game.Carol, "2");
        Assert.True(Offered(game, game.Alice, ability));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        game.SetTurn(game.Carol);
        Assert.False(Offered(game, game.Carol, ability));
        CountersService.Add(theirs, CounterType.PlusOnePlusOne, 1);
        Assert.True(Offered(game, game.Carol, ability));
        Assert.True(await game.ActivateAsync(game.Carol, ability));
        await game.ResolveAsync();
        Assert.Equal(9, source.GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Conditioned)]
    public void ACopyAsksItsOwnControllersCreatures()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        const string name = "Copy Probe";
        var frame = Read(Line(Four), name);
        var definition = CardDefinition.Creature(name, "{1}{G}", 2, 2).WithAbility(frame).Build();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        CountersService.Add((Permanent)game.Place(game.Carol, "Hill Giant"), CounterType.PlusOnePlusOne, 1);
        game.AddMana(game.Alice, "1");
        game.AddMana(game.Carol, "1");
        Assert.False(Offered(game, game.Alice, ability));
        var copy = TokenFactory.CreateCopies(source, game.Carol, 1, game.Services.Zones).Single();
        var copied = Assert.Single(copy.EffectiveAbilities.OfType<ActivatedAbility>());
        Assert.True(Offered(game, game.Carol, copied));
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public void AGrantedAbilityIsJudgedForTheObjectThatHasIt()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var line = Line(Another);
        var bearer = (Permanent)game.Place(game.Carol, "Hill Giant");
        CountersService.Add(bearer, CounterType.PlusOnePlusOne, 1);
        var granting = game.Place(game.Carol, "Agatha's Soul Cauldron");
        var from = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Exile);
        Install(from, game.Alice, line);
        var granted = Assert.Single(GrantedActivatedAbilities.For([from], bearer, game.Carol, granting,
            card => new CardEntity { Name = card, OracleText = line }).Cast<ActivatedAbility>());
        bearer.AddAbility(granted);
        game.AddMana(game.Carol, "1");
        // The bearer has power 4 but is not another creature than itself.
        Assert.False(Offered(game, game.Carol, granted));
        CountersService.Add((Permanent)game.Place(game.Carol, "Hill Giant"), CounterType.PlusOnePlusOne, 1);
        Assert.True(Offered(game, game.Carol, granted));
    }

    [Fact]
    public void AForkAndAForkOfTheForkAskTheirOwnBoards()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        Install(source, game.Alice, Line(Four));
        game.AddMana(game.Alice, "1");
        var fork = SandboxGame.From(game.Players, new GameRandom(6545), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var alice = fork.State.Players[0];
        var copied = Assert.Single(fork.State.CardMap[source.InstanceId].Abilities.OfType<ActivatedAbility>());
        using (fork.Driver.Open())
        {
            Assert.False(ActivationLegality.Check(copied, alice, fork.Driver.ContextFor(alice)).IsValid);
            CountersService.Add((Permanent)fork.State.CardMap[giant.InstanceId], CounterType.PlusOnePlusOne, 1);
            Assert.True(ActivationLegality.Check(copied, alice, fork.Driver.ContextFor(alice)).IsValid);
        }

        var again = SandboxGame.From(fork.State.Players, new GameRandom(6546), _ => new ScriptedAgent { PlainAnswers = true },
            fork.State.Stack, fork.Driver.ContextFor(alice).TurnState, game.Services.Cards);
        var twice = Assert.Single(again.State.CardMap[source.InstanceId].Abilities.OfType<ActivatedAbility>());
        var aliceAgain = again.State.Players[0];
        using (again.Driver.Open())
        {
            Assert.True(ActivationLegality.Check(twice, aliceAgain, again.Driver.ContextFor(aliceAgain)).IsValid);
            CountersService.Remove((Permanent)again.State.CardMap[giant.InstanceId], CounterType.PlusOnePlusOne);
            Assert.False(ActivationLegality.Check(twice, aliceAgain, again.Driver.ContextFor(aliceAgain)).IsValid);
        }

        // The game the forks came from is untouched.
        Assert.False(Offered(game, game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
    }

    [Fact]
    public async Task ARestoredGameJudgesTheConditionOnTheRestoredBoard()
    {
        const int seed = 6545;
        var line = Line(Four, "{1}: This creature gets +1/+1 until end of turn.");
        LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Hill Giant", "Plains"]), new Seat());
            table.KeepOpeningHands = true;
            Install((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears"), table.Alice, line);
            CountersService.Add((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant"), CounterType.PlusOnePlusOne, 1);
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        GameSnapshot? saved = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (saved is not null || prompt.PlayerId != table.Alice.Id ||
                !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || table.StackCount != 0 ||
                source.GetEffectivePower() != 3) return;
            saved = live.SaveSnapshot();
            fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)), maxTurns: 3);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade, _ => { }).WaitAsync(HangGuard.Bound);
        Assert.Equal(fingerprint, StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));
        var replayed = Assert.Single(restored.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == source.Name)
            .Abilities.OfType<ActivatedAbility>());
        var context = restored.Driver!.ContextFor(restored.Alice);
        Assert.True(ActivationLegality.Check(replayed, restored.Alice, context).IsValid);
        // The condition is about to change: the restored game asks its own giant, not the one it was saved from.
        CountersService.Remove((Permanent)restored.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Hill Giant"),
            CounterType.PlusOnePlusOne);
        Assert.False(ActivationLegality.Check(replayed, restored.Alice, restored.Driver!.ContextFor(restored.Alice)).IsValid);
        Assert.True(ActivationLegality.Check(ability, table.Alice, live.Driver!.ContextFor(table.Alice)).IsValid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCheckAllocatesNothingWithoutAConditionAndOneScopeWithOne(bool scale)
    {
        using var scene = new Scene();
        var game = scene.Game;
        var plain = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Pump);
        var conditioned = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Four));
        // 30 conditioned abilities on lands' worth of sources, 40 creatures to scan, none of power 4: the worst case, no early stop.
        var many = new List<ActivatedAbility>();
        if (scale)
        {
            for (var i = 0; i < 40; i++) game.Place(game.Alice, "Grizzly Bears");
            for (var i = 0; i < 30; i++) many.Add(Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Four)));
        }

        game.AddMana(game.Alice, "1");
        var ctx = game.Context(game.Alice);
        var checks = scale ? 4 : 32;
        long Measure(IReadOnlyList<ActivatedAbility> abilities, int limit) => AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < checks; i++)
                for (var at = 0; at < abilities.Count; at++) _ = abilities[at].CanActivateNow(game.Alice, ctx);
        }).AtMost(limit * checks * abilities.Count) / (checks * abilities.Count);

        var without = Measure([plain], limit: 0);
        var with = Measure(scale ? many : [conditioned], limit: 32);
        output.WriteLine($"{(scale ? "30 on 70 creatures" : "one on 3")}: {without} bytes/check without a condition, {with} with one.");
    }

    [Theory]
    [InlineData(Four)]
    [InlineData(Four + " and only as a sorcery")]
    [InlineData("as a sorcery and only " + Four)]
    [InlineData(Four + " and only once each turn")]
    [InlineData("once each turn and only " + Four)]
    [InlineData("during your turn and only " + Four)]
    [InlineData(Four + " and only during your turn")]
    [InlineData(Four + " and only as a sorcery and only once each turn")]
    [InlineData("as a sorcery and only once each turn and only " + Four)]
    [InlineData("if you control three or more artifacts")]
    public void TheWordsComeBackInTheOrderTheyWerePrinted(string rider)
    {
        var line = Line(rider);
        var frame = Read(line, "Probe");
        Assert.NotNull(frame.Timing.If);
        Assert.Equal(line, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
    }

    [Theory]
    [InlineData("as a sorcery and only if you control a creature with power 4 or greater and only once each turn")]
    [InlineData("if the moon is full")]
    [InlineData("if you control a creature with power 4 or greater and only if you control a Swamp")]
    [InlineData("if you control a creature with power 4 or greater and only as a sorcery and only as a sorcery")]
    [InlineData("if you control a creature with power 4 or greater, and only as a sorcery")]
    public void AnUnreadOrUnorderedClauseRefusesTheWholeLine(string rider) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(Line(rider), new CardEntity { Name = "Probe", TypeLine = "Creature" }, out _));

    [Fact]
    public void AnAbilityWordIsKeptOnlyWhenTheLineHasTheConditionItStandsFor()
    {
        var card = new CardEntity { Name = "Probe", TypeLine = "Creature" };
        var withCondition = "Formidable — " + Line(Four);
        var frame = Assert.IsType<ActivatedAbilityDef>(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(withCondition, card, out _));
        Assert.Equal("Formidable", frame.FlavorWord);
        Assert.Equal(withCondition, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
        // A word with no condition stays unread (CR 207.2c: it would hide a rule), as does a keyword in its place.
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>("Formidable — " + Pump, card, out _));
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>("Channel — " + Line(Four), card, out _));
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>("Boast — " + Line(Four), card, out _));
    }

    private static string Line(string rider, string activation = Pump) => $"{activation} Activate only {rider}.";

    private static ActivatedAbilityDef Read(string line, string name) =>
        Assert.IsType<ActivatedAbilityDef>(Grammar.Engine.ReadLine<ActivatedAbilityDef>(line,
            new CardEntity { Name = name, TypeLine = "Creature", OracleText = line }, out _));

    private static ActivatedAbility Install(Permanent source, Player controller, string line)
    {
        var ability = Read(line, source.Name).Bind(source, controller, line);
        source.AddAbility(ability);
        return ability;
    }

    /// <summary>Whether the ability is offered to the seat, and the same on both routes: the check the engine
    /// judges a command by and the list a person or the bot is offered from.</summary>
    private static bool Offered(TestGame game, Player seat, ActivatedAbility ability)
    {
        var ctx = game.Context(seat);
        var valid = ActivationLegality.Check(ability, seat, ctx).IsValid;
        var legal = PriorityLegalActions.Build(ctx, game.Services.Effects);
        Assert.Equal(valid, legal.ActivatableAbilities.Any(item => item.AbilityId == ability.Id));
        return valid;
    }

    private static async Task Refused(TestGame game, Player player, ActivatedAbility ability)
    {
        var mana = player.ManaPool.Total;
        var stack = game.Services.Stack.GetAll().ToArray();
        Assert.False(await game.ActivateAsync(player, ability));
        Assert.Equal(mana, player.ManaPool.Total);
        Assert.Equal(stack, game.Services.Stack.GetAll().ToArray());
    }
}

[Trait("Category", "Guard")]
public sealed class ActivatedConditionPoolGuardTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData("{T}, Tap an untapped creature you control: This creature gets +1/+1 until end of turn.")]
    [InlineData("{1}{R}: Target creature can't block this turn.")]
    [InlineData("{R}: This creature gains first strike until end of turn.")]
    public void EveryFamilyThatReadsAConditionedLinePrintsTheCondition(string plain)
    {
        // A family reads a line the card prints: the same card with the words added is the line a condition would stand on.
        CardEntity Printing(string text) => new() { Name = "Probe", TypeLine = "Creature — Elf", OracleText = text, Power = "1", Toughness = "1" };
        var card = Printing(plain);
        var families = NodeFamilyRegistry.Discover(typeof(WholeLineFamily).Assembly).OfType<WholeLineFamily>().ToList();
        var readers = families.Where(family => family.Read(card, plain) is not null).Select(family => family.Name).ToList();
        Assert.NotEmpty(readers);
        var conditioned = plain + " Activate only if you control a creature with power 4 or greater.";
        var with = Printing(conditioned);
        Assert.NotNull(Grammar.Engine.ReadLine<ActivatedAbilityDef>(conditioned, with, out _));
        foreach (var family in families)
            if (family.Read(with, conditioned) is { } reading)
                Assert.Equal(conditioned, family.TryRender(reading));
    }

    /// <summary>The two-part lines have their own reader in the combat-restriction family, not the frame's (#6545).</summary>
    [Theory]
    [InlineData("{1}{U}: Target creature gets +1/+0 until end of turn and can't be blocked this turn.")]
    [InlineData("{1}{U}, {T}: Put a +1/+1 counter on target creature. That creature can't be blocked this turn.")]
    public void ATwoPartRestrictionLineWithAConditionIsRefused(string plain)
    {
        CardEntity Printing(string text) => new() { Name = "Probe", TypeLine = "Creature — Elf", OracleText = text, Power = "1", Toughness = "1" };
        var conditioned = plain + " Activate only if you control a creature with power 4 or greater.";
        Assert.NotNull(CombatRestrictionThisTurnFamily.ReadFrame(Printing(plain), plain));
        Assert.Null(CombatRestrictionThisTurnFamily.ReadFrame(Printing(conditioned), conditioned));
    }

    /// <summary>The class guard: whatever frame a family defines for a line of the pool, the same frame with a condition is written
    /// and printed by no family that would leave the condition out (a card without its "Activate only if" is a wrong card).</summary>
    [Fact]
    public void NoFamilyWritesOrPrintsAConditionedFrameWithoutItsCondition()
    {
        var families = NodeFamilyRegistry.Discover(typeof(WholeLineFamily).Assembly).OfType<WholeLineFamily>().ToList();
        var writers = NodeFamilyRegistry.Discover(typeof(WholeLineFamily).Assembly).OfType<IAbilitySourceWriter>().ToList();
        var condition = new ConditionDef.YouAreTheMonarch();
        var seen = new HashSet<ActivatedAbilityDef>();
        var dropped = new List<string>();
        var conditionedCount = 0;
        foreach (var card in Majik.Core.Api.Tests.Catalog.AbilityCatalog.Pool())
        {
            foreach (var line in PrintedLines.Of(card))
            {
                if (line.Number == 0 || !line.Text.Contains(": ", StringComparison.Ordinal)) continue;
                foreach (var family in families)
                {
                    if (family.Read(card, line.Text) is not { } reading || family.Define(reading) is not { } abilities) continue;
                    foreach (var frame in abilities.OfType<ActivatedAbilityDef>())
                    {
                        if (frame.Timing.If is not null || !seen.Add(frame)) continue;
                        if (frame.Timing.AnyPlayerMayActivate)
                        {
                            Assert.Throws<ArgumentException>(() =>
                                TimingDef.Of(frame.Timing.Window, frame.Timing.Limit, condition, anyPlayerMayActivate: true));
                            continue;
                        }
                        conditionedCount++;
                        var conditioned = new ActivatedAbilityDef(frame.Costs, frame.Targets, frame.Effect,
                            TimingDef.Of(frame.Timing.Window, frame.Timing.Limit, condition), frame.FlavorWord)
                        { Boast = frame.Boast, MaxSpeed = frame.MaxSpeed, ActivatedFrom = frame.ActivatedFrom };
                        foreach (var writer in writers)
                        {
                            if (writer.TryWriteAbility(conditioned, card.Name) is { } call
                                && !call.ToString().Contains(nameof(ConditionDef.YouAreTheMonarch), StringComparison.Ordinal))
                                dropped.Add($"{writer.GetType().Name} writes {card.Name}: {line.Text}");
                            if (writer.TryPrintAbility(conditioned) is { } printed
                                && !printed.Contains("if you're the monarch", StringComparison.Ordinal))
                                dropped.Add($"{writer.GetType().Name} prints {card.Name}: {line.Text}");
                        }
                    }
                }
            }
        }

        output.WriteLine($"Distinct activated frames tried: {conditionedCount}. Shared frames refused: {seen.Count - conditionedCount}.");
        Assert.True(conditionedCount > 100);
        Assert.Empty(dropped);
    }

    [Fact]
    public void TheFrameReadsTheConditionOfEveryLineItClaimsAndPrintsItBack()
    {
        var read = new List<string>();
        foreach (var card in Majik.Core.Api.Tests.Catalog.AbilityCatalog.Pool())
        {
            foreach (var printed in PrintedLines.Of(card))
            {
                var text = printed.Text;
                var restriction = text.IndexOf(". " + ActivationRestrictionText.Prefix, StringComparison.Ordinal);
                if (printed.Number == 0 || restriction < 0 || !text.EndsWith('.')) continue;
                var rider = text[(restriction + 2 + ActivationRestrictionText.Prefix.Length)..^1];
                if (!rider.Contains("if ", StringComparison.Ordinal)) continue;
                var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(printed, card, out var session);
                if (frame is null) continue;
                Assert.NotNull(frame.Timing.If);
                Assert.Equal(text, session.Render(NodeKind.Ability, frame));
                read.Add($"{card.Name}: {text}");
            }
        }

        foreach (var line in read) output.WriteLine(line);
        output.WriteLine($"Conditioned lines read whole: {read.Count}.");
        Assert.True(read.Count > 0);
    }
}
