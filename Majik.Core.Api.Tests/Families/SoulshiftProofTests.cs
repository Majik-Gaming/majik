using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.SoulshiftLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class SoulshiftProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.soulshift";
    private const string One = SoulshiftKeywordFamily.One;
    private const string Greater = SoulshiftKeywordFamily.GreaterThanOne;
    private const string Multiple = SoulshiftKeywordFamily.Multiple;

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("5")]
    [InlineData("6")]
    [InlineData("7")]
    [InlineData("8")]
    [InlineData("4;4")]
    [InlineData("1;2")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Greater)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Multiple)]
    public Task Baseline_EachReadingOffersItsOwnManaValueLimit(string values) =>
        ProofRunner.For(new SoulshiftProof()).Baseline(new LineReading("soulshift", values));

    [Fact]
    public void ThePoolReadingsAndScenarioCells_HaveTheExpectedCounts()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToArray();
        var proof = family.Proof!;
        cells.Should().HaveCount(18);
        proof.PoolReadings.Should().HaveCount(9);
    }

    [Fact]
    public void ThePoolLinesRenderAndDefineTheirPrintedValues()
    {
        var family = new SoulshiftKeywordFamily();
        var lines = (from entry in FamilyCards.PoolLines()
            from line in entry.Lines
            let reading = family.Read(entry.Card, line.RecordText)
            where reading is not null
            select (entry.Card, line.RecordText, Reading: reading)).ToArray();
        lines.Should().HaveCount(26);
        lines.GroupBy(l => l.Reading.Parameters).ToDictionary(g => g.Key, g => g.Count()).Should().BeEquivalentTo(
            new Dictionary<string, int> { ["1"] = 1, ["2"] = 2, ["3"] = 6, ["4"] = 6, ["5"] = 4,
                ["6"] = 3, ["7"] = 2, ["8"] = 1, ["4;4"] = 1 });

        foreach (var (card, text, reading) in lines)
        {
            family.TryRender(reading).Should().Be(LineText.Bare(text), card.Name);
            family.Define(reading)!.Value.Should().Equal(PrintedValues(text)
                .Select(n => (AbilityDef)new AbilityDef.Keyword("Soulshift") { Value = n }));
            family.Uncite(family.Cite(reading), card).Should().Be(reading);
        }
    }

    [Theory]
    [InlineData("Soulshift")]
    [InlineData("Soulshift X")]
    [InlineData("Soulshift {1}")]
    [InlineData("Soulshift 01")]
    [InlineData("Soulshift 0")]
    [InlineData("Soulshift -1")]
    [InlineData("Soulshift +1")]
    [InlineData("Soulshift 2147483648")]
    [InlineData("Soulshift ١")]
    [InlineData("Soulshift 1, flying")]
    [InlineData("Flying, soulshift 2")]
    [InlineData("Soulshift 1 (Reminder), soulshift 0")]
    [InlineData("\"Soulshift 1\"")]
    [InlineData("It gains soulshift 1.")]
    [InlineData("Soulshift 1 until end of turn")]
    [InlineData("Front: Soulshift 2")]
    public void TextOutsideTheWholeFixedLineIsRefused(string text) =>
        new SoulshiftKeywordFamily().Read(new CardEntity { TypeLine = "Creature", OracleText = text }, text).Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("01")]
    [InlineData("2;")]
    [InlineData("0")]
    [InlineData("1;2147483648")]
    [InlineData("1;flying")]
    public void MalformedReadingsHaveNoRenderOrDefinition(string values)
    {
        var family = new SoulshiftKeywordFamily();
        var reading = new LineReading("soulshift", values);
        family.TryRender(reading).Should().BeNull();
        family.Define(reading).Should().BeNull();
        family.Uncite(family.Cite(reading)).Should().BeNull();
    }

    [Fact]
    public void OnlyAnUnsectionedSingleFacePermanentLineIsRead()
    {
        const string line = "Soulshift 2";
        var family = new SoulshiftKeywordFamily();
        family.Read(null, line).Should().BeNull();
        family.Read(new CardEntity { TypeLine = "Kindred Instant — Spirit", OracleText = line }, line).Should().BeNull();
        family.Read(new CardEntity { TypeLine = "Creature // Creature", OracleText = line }, line).Should().BeNull();
        family.Read(new CardEntity { TypeLine = "Creature", OracleText = "LEVEL 2+\n" + line }, line).Should().BeNull();
        const string repeated = line + ", soulshift 1, soulshift 2 (Reminder)";
        var reading = family.Read(new CardEntity { TypeLine = "Artifact", OracleText = repeated }, repeated);
        reading.Should().Be(new LineReading("soulshift", "2;1;2"));
        family.TryRender(reading!).Should().Be("Soulshift 2, soulshift 1, soulshift 2");
    }

    [Fact]
    public void OnlyTheCardsWithEveryLineProvedArePlayable()
    {
        var family = new SoulshiftKeywordFamily();
        var repo = EmbeddedCardRepository.Shared;
        var pool = FamilyCards.PoolLines().Where(entry => entry.Lines.Any(l => family.Read(entry.Card, l.RecordText) is not null))
            .Select(entry => entry.Card.Name).ToArray();
        var refused = CardPlayability.RefusedIn(pool, repo);
        pool.Except(refused.Select(card => card.Name)).Should().BeEquivalentTo(new[]
        {
            "Body of Jukai", "Burr Grafter", "Elder Pine of Jukai", "Scuttling Death", "Crawling Filth", "Forked-Branch Garami", "Gibbering Kami", "Hundred-Talon Kami", "Kami of Empty Graves",
            "Kami of Lunacy", "Kami of the Palace Fields", "Kami of the Tended Garden", "Nightsoil Kami", "Promised Kannushi", "Rootrunner", "Thousand-legged Kami",
            "Thief of Hope", "Torii Watchward", "Venerable Kumo", "Vine Kami", "Pus Kami", "Harbinger of Spring", "Moonlit Strider", "Kami of the Honored Dead",
        });
        foreach (var name in pool.Except(refused.Select(card => card.Name)))
        {
            var proof = CardRecords.All[name].Lines;
            proof.Should().OnlyContain(line => line.IsProved, name);
            proof.Should().ContainSingle(line => line.ProvedBy.Any(p => p.StartsWith("family:soulshift(", StringComparison.Ordinal)));
        }
        foreach (var refusal in refused)
        {
            refusal.Reason.Should().NotBeNullOrWhiteSpace();
            var generation = DefinitionGenerator.Generate(repo.GetByName(refusal.Name)!);
            if (refusal.Name == "Deathknell Kami")
                generation.Card.Should().NotBeNull("its activation now reads, and it still needs a release record");
            else
                generation.Card.Should().BeNull(refusal.Name);
            output.WriteLine($"{refusal.Name} — {refusal.Reason} Generator: {string.Join("; ", generation.Refusals)}.");
        }
    }

    [Fact]
    public async Task DeathknellKamisGeneratedActivationPumpsThenSacrificesItAndTriggersSoulshift()
    {
        const string name = "Deathknell Kami";
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(card).Card;
        Assert.NotNull(generated);
        using var game = Table.New(atLeast: 3);
        var you = game.Alice;
        game.SetTurn(you, turn: 2);
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(generated.Definition, you));
        var spirit = Spirit(game, you, "Returning Spirit", 1);
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var line = PrintedLines.Of(card).Single(printed => printed.Number == 2).Text;
        var cost = line[..(line.IndexOf(": ", StringComparison.Ordinal) + 2)];
        var payment = new SimpleActivationGame(game, you, source, cost + "You gain 1 life.");
        payment.Arrange();
        Assert.True(await payment.ActivateAsync(activation));
        payment.CheckPaid();
        var power = source.GetEffectivePower();
        var toughness = source.GetEffectiveToughness();
        await game.ResolveAsync();
        Assert.Equal(power + 1, source.GetEffectivePower());
        Assert.Equal(toughness + 1, source.GetEffectiveToughness());
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(source.IsPresentOnBattlefield);

        var script = game.Script(you);
        script.QueueTargets([spirit]);
        script.QueueYesNo(true);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Hand, spirit.Zone);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Greater)]
    [InlineData(Multiple)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Greater)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Multiple)]
    public Task ControlChange_UsesTheLastController(string partition) => Sweep(partition, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Greater)]
    [InlineData(Multiple)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Greater)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Multiple)]
    public Task ThreeSeats_UsesOnlyTheControllersGraveyard(string partition) => Sweep(partition, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Greater)]
    [InlineData(Multiple)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Greater)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Multiple)]
    public Task Copy_TriggersEvenAfterTheTokenCeasesToExist(string partition) => Sweep(partition, Variant.Copy);

    private async Task Sweep(string partition, Variant variant)
    {
        var proof = new SoulshiftProof();
        if (partition != One)
        {
            await proof.Sweep(partition, variant, Play, output);
            return;
        }

        // Deathknell Kami is the only printed Soulshift 1 and has no release record yet.
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var bearer = game.Place(table.Owner, proof.Build(table.Owner, new("soulshift", "1")));
        if (variant is Variant.Copy or Variant.ControlChange) bearer = table.TakeNow(bearer);
        await PlayDeath(game, bearer, table.You, [1]);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("3", 1)]
    [InlineData("4;4", 2)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Greater)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Multiple)]
    public async Task LastKnownInformation_HeldTargetCannotBecomeItsNewObject(string values, int count)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bearer = game.Place(game.Alice, new SoulshiftProof().Build(game.Alice, new("soulshift", values)));
        var target = Spirit(game, game.Alice, "Spirit to exile and return", 1);
        var other = Spirit(game, game.Alice, "Other Spirit", 1);
        var oldTarget = target.Ref;
        var script = game.Script(game.Alice);
        for (var i = 0; i < count; i++) script.QueueTargets([target]);

        game.Leave(bearer, ZoneType.Graveyard);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Firings(game).Should().HaveCount(count).And.OnlyContain(t => t.ChosenTargets[0][0] == target);
            game.Services.Zones.MoveCard(bearer, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        // CR 400.7, 608.2b: a sole target that became a new object gives no may choice.
        target.Ref.Should().NotBe(oldTarget);
        target.Zone.Should().Be(ZoneType.Graveyard);
        other.Zone.Should().Be(ZoneType.Graveyard);
        script.TargetRequestsSeen.Should().HaveCount(count);
        script.YesNoAsked.Should().BeEmpty();
        Firings(game).Should().BeEmpty();
    }

    [Theory]
    [InlineData("1")]
    [InlineData("3")]
    [InlineData("4;4")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Greater)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Multiple)]
    public async Task Replacement_ADeathReplacedByExileProducesNoFiring(string values)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bearer = game.Place(game.Alice, new SoulshiftProof().Build(game.Alice, new("soulshift", values)));
        var target = Spirit(game, game.Alice, "Already in the graveyard", 1);
        await ScenarioKit.PutReplacement(game, game.Bob, "Leyline of the Void");

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        bearer.Zone.Should().Be(ZoneType.Exile);
        target.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        Firings(game).Should().BeEmpty();
    }

    [Fact]
    public async Task Replacement_OnlyTheFirstDeathUsesTheChosenOneShotReplacement()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var first = game.Place(game.Alice, "Kami of Empty Graves");
        var second = game.Place(game.Alice, "Kami of Empty Graves");
        var target = Spirit(game, game.Alice, "Spirit to return", 3);
        var script = game.Script(game.Alice);
        script.QueueReplacementOrder(0);
        script.QueueTargets([target]);
        script.QueueYesNo(true);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => (move.Card == first || move.Card == second) && IsDeath(move),
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true, tag: "exile"));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == first && IsDeath(move),
            (move, _) => move with { ToZone = ZoneType.Hand }, tag: "hand"));
        var context = ResolutionContext.For(game.Alice, null, game.Context(), null);

        await game.Services.Zones.MoveCardAsync(first, ZoneType.Battlefield, ZoneType.Graveyard, context);
        game.Services.Triggers.PendingCount.Should().Be(0);
        first.Zone.Should().Be(ZoneType.Exile);
        await game.Services.Zones.MoveCardAsync(second, ZoneType.Battlefield, ZoneType.Graveyard, context);
        await game.ResolveAsync();

        script.ReplacementOrdersAsked.Should().ContainSingle().Which.Should().HaveCount(2);
        script.TargetRequestsSeen.Should().ContainSingle();
        script.YesNoAsked.Should().ContainSingle();
        second.Zone.Should().Be(ZoneType.Graveyard);
        target.Zone.Should().Be(ZoneType.Hand);

        static bool IsDeath(ZoneMoveIntent move) => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard;
    }

    [Fact]
    public async Task ASecondDeathPreservesTheFirstObjectsFiringAndItsController()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bearer = (Permanent)game.Place(game.Alice, "Kami of Empty Graves");
        var firstObject = bearer.Ref;
        var firstTarget = Spirit(game, game.Alice, "First Spirit", 3);
        var secondTarget = Spirit(game, game.Bob, "Second Spirit", 3);
        var alice = game.Script(game.Alice);
        var bob = game.Script(game.Bob);
        alice.QueueTargets([firstTarget]);
        alice.QueueYesNo(false);
        bob.QueueTargets([secondTarget]);
        bob.QueueYesNo(true);

        game.Leave(bearer, ZoneType.Graveyard);
        alice.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Firings(game).Should().ContainSingle().Which.SourceObject.Should().Be(firstObject);
            game.Services.Zones.MoveCard(bearer, ZoneType.Graveyard, ZoneType.Battlefield);
            game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Bob));
            game.Leave(bearer, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        alice.YesNoAsked.Should().ContainSingle();
        bob.YesNoAsked.Should().ContainSingle();
        firstTarget.Zone.Should().Be(ZoneType.Graveyard);
        secondTarget.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Graveyard.CardsView.Should().Contain(bearer);
        Firings(game).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothInstancesCanReturnDifferentSpiritsThatDiedWithTheirSource(bool bearerFirst)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var bearer = bearerFirst ? game.Place(game.Alice, "Forked-Branch Garami") : null;
        var first = Spirit(game, game.Alice, "First Spirit to die", 3, ZoneType.Battlefield);
        var second = Spirit(game, game.Alice, "Second Spirit to die", 4, ZoneType.Battlefield);
        bearer ??= game.Place(game.Alice, "Forked-Branch Garami");
        var script = game.Script(game.Alice);
        script.QueueX(4);
        script.QueueTargets([first]);
        script.QueueTargets([second]);
        script.QueueYesNo(true);
        script.QueueYesNo(true);

        await ScenarioKit.Cast(game, game.Alice, "Toxic Deluge", "2B");
        await game.ResolveAsync();

        bearer.Zone.Should().Be(ZoneType.Graveyard);
        script.TargetRequestsSeen.Should().HaveCount(2).And.OnlyContain(request => request.LegalCandidates.Count == 2);
        script.YesNoAsked.Should().HaveCount(2);
        game.Alice.Zones.Hand.CardsView.Should().BeEquivalentTo(new[] { first, second });
    }
}
