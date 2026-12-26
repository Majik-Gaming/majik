using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CommanderLifelinkProof : WholeLineProof<CommanderLifelinkFamily>
{
    protected override CardEntity Host(LineReading node) =>
        new() { Name = "Lifelink Fixture", TypeLine = "Land", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["mana"] = node.Parameters;
        scene.Facts["commander"] = WitchsClinicInAGameTests.PutCommander(scene.Game, scene.Game.Bob);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Land("Lifelink Fixture");
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        var source = scene.Game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        if (!omitLine)
            await WitchsClinicInAGameTests.PayAndGrant(scene.Game, scene.You, source, (Permanent)scene.Facts["commander"]!,
                (string)scene.Facts["mana"]!);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        CombatAbilities.HasLifelink((Permanent)scene.Facts["commander"]!).Should().BeTrue();

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "{1}" + node.Parameters };
        yield return node with { Parameters = "{R}" + node.Parameters };
        yield return node with { Parameters = node.Parameters + ", {T}" };
        yield return node with { Parameters = "" };
    }
}

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CommanderLifelinkFamily.FamilyName)]
public sealed class WitchsClinicInAGameTests
{
    internal const string Clinic = "Witch's Clinic";
    private const string CommanderCard = "Isamaru, Hound of Konda";
    private const string Family = "line." + CommanderLifelinkFamily.FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static TheoryData<string> Cards => new CommanderLifelinkFamily().Cards();

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task TheExactReadingRequiresItsPrintedCostsAndGrant()
    {
        var proof = ProofRunner.For(new CommanderLifelinkProof());
        var reading = proof.Cases.Should().ContainSingle().Which;
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading))
            (await proof.Kills(reading, mutant)).Should().BeTrue();
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ARealActivationGivesAnOpposingCommanderLifelink(string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var clinic = (Permanent)game.Place(game.Alice, name);
        var commander = PutCommander(game, game.Bob);
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, ActivationOf(clinic))).Should().BeFalse("the Clinic must pay its own tap cost");
        game.Alice.ManaPool.Total.Should().Be(1);
        clinic.IsTapped.Should().BeFalse();

        await PayAndGrant(game, game.Alice, clinic, commander, "1");
        await Attack(game, commander, game.Alice);

        game.Bob.LifeTotal.Should().Be(22);
        game.Alice.LifeTotal.Should().Be(18);
        CombatAbilities.HasLifelink(commander).Should().BeFalse("cleanup ended the grant");
        await Attack(game, commander, game.Alice);
        game.Bob.LifeTotal.Should().Be(22, "the next hit has no lifelink");
        game.Alice.LifeTotal.Should().Be(16);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltLandMakesColorlessAndItsOtherAbilityWorksAtAStrictTable(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Clinic, CommanderCard], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(CommanderCard, 1, IsCommander: true), new(Clinic, 1), new("Plains", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Clinic, .. Enumerable.Repeat("Plains", 98)], Commanders: [CommanderCard]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        var land = (Permanent)you.Zones.Library.GetCards().Single(card => card.Name == Clinic);
        game.Services.Zones.MoveCard(land, ZoneType.Library, ZoneType.Hand);
        (await game.ActAsync(you, new PriorityAction.PlayLand(land))).Should().BeTrue();

        var mana = land.Abilities.OfType<IManaAbility>().Should().ContainSingle().Which;
        (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();
        you.ManaPool.Units.Should().ContainSingle().Which.Color.Should().Be(ManaColor.Colorless);
        land.IsTapped.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        // The same land cannot pay its second tap cost. Another player's untap cannot untap it.
        var commander = (Permanent)game.CommandersOf(foe).Single();
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, foe);
        game.AddMana(you, "1");
        (await game.ActivateAsync(you, ActivationOf(land))).Should().BeFalse();
        you.ManaPool.Total.Should().Be(2);

        land.Untap();
        await PayAndGrant(game, you, land, commander, "{0}");
        await Attack(game, commander, you);
        foe.LifeTotal.Should().Be(42);
        you.LifeTotal.Should().Be(38);
        game.Players.Where(player => player != foe && player != you).Should().OnlyContain(player => player.LifeTotal == 40);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Wording = CommanderLifelinkFamily.Wording)]
    public async Task AnySeatsDesignatedCommanderCanBeChosenAndOnlyTheOneChosenGetsLifelink()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var clinic = (Permanent)game.Place(game.Alice, Clinic);
        var alice = PutCommander(game, game.Alice);
        var bob = PutCommander(game, game.Bob);
        var carol = PutCommander(game, game.Carol);
        var ordinaryLegendary = game.Place(game.Alice, CommanderCard);
        var sameNameCopy = TokenFactory.CreateCopies(bob, game.Carol, zones: game.Services.Zones).Single();

        var candidates = Candidates(game, game.Alice, clinic);
        candidates.Should().BeEquivalentTo(new[] { alice, bob, carol });
        candidates.Should().NotContain(ordinaryLegendary).And.NotContain(sameNameCopy);
        await PayAndGrant(game, game.Alice, clinic, carol);
        CombatAbilities.HasLifelink(alice).Should().BeFalse();
        CombatAbilities.HasLifelink(bob).Should().BeFalse();
        CombatAbilities.HasLifelink(sameNameCopy).Should().BeFalse();
    }

    [Fact]
    public async Task AnOrdinaryLegendaryCreatureDoesNotMakeTheActivationLegal()
    {
        using var game = new TestGame();
        var clinic = (Permanent)game.Place(game.Alice, Clinic);
        game.Place(game.Bob, CommanderCard);
        game.AddMana(game.Alice, "2");

        Candidates(game, game.Alice, clinic).Should().BeEmpty();
        (await game.ActivateAsync(game.Alice, ActivationOf(clinic))).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(2);
        clinic.IsTapped.Should().BeFalse();
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(nameof(ChooseTargetsCommand))]
    [InlineData(nameof(ChooseManaCommand))]
    public async Task CancellingTheTargetOrPaymentPromptKeepsTheLandAndManaSourcesUntapped(string at)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Clinic, "Plains", "Forest"]),
            new Seat(Battlefield: [CommanderCard]));
        using var facade = table.Facade;
        var clinic = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Clinic);
        var commander = (Permanent)table.In(table.Bob, ZoneType.Battlefield, CommanderCard);
        table.Bob.Game!.Commanders.Designate(commander, table.Bob, cards: null);
        var activation = ActivationOf(clinic);
        table.PreferTargets.Add(commander.InstanceId);
        table.CancelAt = prompt => prompt.ExpectedKinds.Contains(at);

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(clinic.InstanceId, activation.Id)));

        table.Problems.Should().BeEmpty();
        table.Prompts.Should().Contain(prompt => prompt.ExpectedKinds.Contains(at)
            && prompt.ExpectedKinds.Contains(nameof(CancelCastCommand)));
        table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().OnlyContain(land => !land.IsTapped);
        table.StackCount.Should().Be(0);
        CombatAbilities.HasLifelink(commander).Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange)]
    public async Task ControlAndCopiableCharacteristicsDoNotDetermineCommanderDesignation()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var clinic = (Permanent)game.Place(game.Alice, Clinic);
        var commander = PutCommander(game, game.Bob);
        var forest = (Permanent)game.Place(game.Carol, "Forest");
        var chosen = commander.Ref;
        CopyEffects.RegisterCopy(game.Services.Effects, commander, forest);
        game.Services.Effects.Register(ControlEffects.Gain(clinic, game.Carol));

        commander.GetEffectiveName().Should().Be("Forest");
        commander.GetEffectiveColors().Should().BeEmpty();
        CurrentCharacteristics.HasType(commander, CardType.Creature).Should().BeFalse();
        CurrentCharacteristics.HasType(commander, CardType.Land).Should().BeTrue();
        Candidates(game, game.Carol, clinic).Should().Equal(commander);
        game.AddMana(game.Carol, "2");
        (await game.ActivateAsync(game.Carol, ActivationOf(clinic), commander)).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(commander, game.Alice));
        await game.ResolveAsync();
        commander.Ref.Should().Be(chosen);
        commander.Controller.Should().BeSameAs(game.Alice);
        CombatAbilities.HasLifelink(commander).Should().BeTrue();
        CombatAbilities.HasLifelink(forest).Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task ACopyOfTheClinicKeepsBothAbilitiesAndTargetsThroughItsOwnController()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Alice, Clinic);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        var commander = PutCommander(game, game.Bob);

        copy.Abilities.OfType<IManaAbility>().Should().ContainSingle();
        await PayAndGrant(game, game.Carol, copy, commander);
        original.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task LeavingTheBattlefieldDistinguishesTheSourceFromTheChosenCommander(bool blinkTarget)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var clinic = (Permanent)game.Place(game.Alice, Clinic);
        var commander = PutCommander(game, game.Carol);
        var target = commander.Ref;
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, ActivationOf(clinic), commander)).Should().BeTrue();
        game.Leave(clinic, ZoneType.Graveyard);
        if (blinkTarget)
        {
            game.Leave(commander, ZoneType.Exile);
            game.Services.Zones.MoveCard(commander, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
            commander.Ref.Should().NotBe(target);
            game.Game.Commanders.IsCommander(commander).Should().BeTrue();
        }

        await game.ResolveAsync();

        game.Alice.ManaPool.Total.Should().Be(0);
        clinic.Zone.Should().Be(ZoneType.Graveyard);
        CombatAbilities.HasLifelink(commander).Should().Be(!blinkTarget);
        if (blinkTarget)
        {
            var secondClinic = (Permanent)game.Place(game.Alice, Clinic);
            Candidates(game, game.Alice, secondClinic).Should().Equal(commander);
            await PayAndGrant(game, game.Alice, secondClinic, commander);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAndReplayKeepTheChosenCommanderAndResolvedGrant(int seats)
    {
        const int seed = 34887;
        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var owner = new Seat(Battlefield: [Clinic, "Forest", "Plains"]);
            var foe = new Seat(Battlefield: [CommanderCard]);
            var table = seats == 2 ? LiveTable.Create(owner, foe) : LiveTable.Create(owner, new Seat(), new Seat(), foe);
            var payer = table.Facade.Seats[^1];
            var commander = (Permanent)table.In(payer, ZoneType.Battlefield, CommanderCard);
            payer.Game!.Commanders.Designate(commander, payer, cards: null);
            return table;
        }

        var live = Position();
        using var facade = live.Facade;
        var clinic = (Permanent)live.In(live.Alice, ZoneType.Battlefield, Clinic);
        var chosen = (Permanent)live.In(facade.Seats[^1], ZoneType.Battlefield, CommanderCard);
        live.PreferTargets.Add(chosen.InstanceId);
        live.KeepOpeningHands = true;
        var saved = new List<(GameSnapshot Snapshot, string State)>();
        Guid? entryId = null;
        live.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (saved.Count == 0 && facade.LiveStack.Top is StackActivation)
            {
                entryId = facade.LiveStack.TopEntryId;
                saved.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
            else if (saved.Count == 1 && CombatAbilities.HasLifelink(chosen))
                saved.Add((facade.SaveSnapshot(), Fingerprint(facade)));
        };
        await live.RunAsync(live.InMain(() => new ActivateAbilityCommand(clinic.InstanceId, ActivationOf(clinic).Id)));
        live.Problems.Should().BeEmpty();
        saved.Should().HaveCount(2);

        for (var i = 0; i < saved.Count; i++)
        {
            var (snapshot, state) = saved[i];
            var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Fingerprint(replay).Should().Be(state);
            if (i == 1) continue;
            var restored = Assert.IsType<StackActivation>(replay.LiveStack.Top);
            replay.LiveStack.TopEntryId.Should().Be(entryId);
            restored.SourceObject.Should().Be(clinic.Ref);
            Assert.IsAssignableFrom<Permanent>(Assert.Single(Assert.Single(restored.ChosenTargets))).Ref.Should().Be(chosen.Ref);
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var seat = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                seat = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            Fingerprint(replay).Should().Be(saved[1].State);
        }
    }

    private static string Fingerprint(GameFacade facade)
    {
        var chosen = facade.Seats[^1].Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == CommanderCard);
        return $"{StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount)}|{CombatAbilities.HasLifelink(chosen)}";
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement)]
    public async Task LifeGainFromTheGrantedLifelinkUsesTheExistingReplacementPath()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var clinic = (Permanent)game.Place(game.Alice, Clinic);
        var commander = PutCommander(game, game.Bob);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.LifeGainReplacement);
        await PayAndGrant(game, game.Alice, clinic, commander);
        await Attack(game, commander, game.Alice);

        game.Alice.LifeTotal.Should().Be(18);
        game.Bob.LifeTotal.Should().Be(24);
        CombatAbilities.HasLifelink(commander).Should().BeFalse();
    }

    internal static Permanent PutCommander(TestGame game, Player player)
    {
        var commander = (Permanent)game.Place(player, CommanderCard);
        game.Game.Commanders.Designate(commander, player, cards: null);
        return commander;
    }

    internal static async Task PayAndGrant(TestGame game, Player payer, Permanent clinic, Permanent commander, string mana = "2")
    {
        var ability = ActivationOf(clinic);
        game.AddMana(payer, mana);
        (await game.ActivateAsync(payer, ability, commander)).Should().BeTrue();
        payer.ManaPool.Total.Should().Be(0);
        clinic.IsTapped.Should().BeTrue();
        CombatAbilities.HasLifelink(commander).Should().BeFalse("the ability is still on the stack");
        await game.ResolveAsync();
        CombatAbilities.HasLifelink(commander).Should().BeTrue();
    }

    private static Task Attack(TestGame game, Permanent commander, Player defender)
    {
        var attacker = commander.Controller!;
        commander.ClearSummoningSickness();
        game.Script(attacker).QueueAttackers(new CombatPlan([new(commander, defender)]));
        return game.RunTurnAsync(attacker);
    }

    private static IReadOnlyList<object> Candidates(TestGame game, Player actor, Permanent source) =>
        TargetEvaluator.Candidates(ActivationOf(source).TargetRequests.Single().Spec, game.Context(actor), new TargetChooser(actor, source));

    private static ActivatedAbility ActivationOf(Permanent clinic) =>
        clinic.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(ability => ability.TargetRequests.Count == 1).Which;
}
