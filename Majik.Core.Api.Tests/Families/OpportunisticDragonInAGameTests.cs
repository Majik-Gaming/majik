using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Opportunistic Dragon (Project item 350776190): choose a Human or artifact an opponent controls; while the Dragon
/// remains, you control it, it has no abilities and it can't attack or block (CR 603.6a, 608.2b, 611.2b, 400.7).</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class OpportunisticDragonInAGameTests(ITestOutputHelper output)
{
    private const string Dragon = "Opportunistic Dragon";
    private const string Ace = "Fencing Ace";
    private const string Stone = "Mind Stone";
    private const string Bears = "Grizzly Bears";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = EntersTakeAndStopPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task EachReadingTakesStripsAndStopsWhileTheSourceRemains(LineReading reading)
    {
        var proof = ProofRunner.For(new TriggeredLineProof());
        await proof.Baseline(reading);
        Assert.True(await proof.KillsLineRemoval(reading));
        var mutations = TriggeredPartitionGame.For(Partition)!.MutateReadings(reading).ToArray();
        Assert.Equal(4, mutations.Length);
        foreach (var mutation in mutations)
        {
            Assert.NotEqual(reading.Parameters, mutation.Parameters);
            Assert.True(await proof.Kills(reading, mutation), mutation.Parameters);
        }
    }

    private Task Sweep(Variant variant) =>
        new TriggeredLineProof().Sweep(Partition, variant, TriggeredLineProofTests.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ATokenCopyTakesForItsOwnController() => Sweep(Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task AThirdSeatTakesFromEitherOpponent() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task ADragonOfAnotherOwnerTakesForTheOneWhoControlsIt() => Sweep(Variant.ControlChange);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommanderGameCastsTheDragonAndTakesAHuman(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Dragon], EmbeddedCardRepository.Shared, seats));
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Bello, Bard of the Brambles"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var ace = Put(game, game.Alice, Ace);
        game.Script(you).QueueTargets([ace]);

        var dragon = (Permanent)await ScenarioKit.Cast(game, you, Dragon, "2RR");
        await game.ResolveAsync();

        Taken(game, ace, you);
        game.Leave(dragon, ZoneType.Graveyard);
        Freed(game, ace, game.Alice);
    }

    [Theory]
    [InlineData(ZoneType.Graveyard, false)]
    [InlineData(ZoneType.Exile, false)]
    [InlineData(ZoneType.Exile, true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ASourceThatLeftInResponseDoesNothingAtAll(ZoneType to, bool returned)
    {
        using var game = new TestGame(carol: new());
        var ace = Put(game, game.Bob, Ace);
        var dragon = await Stacked(game, game.Alice, ace);

        game.Leave(dragon, to);
        if (returned)
        {
            // CR 400.7: the new Dragon has a trigger of its own; the stacked one keeps the old object.
            game.Script(game.Alice).QueueTargets([ace]);
            game.Services.Zones.MoveCard(dragon, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            await game.ResolveAsync();
            Taken(game, ace, game.Alice);
            Assert.Single(game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>(),
                effect => effect.Condition is not null && effect.Control is not null);
            return;
        }

        await game.ResolveAsync();
        Freed(game, ace, game.Bob);
    }

    [Theory]
    [InlineData("blink")]
    [InlineData("mine")]
    [InlineData("leaves")]
    public async Task ATargetThatStoppedBeingLegalIsNotTouched(string change)
    {
        using var game = new TestGame(carol: new());
        var ace = Put(game, game.Bob, Ace);
        await Stacked(game, game.Alice, ace);

        if (change == "mine") ace.ChangeController(game.Alice);
        else
        {
            game.Leave(ace, ZoneType.Exile);
            if (change == "blink") game.Services.Zones.MoveCard(ace, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }

        await game.ResolveAsync();
        Assert.True(game.Services.Stack.IsEmpty);
        Assert.DoesNotContain(game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>(), e => e.Condition is not null);
        if (change != "leaves") Assert.NotEmpty(ace.Abilities);
    }

    [Fact]
    public async Task ATargetThatStopsBeingAnArtifactBeforeResolutionIsNotTouched()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Bob, Bears);
        var animating = TypeEffects.AddType(bears, CardType.Artifact);
        game.Services.Effects.Register(animating);
        await Stacked(game, game.Alice, bears);

        game.Services.Effects.Unregister(animating);
        await game.ResolveAsync();

        Assert.Same(game.Bob, bears.Controller);
        Assert.False(game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotAttack));
    }

    [Fact]
    public async Task WithOnlyYourOwnArtifactsAndOtherCreaturesTheAbilityLeavesTheStack()
    {
        using var game = new TestGame(carol: new());
        var mine = Put(game, game.Alice, Stone);
        var bears = Put(game, game.Bob, Bears);
        game.Script(game.Alice).OtherTargets = _ => throw new InvalidOperationException("Nothing may be asked.");

        await game.EnterAsync(game.Alice, Dragon);
        await game.ResolveAsync();

        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Same(game.Alice, mine.Controller);
        Assert.Same(game.Bob, bears.Controller);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacementThatDivertsTheEntryLeavesNothingToTrigger()
    {
        using var game = new TestGame();
        var ace = Put(game, game.Bob, Ace);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card.Name == Dragon && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));

        await game.EnterAsync(game.Alice, Dragon);
        await game.ResolveAsync();

        Assert.True(game.Services.Stack.IsEmpty);
        Freed(game, ace, game.Bob);
    }

    [Fact]
    public async Task ADragonTakenOrStrippedAfterwardsKeepsTheEffectAndItEndsWhenItLeaves()
    {
        using var game = new TestGame(carol: new());
        var ace = Put(game, game.Bob, Ace);
        var dragon = await Taking(game, game.Alice, ace);

        dragon.ChangeController(game.Carol);
        using (game.Game.EnterScope()) game.Services.Effects.Register(AbilityEffects.LoseAll(dragon));
        Taken(game, ace, game.Alice);

        game.Leave(dragon, ZoneType.Exile);
        Freed(game, ace, game.Bob);
    }

    [Fact]
    public async Task ATakenPermanentThatBlinksIsANewObjectWithItsAbilities()
    {
        using var game = new TestGame();
        var ace = Put(game, game.Bob, Ace);
        await Taking(game, game.Alice, ace);

        game.Leave(ace, ZoneType.Exile);
        game.Services.Zones.MoveCard(ace, ZoneType.Exile, ZoneType.Battlefield, game.Bob);

        Freed(game, ace, game.Bob);
    }

    [Fact]
    public async Task TwoDragonsOnOnePermanent_TheLaterLeavingLeavesTheEarlierInForce()
    {
        using var game = new TestGame(carol: new());
        var ace = Put(game, game.Bob, Ace);
        var first = await Taking(game, game.Alice, ace);
        var second = await Taking(game, game.Carol, ace);
        Taken(game, ace, game.Carol);

        game.Leave(second, ZoneType.Graveyard);
        Taken(game, ace, game.Alice);
        game.Leave(first, ZoneType.Graveyard);
        Freed(game, ace, game.Bob);
    }

    [Fact]
    public async Task ATakenArtifactThatBecomesACreatureLaterCannotAttackOrBlock()
    {
        using var game = new TestGame();
        var stone = Put(game, game.Bob, Stone);
        var dragon = await Taking(game, game.Alice, stone);
        using (game.Game.EnterScope()) game.Services.Effects.Register(TypeEffects.AddType(stone, CardType.Creature));
        stone.ClearSummoningSickness();

        Assert.DoesNotContain(stone, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects));
        Assert.DoesNotContain(stone, CombatDeclarationRules.EligibleBlockers(game.Alice, game.Services.Effects));
        game.Leave(dragon, ZoneType.Graveyard);
        Assert.Contains(stone, CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects));
    }

    /// <summary>The three changes are one instruction: an ability of the taken permanent sees none of them alone
    /// (CR 603.10, 611.2b). Each effect's arrival is an event; the permanent has no abilities by the time it is judged.</summary>
    [Fact]
    public async Task AnAbilityOfTheTakenPermanentSeesNothingBetweenTheThreeChanges()
    {
        using var game = new TestGame();
        var ace = Put(game, game.Bob, Ace);
        var fired = 0;
        var watching = new TriggeredAbility(ace, game.Bob,
            new EventTriggerCondition<Majik.Core.Events.ContinuousEffectAddedEvent>((_, _) => true),
            effects: [Effect.WithContext("Count", _ => fired++)]);
        ace.AddAbility(watching);
        game.Services.Triggers.RegisterTriggeredAbility(watching);

        await Taking(game, game.Alice, ace);
        await game.ResolveAsync();

        Assert.Equal(0, fired);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AControllerOfTheDragonWhoLeavesGivesThePermanentBack(int seats)
    {
        using var game = Seats(seats);
        var ace = Put(game, game.Bob, Ace);
        await Taking(game, game.Carol, ace);

        Concede(game, game.Carol);

        Assert.Same(game.Bob, ace.Controller);
        Assert.NotEmpty(ace.Abilities);
        Assert.False(game.Services.Effects.HasRestriction(ace, CombatRestriction.CannotAttack));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnOwnerWhoLeavesTakesThePermanentWithThem(int seats)
    {
        using var game = Seats(seats);
        var ace = Put(game, game.Bob, Ace);
        await Taking(game, game.Carol, ace);

        Concede(game, game.Bob);

        Assert.NotEqual(ZoneType.Battlefield, ace.Zone);
        Assert.DoesNotContain(game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>(), e => e.Condition is not null);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ATargetsControllerWhoLeavesWithTheTriggerStackedLeavesNothingToTake(int seats)
    {
        using var game = Seats(seats);
        var ace = Put(game, game.Bob, Ace);
        await Stacked(game, game.Carol, ace);

        Concede(game, game.Bob);
        await game.ResolveAsync();

        Assert.True(game.Services.Stack.IsEmpty);
        Assert.DoesNotContain(game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>(), e => e.Condition is not null);
    }

    [Theory]
    [InlineData("Cursed Totem")]
    [InlineData("Pithing Needle")]
    public async Task ATakenRestrictionStopsRestrictingAndStartsAgainWhenTheDragonLeaves(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (name == "Pithing Needle") game.Script(game.Bob).QueueCardName("Walking Ballista");
        var lock_ = (Permanent)await game.EnterAsync(game.Bob, name);
        await game.ResolveAsync();
        // With a counter: it is a 0/0.
        var ballista = (Permanent)game.Place(game.Alice, "Walking Ballista");
        using (game.Game.EnterScope()) ballista.Counters.Add(CounterType.PlusOnePlusOne, 3);
        Assert.False(await Ping(game, ballista), "it can't be activated");

        var dragon = await Taking(game, game.Alice, lock_);
        Assert.True(await Ping(game, ballista), "its restrictor has no abilities");

        game.Leave(dragon, ZoneType.Graveyard);
        Assert.False(await Ping(game, ballista), "it restricts again, naming the same card (CR 607.2)");
    }

    /// <summary>Every change of one part of the instruction shows in a game.</summary>
    [Theory]
    [InlineData("control")]
    [InlineData("abilities")]
    [InlineData("combat")]
    [InlineData("attack-only")]
    [InlineData("control-until-tapped")]
    [InlineData("loss-until-tapped")]
    public async Task AnInstructionWithOnePartChangedFailsTheGame(string change)
    {
        var line = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Dragon),
            line => new TriggeredLineProof().PartitionOf(line.Reading) == Partition).Reading;
        var frame = TriggeredLineFamily.Frame(line)!;
        var steps = ((EffectDef.Together)frame.Effect).Changes.ToArray();
        var lasts = (DurationDef.Conditional)((EffectDef.GainControl)steps[0]).Duration!;
        var tapped = new DurationDef.Conditional(Seq.Of(new Majik.Core.Layers.DurationCondition(
            Majik.Core.Layers.DurationObject.Source, Majik.Core.Layers.DurationState.Tapped)), lasts.SourceWords);
        var changed = change switch
        {
            "control" => [steps[1], steps[2]],
            "abilities" => [steps[0], steps[2]],
            "combat" => [steps[0], steps[1]],
            "attack-only" => [steps[0], steps[1],
                new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotAttack), lasts)],
            "control-until-tapped" => [new EffectDef.GainControl(0) { Duration = tapped }, steps[1], steps[2]],
            _ => new EffectDef[] { steps[0], new EffectDef.LoseAllAbilities(new Affected.Target(0), tapped), steps[2] },
        };
        var mutant = new TriggeredAbilityDef(frame.When, new EffectDef.Together(Seq.Of(changed)), frame.Targets);
        Assert.NotEqual(frame, mutant);
        Assert.True(TriggeredLinePartition.OwnerOf(frame) is EntersTakeAndStopPartition owner && owner.Accepts(frame));
        Assert.False(TriggeredLinePartition.OwnerOf(mutant) is EntersTakeAndStopPartition other && other.Accepts(mutant),
            "the proof of this shape is not the proof of another instruction");
        using var game = new TestGame();

        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => VerifyTake(game, game.Alice, () => Fixture(game, mutant)));
    }

    [Theory]
    [InlineData("Human or artifact", "artifact")]
    [InlineData("Human or artifact", "Human")]
    [InlineData("Human or artifact", "Human or enchantment")]
    [InlineData("an opponent controls", "you control")]
    [InlineData(" an opponent controls", "")]
    [InlineData("target ", "up to one target ")]
    [InlineData("remains on the battlefield", "remains tapped")]
    [InlineData("it loses all abilities, ", "")]
    [InlineData("can't attack or block", "can't block")]
    [InlineData("that permanent", "it")]
    public void AChangedSentenceIsNotReadAsThisShape(string from, string to)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Dragon)!;
        var printed = Assert.Single(PrintedLines.Of(row), line => line.RecordText.StartsWith("When ", StringComparison.Ordinal));
        var line = printed.RecordText.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(printed.RecordText, line);

        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _);

        Assert.True(frame is null || TriggeredLinePartition.OwnerOf(frame) is not EntersTakeAndStopPartition
            || !TriggeredLinePartition.OwnerOf(frame)!.Accepts(frame), line);
    }

    private static TestGame Seats(int seats) =>
        new(carol: new(), dave: seats == 4 ? new() : null);

    private static void Concede(TestGame game, Player player)
    {
        using var scope = game.Game.EnterScope();
        game.Game.Leave(player, LeaveReason.Conceded);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    // Walking Ballista's "Remove a +1/+1 counter: deals 1 damage".
    private static async Task<bool> Ping(TestGame game, Permanent ballista)
    {
        var activated = await game.ActivateAsync(game.Alice, ballista.Abilities.OfType<IActivatedAbility>().Last(), game.Bob);
        if (activated) await game.ResolveAsync();
        else game.Script(game.Alice).DiscardQueuedAnswers();
        return activated;
    }

    // The Dragon enters and its trigger is on the stack, aimed at the target.
    private static async Task<Permanent> Stacked(TestGame game, Player you, Permanent target)
    {
        game.Script(you).QueueTargets([target]);
        var dragon = (Permanent)await game.EnterAsync(you, Dragon);
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (Majik.Core.Players.Agents.IPlayerAgent)game.Script(player)),
            game.Context(game.Alice));
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        return dragon;
    }

    private static async Task<Permanent> Taking(TestGame game, Player you, Permanent target)
    {
        var dragon = await Stacked(game, you, target);
        await game.ResolveAsync();
        return dragon;
    }

    private static void Taken(TestGame game, Permanent target, Player by)
    {
        Assert.Same(by, target.Controller);
        Assert.Empty(target.Abilities);
        Assert.True(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotAttack));
        Assert.True(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock));
    }

    private static void Freed(TestGame game, Permanent target, Player owner)
    {
        Assert.Same(owner, target.Controller);
        Assert.NotEmpty(target.Abilities);
        Assert.False(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotAttack));
        Assert.False(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock));
    }

    /// <summary>The Dragon arrives, is offered the Human and the artifact of its opponents and nothing else, takes the Human
    /// and gives it back as it leaves.</summary>
    private static async Task VerifyTake(TestGame game, Player you, Func<Task<Permanent>> arrive)
    {
        var foes = game.Players.Where(player => player != you).ToArray();
        var human = Put(game, foes[0], Ace);
        var artifact = Put(game, foes[^1], Stone);
        Put(game, foes[0], Bears);
        var mine = Put(game, you, Stone);
        var offers = 0;
        game.Script(you).OtherTargets = prompt =>
        {
            offers++;
            Assert.Equal((1, 1), (prompt.MinTargets, prompt.MaxTargets));
            Assert.Equivalent(new object[] { human, artifact }, prompt.LegalCandidates, strict: true);
            return [human];
        };

        var dragon = await arrive();
        await game.ResolveAsync();

        Assert.Equal(1, offers);
        Taken(game, human, you);
        Assert.Same(foes[^1], artifact.Controller);
        Assert.Same(you, mine.Controller);
        dragon.Tap();
        Taken(game, human, you);
        game.Leave(dragon, ZoneType.Graveyard);
        Freed(game, human, foes[0]);
    }

    private static async Task<Permanent> Fixture(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Fixture Dragon", "", 4, 3);
        if (frame is not null) definition.WithAbility(frame);
        return await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
    }

    private sealed class TakeGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) =>
            VerifyTake(game, game.Alice, () => Fixture(game, frame));

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyTake(game, table.You, async () =>
            {
                if (table.Variant == Variant.Copy)
                    return (Permanent)Assert.Single(TokenFactory.CreateCopies(table.Stage(card), table.You,
                        zones: game.Services.Zones));
                if (table.Owner == table.You) return (Permanent)await game.EnterAsync(table.You, card);
                var owned = game.Place(table.Owner, card, ZoneType.Exile);
                game.Services.Zones.MoveCard(owned, ZoneType.Exile, ZoneType.Battlefield, table.You);
                return (Permanent)owned;
            });

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("Human or artifact", "artifact", StringComparison.Ordinal);
            yield return line.Replace("an opponent controls", "you control", StringComparison.Ordinal);
            yield return line.Replace("can't attack or block", "can't block", StringComparison.Ordinal);
            yield return line.Replace("remains on the battlefield", "remains tapped", StringComparison.Ordinal);
        }
    }
}
