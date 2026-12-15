using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="EquippedCreatureGetsFamily"/>, and the cases where a static bonus on the host can go wrong
/// (#5907), each a real game with printed cards. The baseline plays every reading the pool prints;
/// <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> are sweeps of the per-card game
/// (<see cref="EquippedCreatureGetsLinesInAGameTests"/>). The replacement scenario is excluded by the family: a static
/// power and toughness change is not an event (CR 611.3a, 614.1).
/// </summary>
[Trait("Category", "Guard")]
public sealed class EquippedCreatureGetsProofTests(ITestOutputHelper output)
{
    private const string F = "line.equipped-creature-gets";
    private const string Mastodon = EquippedCreatureGetsLinesInAGameTests.Host; // 3/5
    private const string Bears = "Grizzly Bears";                              // 2/2
    private const string Raises = EquippedCreatureGetsFamily.Raises;
    private const string Lowers = EquippedCreatureGetsFamily.LowersToughness;

    private static EquippedCreatureGetsProof Proof() => new();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in ProofRunner.For(Proof()).Cases.Cast<LineReading>()) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Raises)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Lowers)]
    public async Task Baseline_EveryReadingChangesTheEquippedCreatureExactly(string parameters) =>
        await ProofRunner.For(Proof()).Baseline(new LineReading("equipped-creature-gets", parameters));

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Raises)]
    public Task ControlChange_EveryCard_ControlledByAPlayerWhoDoesNotOwnIt() =>
        Proof().Sweep(Raises, Variant.ControlChange, EquippedCreatureGetsLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Lowers)]
    public Task ControlChange_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.ControlChange, EquippedCreatureGetsLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Raises)]
    public Task ThreeSeats_EveryCard_AtThreeSeats() =>
        Proof().Sweep(Raises, Variant.ThreeSeats, EquippedCreatureGetsLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Lowers)]
    public Task ThreeSeats_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.ThreeSeats, EquippedCreatureGetsLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Raises)]
    public Task Copy_EveryCard_AsATokenCopy() =>
        Proof().Sweep(Raises, Variant.Copy, EquippedCreatureGetsLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Lowers)]
    public Task Copy_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.Copy, EquippedCreatureGetsLinesInAGameTests.Play, output);

    // ── The whole family through the three guards ───────────────────────

    /// <summary>Every reading plays, every mutant of each is killed and every cell is there; the run time is
    /// printed and held only when benchmarks are on (#5136, #5564).</summary>
    [Fact]
    public void TheFamily_PassesTheThreeFamilyGuards()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == F);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == F).ToList();
        var mutants = family.Proof!.Cases.Sum(r => family.Proof.Mutations(r).Count);
        List<AuditFailure> failures = [];

        Benchmark.Within(TimeSpan.FromSeconds(30), () => failures = Task.Run(async () => FamilyAudit
                .Cells([family], cells, FamilyRegistry.IsRealGame)
                .Concat(await FamilyAudit.Readings([family], cells))
                .Concat(await FamilyAudit.Mutations([family]))
                .ToList()).GetAwaiter().GetResult(),
            elapsed => output.WriteLine($"audit of {F}: {family.Proof.Cases.Count} readings, {mutants} mutants, "
                + $"{elapsed.TotalMilliseconds:F0} ms"));

        failures.Should().BeEmpty();
    }

    // ── The reader ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("Bonesplitter", "Equipped creature gets +2/+0.", "+2/+0")]
    [InlineData("Bone Saw", "Equipped creature gets +1/+0.", "+1/+0")]
    [InlineData("Barbed Battlegear", "Equipped creature gets +4/-1.", "+4/-1")]
    [InlineData("Barbed Battlegear", "Equipped creature gets +4/\u22121.", "+4/-1")]
    public void TheReader_TakesTheWholeLine(string card, string line, string parameters) =>
        new EquippedCreatureGetsFamily().ParametersOf(EmbeddedCardRepository.Shared.GetByName(card), line)
            .Should().Be(parameters);

    [Theory]
    [InlineData("Equipped creature gets -1/+2.")]
    [InlineData("Equipped creature gets +2/+0 until end of turn.")]
    [InlineData("Equipped creature gets +2/+0 and has trample.")]
    [InlineData("Equipped creature gets +2/+0 for each artifact you control.")]
    [InlineData("As long as it's your turn, equipped creature gets +2/+0.")]
    [InlineData("Enchanted creature gets +2/+0.")]
    [InlineData("Equipped creature gets +2/+0")]
    public void TheReader_LeavesAnythingElse(string line) =>
        new EquippedCreatureGetsFamily().ParametersOf(EmbeddedCardRepository.Shared.GetByName("Bonesplitter"), line)
            .Should().BeNull();

    // ── The source or the host leaves (CR 400.7, 611.3b) ─────────────────

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Raises)]
    public async Task TheEquipmentLeaves_AHostThatOnlyItsToughnessKeptAlive_Dies()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, Bears);
        var morningstar = Put(game, game.Alice, "Vulshok Morningstar");
        await Equip(game, game.Alice, morningstar, bears);
        Stats(bears, 4, 4);

        await Cast(game, game.Bob, "Lightning Bolt", "R", bears);
        bears.Zone.Should().Be(ZoneType.Battlefield, "3 damage does not destroy a 4/4");

        await Cast(game, game.Bob, "Shatter", "1R", morningstar);

        morningstar.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard, "a 2/2 with 3 damage dies as state-based actions are checked (CR 704.5g)");
    }

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Raises)]
    public async Task TheHostLeavesAndReturns_ItIsANewObjectWithNoBonus()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);
        Stats(mastodon, 5, 5);

        await Cast(game, game.Alice, "Cloudshift", "W", mastodon);

        mastodon.Zone.Should().Be(ZoneType.Battlefield);
        splitter.AttachedTo.Should().BeNull("the returned creature is a new object (CR 400.7, 704.5n)");
        splitter.Zone.Should().Be(ZoneType.Battlefield);
        Stats(mastodon, 3, 5);
    }

    [Fact]
    public async Task TheEquipmentLeavesAndReturns_ItIsANewObjectThatGivesNothingUntilEquippedAgain()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);

        await Cast(game, game.Alice, "Boomerang", "UU", splitter);
        splitter.Zone.Should().Be(ZoneType.Hand);
        Stats(mastodon, 3, 5);
        game.AddMana(game.Alice, "1");
        (await game.CastAsync(game.Alice, splitter)).Should().BeTrue();
        await game.ResolveAsync();

        splitter.Zone.Should().Be(ZoneType.Battlefield);
        splitter.AttachedTo.Should().BeNull("a new object (CR 400.7)");
        Stats(mastodon, 3, 5);
        await Equip(game, game.Alice, splitter, mastodon);
        Stats(mastodon, 5, 5);
    }

    // ── A change that lowers toughness (CR 704.5f) ───────────────────────

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Lowers)]
    public async Task ALoweredToughness_KillsAOneOne_AndEndsWhenTheEquipmentLeaves()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var elves = Put(game, game.Alice, "Llanowar Elves"); // 1/1
        var gear = Put(game, game.Alice, "Barbed Battlegear");

        await Equip(game, game.Alice, gear, mastodon);
        Stats(mastodon, 7, 4);
        await Cast(game, game.Bob, "Shatter", "1R", gear);
        Stats(mastodon, 3, 5);

        var second = Put(game, game.Alice, "Barbed Battlegear");
        var equip = second.Abilities.OfType<EquipActivatedAbility>().Single();
        KeywordLines.Give(game, game.Alice, equip.EquipCost.ToString());
        (await game.ActivateAsync(game.Alice, equip, elves)).Should().BeTrue();
        await game.ResolveAsync();

        elves.Zone.Should().Be(ZoneType.Graveyard, "a creature with toughness 0 is put into its owner's graveyard (CR 704.5f)");
        second.Zone.Should().Be(ZoneType.Battlefield);
        second.AttachedTo.Should().BeNull("(CR 704.5n)");
    }

    // ── Control (CR 301.5d, 613.1b) ──────────────────────────────────────

    [Fact]
    public async Task AnotherPlayerGainsControlOfTheHost_ItStaysEquippedWithTheBonus()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);

        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(mastodon, game.Bob));
        game.CheckStateBasedActions();

        mastodon.Controller.Should().Be(game.Bob);
        splitter.Controller.Should().Be(game.Alice, "the Equipment's controller does not change (CR 301.5d)");
        splitter.AttachedTo.Should().BeSameAs(mastodon);
        Stats(mastodon, 5, 5);
    }

    [Fact]
    public async Task ControlUntilEndOfTurn_ReturnsAtCleanup_TheBonusStaysThroughout()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);
        foreach (var _ in Enumerable.Range(0, 5)) game.Place(game.Bob, "Mountain");
        var conscripts = game.Place(game.Bob, "Zealous Conscripts", ZoneType.Hand);
        var script = game.Script(game.Bob);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.CastSpell(conscripts, []));
        script.QueueTargets([mastodon]);
        (Player?, int)? during = null;
        script.QueuePriorityAt(StepStateType.End, _ =>
        {
            during = (mastodon.Controller, mastodon.GetEffectivePower());
            return new PriorityAction.PassAction();
        });

        await game.RunTurnAsync(game.Bob);

        during.Should().Be((game.Bob, 5), "stolen, still equipped");
        mastodon.Controller.Should().Be(game.Alice);
        splitter.AttachedTo.Should().BeSameAs(mastodon);
        Stats(mastodon, 5, 5);
    }

    [Fact]
    public async Task AnotherPlayerGainsControlOfTheEquipment_ItStaysAttachedAndTheHostKeepsTheBonus()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);

        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(splitter, game.Bob));
        game.CheckStateBasedActions();

        splitter.Controller.Should().Be(game.Bob);
        splitter.AttachedTo.Should().BeSameAs(mastodon, "it stays attached (CR 301.5d)");
        Stats(mastodon, 5, 5);
    }

    // ── Three seats (CR 800.4a) ──────────────────────────────────────────

    [Fact]
    public async Task ThePlayerWhoStoleTheEquippedCreatureConcedes_ItReturnsStillEquipped()
    {
        using var game = ThreeSeats();
        var mastodon = Put(game, game.Carol, Mastodon);
        var splitter = Put(game, game.Carol, "Bonesplitter");
        game.SetTurn(game.Carol);
        await Equip(game, game.Carol, splitter, mastodon);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueTargets([mastodon]);
        await Cast(game, game.Bob, "Zealous Conscripts", "4R");
        mastodon.Controller.Should().Be(game.Bob);
        Stats(mastodon, 5, 5);
        var others = Snapshot.Of(game);

        var gone = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await gone;

        mastodon.Controller.Should().Be(game.Carol, "the effect that gave the leaver control ends (CR 800.4a)");
        splitter.AttachedTo.Should().BeSameAs(mastodon);
        Stats(mastodon, 5, 5);
        ScenarioKit.Unchanged(others, Snapshot.Of(game), 0);
    }

    [Fact]
    public async Task TheOwnerOfAStolenEquipmentConcedes_TheBonusEndsAndADamagedHostDies()
    {
        using var game = ThreeSeats();
        var bears = Put(game, game.Alice, Bears);
        var morningstar = ControlledNotOwned.Put(game, game.Bob, game.Alice, "Vulshok Morningstar");
        using (game.Game.EnterScope()) morningstar.AttachTo(bears);
        Stats(bears, 4, 4);
        await Cast(game, game.Carol, "Lightning Bolt", "R", bears);
        bears.Zone.Should().Be(ZoneType.Battlefield);

        var gone = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await gone;

        morningstar.Zone.Should().NotBe(ZoneType.Battlefield, "Bob's card leaves the game with him (CR 800.4a)");
        bears.Zone.Should().Be(ZoneType.Graveyard, "a 2/2 with 3 damage (CR 611.3b, 704.5g)");
    }

    // ── Copies (CR 707.2) ────────────────────────────────────────────────

    [Fact]
    public async Task ASculptingSteelCopyOfAnAttachedEquipment_EntersUnattachedAndWorksAlone()
    {
        using var game = new TestGame();
        var first = Put(game, game.Alice, Mastodon);
        var second = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, first);

        game.Script(game.Alice).QueueFromPile(splitter);
        var steel = (Permanent)await game.EnterAsync(game.Alice, "Sculpting Steel");
        await game.ResolveAsync();

        steel.AttachedTo.Should().BeNull("attachment is not copied (CR 707.2)");
        Stats(first, 5, 5);
        Stats(second, 3, 5);
        await Equip(game, game.Alice, steel, second);
        Stats(second, 5, 5);
        Stats(first, 5, 5);
    }

    [Fact]
    public async Task ACloneOfTheHost_HasThePrintedPowerAndToughness()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);

        game.Script(game.Alice).QueueFromPile(mastodon);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();

        Stats(clone, 3, 5);
        Stats(mastodon, 5, 5);
    }

    // ── Layers (CR 613) ──────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABaseSetterInLayer7b_AppliesBeforeTheBonusInEitherOrder(bool equipFirst)
    {
        using var game = new TestGame();
        var thopter = Put(game, game.Alice, "Ornithopter"); // 0/2
        var splitter = Put(game, game.Alice, "Bonesplitter");
        if (equipFirst) await Equip(game, game.Alice, splitter, thopter);

        await MakeFiveFive(game, thopter);
        if (!equipFirst) await Equip(game, game.Alice, splitter, thopter);

        Stats(thopter, 7, 5);
    }

    [Fact]
    public async Task ACounterAndTheBonusAreBothIn7c_ASwitchIsAfterBoth()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, Bears);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, bears);
        using (game.Game.EnterScope())
        {
            bears.Counters.Add(CounterType.PlusOnePlusOne);
            game.Services.Effects.Register(PtEffects.SwitchPt(bears));
        }

        // 2/2 + counter + +2/+0 = 5/3, then switched.
        Stats(bears, 3, 5);
    }

    [Fact]
    public async Task TheHostLosesAllAbilities_TheBonusIsTheEquipmentsAndStays()
    {
        using var game = new TestGame();
        var knight = Put(game, game.Alice, "White Knight");
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, knight);
        CombatAbilities.HasFirstStrike(knight).Should().BeTrue();
        game.Script(game.Bob).QueueTargets([knight]);

        await game.EnterAsync(game.Bob, "Merfolk Trickster");
        await game.ResolveAsync();

        knight.IsTapped.Should().BeTrue();
        CombatAbilities.HasFirstStrike(knight).Should().BeFalse("Merfolk Trickster removed its abilities");
        Stats(knight, 4, 2);
    }

    [Fact]
    public async Task TwoEquipmentAddAndOneLeaves()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        var morningstar = Put(game, game.Alice, "Vulshok Morningstar");
        await Equip(game, game.Alice, splitter, mastodon);
        await Equip(game, game.Alice, morningstar, mastodon);
        Stats(mastodon, 7, 7);

        await Cast(game, game.Bob, "Shatter", "1R", splitter);

        Stats(mastodon, 5, 7);
    }

    // ── The attachment becomes illegal (CR 704.5n) ───────────────────────

    [Fact]
    public async Task TheHostStopsBeingACreature_TheEquipmentUnattachesAndIsNotPutBack()
    {
        using var game = new TestGame();
        var vault = Put(game, game.Alice, "Mutavault");
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Animate(game, vault);
        await Equip(game, game.Alice, splitter, vault);
        Stats(vault, 4, 2);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        splitter.Zone.Should().Be(ZoneType.Battlefield);
        splitter.AttachedTo.Should().BeNull("a land that is no creature cannot be equipped (CR 301.5c, 704.5n)");
        game.SetTurn(game.Alice, turn: 3);
        await Animate(game, vault);
        Stats(vault, 2, 2);
    }

    [Fact]
    public async Task TheEquipmentBecomesACreature_ItUnattachesAndGivesItselfNothing()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);

        await MakeFiveFive(game, splitter);

        splitter.AttachedTo.Should().BeNull("an Equipment that is a creature cannot be attached to a creature (CR 301.5c, 704.5p)");
        Stats(mastodon, 3, 5);
        Stats(splitter, 5, 5);
    }

    [Fact]
    public async Task ProtectionFromArtifacts_UnattachesTheEquipment()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);

        await Cast(game, game.Alice, "Apostle's Blessing", "1W", mastodon);

        splitter.AttachedTo.Should().BeNull("protection from artifacts makes the attachment illegal (CR 702.16d, 704.5n)");
        Stats(mastodon, 3, 5);
    }

    [Fact]
    public async Task ProtectionFromAColour_LeavesAColourlessEquipmentAttached()
    {
        using var game = new TestGame();
        var knight = Put(game, game.Alice, "White Knight"); // 2/2, protection from black
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, knight);

        splitter.AttachedTo.Should().BeSameAs(knight);
        Stats(knight, 4, 2);
    }

    // ── Simultaneous moves, a fork and a replay ──────────────────────────

    [Fact]
    public async Task ADestroyAllCreatures_LeavesBothEquipmentUnattached()
    {
        using var game = new TestGame();
        var first = Put(game, game.Alice, Mastodon);
        var second = Put(game, game.Bob, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        var morningstar = Put(game, game.Bob, "Vulshok Morningstar");
        await Equip(game, game.Alice, splitter, first);
        game.SetTurn(game.Bob);
        await Equip(game, game.Bob, morningstar, second);

        await Cast(game, game.Bob, "Day of Judgment", "2WW");

        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
        foreach (var equipment in new[] { splitter, morningstar })
        {
            equipment.Zone.Should().Be(ZoneType.Battlefield);
            equipment.AttachedTo.Should().BeNull("(CR 603.2c, 704.5n)");
        }
    }

    [Fact]
    public async Task ASimulationFork_HasItsOwnEffect()
    {
        using var game = new TestGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var splitter = Put(game, game.Alice, "Bonesplitter");
        await Equip(game, game.Alice, splitter, mastodon);

        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkHost = (Permanent)fork.CardMap[mastodon.InstanceId];
        var forkSplitter = (Permanent)fork.CardMap[splitter.InstanceId];
        using (forkGame.EnterScope())
        {
            Stats(forkHost, 5, 5);
            forkGame.Services.Zones.MoveCard(forkSplitter, ZoneType.Battlefield, ZoneType.Graveyard);
            Stats(forkHost, 3, 5);
        }

        Stats(mastodon, 5, 5);
    }

    [Theory]
    [InlineData("Bonesplitter", 2, 0)]       // a factory
    [InlineData("Leonin Scimitar", 1, 1)]    // a generated definition (#5915)
    public async Task AGameSavedAfterReEquipping_RestoresTheAttachmentAndBonus(string name, int power, int toughness)
    {
        LiveTable Position() => LiveTable.Create(
            new Seat(Battlefield: [Bears, Mastodon, name, "Mountain", "Mountain"]), new Seat());

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(21));
        var table = Position();
        table.KeepOpeningHands = true;
        using var original = table.Facade;
        var first = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Bears);
        var second = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Mastodon);
        var splitter = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        var equip = splitter.EffectiveAbilities.OfType<EquipActivatedAbility>().Single();
        table.TargetOrder.Enqueue(first.InstanceId);
        table.TargetOrder.Enqueue(second.InstanceId);
        GameSnapshot? saved = null;
        string? atSave = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == table.Alice.Id && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && ReferenceEquals(splitter.AttachedTo, second) && saved is null)
            {
                saved = original.SaveSnapshot();
                atSave = Fingerprint(original);
            }
        };
        var activations = 0;
        await table.RunAsync(prompt =>
        {
            if (activations == 2 || prompt.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == equip.Id) != true)
                return null;
            if (activations++ == 1)
            {
                splitter.AttachedTo.Should().BeSameAs(first);
                Stats(first, 2 + power, 2 + toughness);
            }
            return new ActivateAbilityCommand(splitter.InstanceId, equip.Id);
        });

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull("both equip abilities resolved before the save");
        Stats(first, 2, 2);
        Stats(second, 3 + power, 5 + toughness);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(21));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Fingerprint(restored).Should().Be(atSave);
        var battlefield = restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
        var restoredFirst = battlefield.Single(c => c.Name == Bears);
        var restoredSecond = battlefield.Single(c => c.Name == Mastodon);
        battlefield.Single(c => c.Name == name).AttachedTo.Should().BeSameAs(restoredSecond);
        Stats(restoredFirst, 2, 2);
        Stats(restoredSecond, 3 + power, 5 + toughness);
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static TestGame ThreeSeats() =>
        new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library), carol: new(Deck: ScenarioKit.Library));

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    /// <summary>Through the Equipment's own equip ability, paid (CR 702.6a).</summary>
    private static async Task Equip(TestGame game, Player player, Permanent equipment, Permanent host)
    {
        var equip = equipment.Abilities.OfType<EquipActivatedAbility>().Should().ContainSingle().Subject;
        KeywordLines.Give(game, player, equip.EquipCost.ToString());
        (await game.ActivateAsync(player, equip, host)).Should().BeTrue($"{equipment.Name} is equipped");
        await game.ResolveAsync();
        equipment.AttachedTo.Should().BeSameAs(host);
    }

    private static async Task Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        await ScenarioKit.Cast(game, player, name, mana, targets);
        await game.ResolveAsync();
    }

    /// <summary>Tezzeret, Agent of Bolas -1: the artifact is an artifact creature with base power and toughness
    /// 5/5 (layers 4 and 7b).</summary>
    private static async Task MakeFiveFive(TestGame game, Permanent artifact)
    {
        var tezzeret = (Permanent)await game.EnterAsync(game.Alice, "Tezzeret, Agent of Bolas");
        var minus = tezzeret.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == -1);
        game.Script(game.Alice).QueueTargets([artifact]);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(minus, []))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task Animate(TestGame game, Permanent vault)
    {
        game.AddMana(game.Alice, "1");
        var animate = vault.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, animate)).Should().BeTrue("Mutavault becomes a creature");
        await game.ResolveAsync();
    }

    private static void Stats(Permanent creature, int power, int toughness) =>
        EquippedCreatureGetsLinesInAGameTests.Stats(creature, power, toughness, $"{creature.Name} is {power}/{toughness}");
}
