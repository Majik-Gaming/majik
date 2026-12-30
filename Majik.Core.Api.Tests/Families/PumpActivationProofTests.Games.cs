using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PumpActivationProofTests
{
    private const string Accursed = "Lord of the Accursed";
    private const string Escort = "Dauntless Escort";
    private const string Thopter = "Flowstone Thopter";
    private const string Automaton = "Hopping Automaton";
    private const string Invoker = "Glintwing Invoker";
    private const string Torturer = "Cabal Torturer";
    private const string Herder = "Elvish Herder";
    private const string Ascent = "Arnjlot's Ascent";
    private const string Zombie = "Walking Corpse";

    private const int AnnouncedX = 3;

    // "target creature gets -0/-X", "Drana gets +X/+0": who, then the change of power and of toughness.
    [GeneratedRegex(@"(?<target>target creature )?(?:\S+ )?gets (?<ps>[+-])(?<p>X|\d+)/(?<ts>[+-])(?<t>X|\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PrintedChange();

    // CR 107.3a, 601.2b, 611.2c: X is announced with the activation, and each change the line prints uses it.
    internal static async Task PlayAnnouncedX(TestGame game, Player you, Player foe, Permanent source,
        ActivatedAbility ability, ActivatedAbilityDef frame, string text)
    {
        var target = Put(game, foe, "Craw Wurm");
        var (ofTarget, ofSource) = (Stats(target), source is Creature ? Stats(source) : default);
        // The other prices the line prints: something to discard, counters to remove.
        new PumpGame(game, you, source, frame).PreparePayment();
        var mana = frame.Costs.OfType<CostDef.Mana>().Single().Cost;
        ManaPayment.Add(game, you, ManaPayment.Pay(mana, AnnouncedX, 0).Units);
        game.Script(you).QueueX(AnnouncedX);
        (await game.ActivateAsync(you, ability, target)).Should().BeTrue(text);
        you.ManaPool.Total.Should().Be(0, text);
        ability.IsSorcerySpeed.Should().Be(frame.Timing.SorcerySpeed, text);
        ability.IsUsedUpOnTurn(1).Should().Be(frame.Timing.OnceEachTurn, text);
        await game.ResolveAsync();

        var changes = PrintedChange().Matches(text);
        changes.Should().NotBeEmpty(text);
        foreach (var change in changes.Cast<Match>())
        {
            int Amount(string sign, string amount) => (change.Groups[sign].Value == "-" ? -1 : 1)
                * (change.Groups[amount].Value == "X" ? AnnouncedX : int.Parse(change.Groups[amount].Value));
            var (changed, before) = change.Groups["target"].Success ? (target, ofTarget) : (source, ofSource);
            Stats(changed).Should().Be((before.Item1 + Amount("ps", "p"), before.Item2 + Amount("ts", "t")), text);
        }
        var tramples = text.Contains("gains trample", StringComparison.Ordinal);
        Has(target, "Trample").Should().Be(tramples, text);
        game.Services.Effects.ExpireEndOfTurn();
        Stats(target).Should().Be(ofTarget);
        if (source is Creature) Stats(source).Should().Be(ofSource);
        Has(target, "Trample").Should().BeFalse();
    }

    private static TestGame FourSeats() => new(Stocked(), Stocked(), Stocked(), dave: Stocked());

    private static TestSeat Stocked() => new(Deck: ScenarioKit.Library);

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static ActivatedAbility Pump(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Definition is ActivatedAbilityDef { Timing.If: null });

    private static (int, int) Stats(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    private static bool Has(Permanent card, string keyword) => CombatAbilities.HasKeyword(card, keyword);

    private static async Task Use(TestGame game, Player player, Permanent source, string mana, params object[] targets)
    {
        if (mana.Length > 0) game.AddMana(player, mana);
        (await game.ActivateAsync(player, Pump(source), targets)).Should().BeTrue($"{source.Name}'s ability is activated");
    }

    // CR 611.2c: the group is every Zombie there is as the ability resolves, whoever controls it.
    [Fact]
    public async Task AllZombiesGainMenaceAsTheAbilityResolvesAndNothingElseDoes()
    {
        using var game = FourSeats();
        var lord = Put(game, game.Alice, Accursed);
        var mine = Put(game, game.Alice, Zombie);
        var theirs = Put(game, game.Bob, Zombie);
        var fourth = Put(game, game.Players[3], Zombie);
        var bear = Put(game, game.Carol, "Grizzly Bears");
        await Use(game, game.Alice, lord, "1B");
        var early = (Permanent)await game.EnterAsync(game.Carol, Zombie);
        await game.ResolveAsync();
        new[] { lord, mine, theirs, fourth, early }.Should().OnlyContain(card => Has(card, "Menace"));
        Has(bear, "Menace").Should().BeFalse();
        var late = (Permanent)await game.EnterAsync(game.Alice, Zombie);
        Has(late, "Menace").Should().BeFalse();
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(mine, game.Bob));
        Has(theirs, "Menace").Should().BeTrue();
        Has(mine, "Menace").Should().BeTrue();
        // CR 400.7: a creature that leaves and returns is a new object.
        game.Leave(mine, ZoneType.Exile);
        game.Services.Zones.MoveCard(mine, ZoneType.Exile, ZoneType.Battlefield);
        Has(mine, "Menace").Should().BeFalse();
        await game.RunTurnAsync(game.Alice);
        game.Alice.HasLost.Should().BeFalse();
        new[] { lord, theirs, fourth, early }.Should().OnlyContain(card => !Has(card, "Menace"));
    }

    // CR 601.2h, 702.12b: the creature is sacrificed as the cost, and the others survive a destroy effect.
    [Fact]
    public async Task SacrificedEscortLeavesItsControllersCreaturesIndestructible()
    {
        using var game = FourSeats();
        var escort = Put(game, game.Alice, Escort);
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        await Use(game, game.Alice, escort, "");
        escort.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.Count.Should().Be(1);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Day of Judgment", "2WW");
        await game.ResolveAsync();
        mine.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 514.2: damage is removed as the toughness change ends, so the creature that needed it survives.
    [Fact]
    public async Task TwoActivationsAddAndEndTogetherWithTheDamage()
    {
        using var game = FourSeats();
        var invoker = Put(game, game.Alice, Invoker);
        var (power, toughness) = Stats(invoker);
        await Use(game, game.Alice, invoker, "7U");
        await Use(game, game.Alice, invoker, "7U");
        await game.ResolveAsync();
        Stats(invoker).Should().Be((power + 6, toughness + 6));
        Has(invoker, "Flying").Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", invoker);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", invoker);
        await game.ResolveAsync();
        invoker.Zone.Should().Be(ZoneType.Battlefield);
        await game.RunTurnAsync(game.Alice);
        game.Alice.HasLost.Should().BeFalse();
        invoker.Zone.Should().Be(ZoneType.Battlefield);
        Stats(invoker).Should().Be((power, toughness));
        Has(invoker, "Flying").Should().BeFalse();
    }

    // CR 113.7a, 608.2h, 611.2c: a group change resolves though its source has left.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Group)]
    public async Task GroupChangeResolvesAfterItsSourceLeft()
    {
        using var game = FourSeats();
        var lord = Put(game, game.Alice, Accursed);
        var theirs = Put(game, game.Bob, Zombie);
        await Use(game, game.Alice, lord, "1B");
        ScenarioKit.Leave(game, lord, ZoneType.Exile);
        await game.ResolveAsync();
        Has(theirs, "Menace").Should().BeTrue();
        game.Services.Zones.MoveCard(lord, ZoneType.Exile, ZoneType.Battlefield);
        Has(lord, "Menace").Should().BeFalse();
    }

    // CR 113.7a: a targeted change resolves though its source has left.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Target)]
    public async Task TargetChangeResolvesAfterItsSourceLeft()
    {
        using var game = FourSeats();
        var torturer = Put(game, game.Alice, Torturer);
        var bear = Put(game, game.Bob, "Grizzly Bears");
        await Use(game, game.Alice, torturer, "B", bear);
        ScenarioKit.Leave(game, torturer);
        await game.ResolveAsync();
        Stats(bear).Should().Be((1, 1));
    }

    // CR 400.7: the source that returned is a new object, and "this creature" is not it.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Self)]
    public async Task ChangeOfASourceThatLeftAndReturnedDoesNothing()
    {
        using var game = FourSeats();
        var thopter = Put(game, game.Alice, Thopter);
        var printed = Stats(thopter);
        await Use(game, game.Alice, thopter, "1");
        ScenarioKit.Leave(game, thopter, ZoneType.Exile);
        game.Services.Zones.MoveCard(thopter, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        Stats(thopter).Should().Be(printed);
        Has(thopter, "Flying").Should().BeFalse();
    }

    // CR 607.2d, 608.2h: the source left as the cost was paid. The creature that object chose is the one changed, even
    // after the card is back as a new object that chose another (CR 400.7).
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Chosen)]
    public async Task ChosenCreatureIsChangedThoughItsSourceWasSacrificed()
    {
        using var game = FourSeats();
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueChoice(_ => [bear]);
        var guard = (Permanent)await game.EnterAsync(game.Alice, "Dauntless Bodyguard");
        await Use(game, game.Alice, guard, "");
        guard.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(game.Alice).QueueChoice(_ => [giant]);
        await game.EnterAsync(game.Alice, guard);
        await game.ResolveAsync();
        Has(bear, "Indestructible").Should().BeTrue();
        Has(giant, "Indestructible").Should().BeFalse();
        Has(guard, "Indestructible").Should().BeFalse();
    }

    // CR 608.2b, 400.7: a target that left and returned is illegal.
    [Fact]
    public async Task TargetThatReturnedAsANewObjectIsNotChanged()
    {
        using var game = FourSeats();
        var torturer = Put(game, game.Alice, Torturer);
        var bear = Put(game, game.Bob, "Grizzly Bears");
        await Use(game, game.Alice, torturer, "B", bear);
        ScenarioKit.Leave(game, bear, ZoneType.Exile);
        game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        Stats(bear).Should().Be((2, 2));
        game.Services.Stack.Count.Should().Be(0);
    }

    // CR 611.2c: control of the changed creature moves, and the change stays.
    [Fact]
    public async Task ChangedCreatureKeepsItsChangeUnderAnotherController()
    {
        using var game = FourSeats();
        var thopter = Put(game, game.Alice, Thopter);
        var (power, toughness) = Stats(thopter);
        await Use(game, game.Alice, thopter, "1");
        game.Services.Effects.Register(ControlEffects.Gain(thopter, game.Carol));
        await game.ResolveAsync();
        thopter.Controller.Should().BeSameAs(game.Carol);
        Stats(thopter).Should().Be((power + 1, toughness - 1));
        game.Services.Effects.Register(ControlEffects.Gain(thopter, game.Players[3]));
        Stats(thopter).Should().Be((power + 1, toughness - 1));
        Has(thopter, "Flying").Should().BeTrue();
    }

    // CR 704.5f: toughness reduced to zero by several activations.
    [Fact]
    public async Task ToughnessReducedToZeroPutsTheCreatureIntoTheGraveyard()
    {
        using var game = FourSeats();
        var automaton = Put(game, game.Alice, Automaton);
        var toughness = automaton.GetEffectiveToughness();
        for (var use = 0; use < toughness; use++) await Use(game, game.Alice, automaton, "");
        game.Services.Stack.Count.Should().Be(toughness);
        automaton.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();
        automaton.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 613.4b, 613.4c: a set base comes before the change and the counters, whenever it was made.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangeAppliesOverASetBaseAndCounters(bool setAfter)
    {
        using var game = FourSeats();
        var thopter = Put(game, game.Alice, Thopter);
        CountersService.Add(thopter, CounterType.PlusOnePlusOne, 2);
        if (!setAfter) game.Services.Effects.Register(PtEffects.BecomesPt(thopter, 0, 5));
        await Use(game, game.Alice, thopter, "1");
        await game.ResolveAsync();
        if (setAfter) game.Services.Effects.Register(PtEffects.BecomesPt(thopter, 0, 5));
        Stats(thopter).Should().Be((3, 6));
    }

    // CR 613.7: a keyword given after "loses all abilities" stays; one given before it does not.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbilityLossAndTheGrantApplyInTimestampOrder(bool lossAfter)
    {
        using var game = FourSeats();
        var ascent = Put(game, game.Alice, Ascent);
        var bear = Put(game, game.Bob, "Grizzly Bears");
        if (!lossAfter) game.Services.Effects.Register(AbilityEffects.LoseAll(bear));
        await Use(game, game.Alice, ascent, "1", bear);
        await game.ResolveAsync();
        if (lossAfter) game.Services.Effects.Register(AbilityEffects.LoseAll(bear));
        Has(bear, "Flying").Should().Be(!lossAfter);
    }

    // CR 509.1h, 702.19b: trample given after blocks is used for the damage; the blocked creature stays blocked.
    [Theory]
    [InlineData(Herder, "G", 18)]
    [InlineData(Ascent, "1", 20)]
    public async Task KeywordGivenAfterBlocksCountsForDamageOnly(string name, string mana, int life)
    {
        using var game = FourSeats();
        var source = Put(game, game.Alice, name);
        var giant = Put(game, game.Alice, "Hill Giant");
        var blocker = Put(game, game.Bob, "Memnite");
        // CR 702.19b: lethal damage to the blocker, the rest to the player.
        if (name == Herder) game.Script(game.Alice).QueueCombatDamage(1, 2);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(giant, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, giant)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Alice, mana);
            game.Script(game.Alice).QueueTargets([giant]);
            return new PriorityAction.ActivateAbility(Pump(source), []);
        });
        await game.RunTurnAsync(game.Alice);
        game.Alice.HasLost.Should().BeFalse();
        game.Script(game.Alice).CombatDamageAsked.Should().HaveCount(name == Herder ? 1 : 0);
        blocker.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(life);
    }

    // CR 800.4a: a player leaves with a changed creature; the other players' changes remain.
    [Fact]
    public async Task APlayerLeavingKeepsTheOtherPlayersChanges()
    {
        using var game = FourSeats();
        var lord = Put(game, game.Alice, Accursed);
        var theirs = Put(game, game.Bob, Zombie);
        Put(game, game.Carol, Zombie);
        await Use(game, game.Alice, lord, "1B");
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        game.Carol.HasLost.Should().BeTrue();
        Has(theirs, "Menace").Should().BeTrue();
        Has(lord, "Menace").Should().BeTrue();
    }

    // CR 707.10: a copy of the ability changes the same object again.
    [Theory]
    [InlineData(Thopter, "1")]
    [InlineData(Torturer, "B")]
    [InlineData(Accursed, "1B")]
    public async Task ACopiedActivationAppliesItsChangeAgain(string name, string mana)
    {
        using var game = FourSeats();
        var source = Put(game, game.Alice, name);
        var bear = Put(game, game.Bob, "Hill Giant");
        var zombie = Put(game, game.Bob, Zombie);
        var printed = Stats(source);
        await Use(game, game.Alice, source, mana, name == Torturer ? [bear] : []);
        OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!, game.Carol,
            game.Services.EventBus);
        game.Services.Stack.Count.Should().Be(2);
        await game.ResolveAsync();
        if (name == Torturer) Stats(bear).Should().Be((1, 1));
        else if (name == Accursed) Has(zombie, "Menace").Should().BeTrue();
        else Stats(source).Should().Be((printed.Item1 + 2, printed.Item2 - 2));
    }

    // The change lasts in a copy of the game, and in a copy of that copy, and each ends its own at cleanup.
    [Fact]
    public async Task ForksAndForksOfForksKeepTheChangeUntilTheirOwnCleanup()
    {
        using var game = new TestGame(Stocked(), Stocked());
        var thopter = Put(game, game.Alice, Thopter);
        var (power, toughness) = Stats(thopter);
        await Use(game, game.Alice, thopter, "1");
        await game.ResolveAsync();
        var fork = SandboxGame.From(game.Players, new GameRandom(9601), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(9602), _ => new ScriptedAgent { PlainAnswers = true },
            fork.State.Stack, game.Context().TurnState, game.Services.Cards);
        var copied = (Permanent)fork.State.CardMap[thopter.InstanceId];
        var again = (Permanent)nested.State.CardMap[thopter.InstanceId];
        foreach (var card in new[] { copied, again }) Stats(card).Should().Be((power + 1, toughness - 1));
        using (nested.Driver.Open()) await nested.Driver.RunTurnAsync(nested.State.Players[0], 2);
        Stats(again).Should().Be((power, toughness));
        Stats(copied).Should().Be((power + 1, toughness - 1));
        using (fork.Driver.Open()) await fork.Driver.RunTurnAsync(fork.State.Players[0], 2);
        Stats(copied).Should().Be((power, toughness));
        Stats(thopter).Should().Be((power + 1, toughness - 1));
    }

    // A save taken with the change in place replays to the same state.
    [Fact]
    public async Task SavingAndReplayingKeepsTheChange()
    {
        const int seed = 9603;
        static LiveTable Position() => LiveTable.Create(new Seat(Battlefield: [Thopter, "Forest"]), new Seat());
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var card = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Thopter);
        var (power, toughness) = Stats(card);
        GameSnapshot? saved = null;
        string? atSave = null;
        table.Observe = prompt =>
        {
            if (saved is not null || live.CurrentTurn != 1 || prompt.PlayerId != table.Alice.Id || !table.IsMain
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || table.StackCount != 0 || Stats(card) != (power + 1, toughness - 1)) return;
            atSave = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
            saved = live.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, Pump(card).Id)), maxTurns: 2);
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount).Should().Be(atSave);
        var rebuilt = restored.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == Thopter);
        Stats(rebuilt).Should().Be((power + 1, toughness - 1));
        Has(rebuilt, "Flying").Should().BeTrue();
    }
}
