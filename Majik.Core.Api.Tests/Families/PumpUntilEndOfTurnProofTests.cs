using Majik.Core.Api.Tests.WholeCards;
using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="PumpUntilEndOfTurnFamily"/> (#5991): each claimed card is played as printed, under a changed
/// controller, at three seats and as a copy.
/// </summary>
[Trait("Category", "Guard")]
[PlaysFamily(PumpUntilEndOfTurnFamily.FamilyName)]
[CatalogOwner(typeof(PumpUntilEndOfTurnFamily), "family:pump-until-end-of-turn", "row:d12bf3397de7", "row:b3562b5750b6",
    "row:34613e7bdf43", "row:4d1894df7cfc", "row:027662931bcb", "row:bb9b0a5bfd11", "row:93d57cd59989", "row:874332eb70ad",
    "row:03dfddeed84c", "row:0b9225189d81", "row:713e30362ef1", "row:786128d4bbe2", "row:a5b533dff707",
    "row:b04742f26e2d", "row:b273f44d8f09", "row:ba092ee35389", "row:d950afb64bbd", "row:f5db574fe74c")]
[CatalogOwner(6112, "row:4261a64a6db7", "row:7dfc6475cb58", "row:81fbb383a76f", "row:c1613ea01e7a")]
public sealed partial class PumpUntilEndOfTurnProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new PumpUntilEndOfTurnProofTests(new NoOutput()).NamedCard(name));

    private const string FamilyId = "line." + PumpUntilEndOfTurnFamily.FamilyName;
    private const string Enters = PumpUntilEndOfTurnFamily.Enters;
    private const string ActivatedOtherTrample = PumpUntilEndOfTurnFamily.ActivatedOtherTrample;
    private const string Skirmisher = "Kinsbaile Skirmisher";
    private const string Hound = "Affa Guard Hound";
    private const string Marvel = "Ms. Marvel, Elastic Ally";
    private const string Briarhorn = "Briarhorn";
    private static readonly string[] Expected =
    [
        Hound, "Bogardan Rager", "Bone Pit Brute", "Briarpack Alpha", "Daybreak Charger", "Daybreak Combatants",
        "Friendly Ghost", "Guardian of Pilgrims", "Jadecraft Artisan", Skirmisher, "Rubblebelt Boar",
        "Soldier of the Grey Host", "Tenth District Guard", "Vulshok Heartstoker", "Yeva's Forcemage",
    ];

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    // Neither card can be played by this family's game source while its other line is missing.
    // Briarhorn needs Evoke evidence (#5875). Ms. Marvel needs its draw trigger (#6045).
    internal static readonly string[] Refused = [Briarhorn, Marvel];

    private static readonly PumpUntilEndOfTurnFamily Reader = new();
    public static TheoryData<string> Cards() => Reader.Cards();

    [Fact]
    public async Task AFixedPowerMutationStillReachesTheGame()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Shivan Dragon")!;
        var reading = PrintedLines.Of(card).Select(line => Reader.Read(card, line.RecordText)).OfType<LineReading>().Single();
        var runner = ProofRunner.For(new PumpUntilEndOfTurnProof());
        var mutation = runner.Mutations(reading).Cast<LineReading>().Single(node => node.Parameters == "fixed-self-power;2;0;{R}");

        await runner.Baseline(mutation);
        (await runner.Kills(reading, mutation)).Should().BeTrue();
    }

    [Theory]
    [InlineData("fixed-self-power;1;0;{U/B}")]
    [InlineData("limited-self;1;1;{U/B}")]
    public async Task FixedToughnessAndUnrestrictedTimingAreProvedInPlay(string parameters)
    {
        var reading = Reading("Loch Korrigan");
        var runner = ProofRunner.For(new PumpUntilEndOfTurnProof());
        var mutation = runner.Mutations(reading).Cast<LineReading>().Single(node => node.Parameters == parameters);

        await runner.Baseline(mutation);
        (await runner.Kills(reading, mutation)).Should().BeTrue();
    }

    public static bool Plays(CardEntity card, PrintedLine line)
    {
        if (Reader.Read(card, line) is not { } reading
            || !PumpUntilEndOfTurnFamily.IsUnrestrictedSelf(PumpUntilEndOfTurnProof.Partition(reading)))
            return true;
        if (card.Name == Hellkite || !EmbeddedCardRepository.HasFactory(card.Name)) return true;
        // Other factories can claim the line once the named card declares this exact frame.
        return NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } definition
            && Reader.Define(reading) is { } frames && definition.Faces[0].Abilities.Contains(frames.Single());
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void PoolInventoryAndClaims()
    {
        if (!FamilyCards.ReleaseUses(Reader)) return;
        using var allCards = CardFilter.EveryCard();
        var readings = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, Line: l, Reading: Reader.Read(c.Card, l.RecordText))))
            .Where(c => c.Reading is not null).ToArray();
        readings.Where(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == Enters).Select(c => c.Card.Name)
            .Should().BeEquivalentTo(Expected.Concat(Refused));
        readings.Count(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == Team).Should().Be(26);
        readings.Count(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == LimitedSelf).Should().Be(29);
        readings.Where(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == ActivatedOtherTrample)
            .Select(c => c.Card.Name).Should().Equal(RhonasInAGameTests.Rhonas);
        readings.Count(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == SpellTeam).Should().Be(41);
        readings.Count(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == SpellTrample).Should().Be(22);
        readings.Count(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == SpellFirstStrike).Should().Be(17);
        readings.Count(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == SpellGrant).Should().Be(43);
        foreach (var (card, line, reading) in readings)
        {
            LineText.Prints(Reader.TryRender(reading!)!, line.RecordText, card).Should().BeTrue($"{card.Name}: {line.RecordText}");
            Reader.Uncite(Reader.Cite(reading!), card).Should().Be(reading);
        }
        var played = Reader.PlayedCards().ToHashSet(StringComparer.Ordinal);
        var claims = Reader.All().Where(line => played.Contains(line.Card)).ToLookup(
            line => PumpUntilEndOfTurnProof.Partition(line.Reading), line => line.Card);
        claims[Enters].Should().BeEquivalentTo(Expected);
        var generatedTeam = readings.Where(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == Team
            && GeneratedCardInventory.Contains(c.Card.Name) && CardImplementation.IsPlayable(c.Card, out _))
            .Select(c => c.Card.Name);
        claims[Team].Should().BeEquivalentTo(ExpectedTeam.Concat(
            new[] { "Behind the Scenes", "Cleveland Booker, Empath", "Dwarven Provisioner", "Gerrard's Battle Cry", "Screeching Phoenix", "Shatterwing Pegasus" })
            .Union(generatedTeam));
        claims[LimitedSelf].Should().BeEquivalentTo(ExpectedLimited.Concat(
            new[] { "Azimaet Drake", "Basking Rootwalla", Blazing, "Drake Hatchling", "Fire Drake", "Plated Rootwalla", "Savage Knuckleblade", "Spitting Drake",
                "Wild Aesthir", "Wolfsbane, Highland Hero" }));
        claims[ActivatedOtherTrample].Should().Equal(RhonasInAGameTests.Rhonas);
        claims[FixedSelfPower].Should().Contain(Hellkite);
        claims[FixedSelfToughness].Should().Contain(Parapet);
        output.WriteLine($"{FixedSelfPower}: {string.Join(", ", claims[FixedSelfPower])}");
        output.WriteLine($"{FixedSelfToughness}: {string.Join(", ", claims[FixedSelfToughness])}");
        claims[SpellTeam].Should().Contain(ExpectedTeamSpells);
        claims[SpellTrample].Should().Contain(ExpectedTrampleSpells);
        claims[SpellFirstStrike].Should().Contain(ExpectedFirstStrikeSpells);
        foreach (var partition in SpellPartitions)
            output.WriteLine($"{partition}: {string.Join(", ", claims[partition])}");
        Reader.Claims().Select(claim => claim.Item1.Card).Distinct().Should().BeEquivalentTo(Reader.PlayedCards());

        foreach (var name in new[] { "Teetering Peaks", "Turntimber Grove" })
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            PrintedLines.Of(row).Should().Contain(l => l.Text.Contains("target creature gets +", StringComparison.Ordinal));
            PrintedLines.Of(row).Should().OnlyContain(l => Reader.Read(row, l.RecordText) == null);
        }
    }

    [Fact]
    public void EveryClaimHasACompleteCurrentRecordAtBothTableSizes()
    {
        foreach (var ((name, line), citation) in Reader.Claims())
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var record = CardRecords.All[name];
            record.Lines.Single(l => l.Line == 0).IsProved.Should().BeTrue();
            record.Lines.Single(l => l.Line == line).ProvedBy.Should().Contain(citation);
            CardRecords.Judge(row, record).Should().BeNull();
        }
        var played = Reader.PlayedCards();
        var named = FamilyCards.PoolLines().Where(c => c.Lines.Any(l => Reader.Read(c.Card, l.RecordText) is not null))
            .Select(c => c.Card).ToArray();
        // A named factory can already prove its pump through its own games.
        var admitted = named.Where(card => played.Contains(card.Name)
            || CardRecords.All.TryGetValue(card.Name, out var record) && CardRecords.Judge(card, record) is null)
            .Select(card => card.Name).ToArray();
        foreach (var seats in new[] { 2, 4 })
        {
            var names = named.Select(card => card.Name).ToArray();
            var refused = CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats);
            refused.Select(c => c.Name).Should().BeEquivalentTo(names.Except(admitted));
            foreach (var card in refused) output.WriteLine($"{seats} seats, {card.Name}: {card.Reason}");
        }
        DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(Marvel)!).Refusals.Should()
            .ContainSingle().Which.Should().Contain("line 3");
    }

    [Theory]
    [InlineData("When this creature enters, target creature gets +01/+0 until end of turn.")]
    [InlineData("When this creature enters, target creature gets +1/-0 until end of turn.")]
    [InlineData("When this creature enters, target creature gets +X/+0 until end of turn.")]
    [InlineData("When this creature enters, target creature gets +1/+0 and gains flying until end of turn.")]
    [InlineData("When this creature enters, target creature gets +1/+0 until end of turn. Draw a card.")]
    [InlineData("When this creature enters, target creature you control gets +1/+0 until end of turn.")]
    [InlineData("When another creature enters, target creature gets +1/+0 until end of turn.")]
    [InlineData("When this creature enters the battlefield, target creature gets +1/+0 until end of turn.")]
    [InlineData("LEVEL 2-3\nWhen this creature enters, target creature gets +1/+0 until end of turn.")]
    public void OtherFramesAreRefused(string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature — Dog", OracleText = text };
        PrintedLines.Of(row).Should().OnlyContain(line => Reader.Read(row, line.RecordText) == null);
    }

    [Theory]
    [InlineData("{G}: This creature gets +2/-2 until end of turn.")]
    [InlineData("{G}: This creature gets -1/+2 until end of turn.")]
    [InlineData("{G}, {T}: This creature gets +0/+1 until end of turn.")]
    [InlineData("{G}: This creature gets +1/+2 until end of turn. Activate only during your turn.")]
    [InlineData("{G}: This creature gets +1/+2 until the beginning of the next end step.")]
    [InlineData("{G}: This creature gets +0/+0 until end of turn.")]
    [InlineData("{G}: This creature gets +1/+0 until end of turn. Activate only as a sorcery.")]
    [InlineData("{G}: Target creature gets +1/+0 until end of turn.")]
    [InlineData("{G}, {T}: This creature gets +1/+0 until end of turn.")]
    [InlineData("{X}: This creature gets +1/+0 until end of turn.")]
    [InlineData("{G}: This creature gets +X/+0 until end of turn.")]
    [InlineData("LEVEL 2-3\n{G}: This creature gets +1/+0 until end of turn.")]
    [InlineData("{X}: Creatures you control get +1/+1 until end of turn.")]
    [InlineData("{W}, {T}: Creatures you control get +1/+1 until end of turn.")]
    [InlineData("{W}: Other creatures you control get +1/+1 until end of turn.")]
    [InlineData("{W}: Creatures you control get +1/+1 until end of turn. Activate only once each turn.")]
    [InlineData("{W}: This creature gets +1/+1 until end of turn. Activate only as a sorcery.")]
    [InlineData("{W}: This creature gets +1/-1 until end of turn. Activate only once each turn.")]
    [InlineData("{W}: This creature gets +1/+1 and gains flying until end of turn. Activate only once each turn.")]
    [InlineData("{W}: Another creature gets +1/+1 until end of turn. Activate only once each turn.")]
    [InlineData("LEVEL 2-3\n{W}: This creature gets +1/+1 until end of turn. Activate only once each turn.")]
    public void OtherActivationsAreRefused(string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature — Dog", OracleText = text };
        PrintedLines.Of(row).Should().OnlyContain(line => Reader.Read(row, line.RecordText) == null);
    }

    [Fact]
    public void BothWolfbittenFacesRemainIndependentReadings()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Wolfbitten Captive // Krallenhorde Killer")!;
        var reads = PrintedLines.Of(row).Select(line => Reader.Read(row, line.RecordText)).OfType<LineReading>().ToArray();
        reads.Select(reading => reading.Rest).Should().Equal("Wolfbitten Captive", "Krallenhorde Killer");
        reads.Select(reading => Reader.Cite(reading)).Should().OnlyHaveUniqueItems();
        foreach (var reading in reads)
            Reader.Uncite(Reader.Cite(reading), row).Should().Be(reading);
        DefinitionGenerator.Generate(row).Card.Should().BeNull();
    }

    [Fact]
    public void SameNamedFaceLabelsDoNotClaimTheLoyaltyActivation()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Garruk Wildspeaker // Garruk Wildspeaker")!;
        PrintedLines.Of(row).Where(line => line.Text.Contains("Creatures you control get +", StringComparison.Ordinal))
            .Should().NotBeEmpty().And.OnlyContain(line => Reader.Read(row, line.RecordText) == null);
    }

    [Fact]
    public void OnlyTheCreatureFaceCanReadItsOwnEntry_AndTheGeneratorStillRefusesTwoFaces()
    {
        const string line = "When this creature enters, target creature gets +0/+3 until end of turn.";
        var row = new CardEntity
        {
            Name = "Hound // Den",
            TypeLine = "Creature — Dog // Land",
            Layout = "modal_dfc",
            Faces = [new("Hound", "{W}", "Creature — Dog", line), new("Den", null, "Land", line)],
        };
        var reading = Assert.IsType<LineReading>(Reader.Read(row, $"Hound: {line}"));
        reading.Rest.Should().Be("Hound");
        Reader.TryRender(reading).Should().Be($"Hound: {line}");
        Reader.Uncite(Reader.Cite(reading), row).Should().Be(reading);
        Reader.Read(row, $"Den: {line}").Should().BeNull();
        Reader.Read(row, $"Hound: {line.Replace("this creature", "Den", StringComparison.Ordinal)}").Should().BeNull();
        DefinitionGenerator.Generate(row).Card.Should().BeNull();
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task NamedCard(string name)
    {
        foreach (var partition in Reader.LinesOf(name).Select(line => PumpUntilEndOfTurnProof.Partition(line.Reading)).Distinct())
        {
            await (partition switch
            {
                Enters => PlayCard(name, Variant.Plain),
                Team or LimitedSelf or FixedSelfPower or FixedSelfToughness => PlayActivation(name, Variant.Plain, partition),
                ActivatedOtherTrample => RhonasInAGameTests.Plays(name),
                _ => PlaySpell(name, Variant.Plain),
            });
        }
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Enters)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Team)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = LimitedSelf)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ActivatedOtherTrample)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = FixedSelfPower)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = FixedSelfToughness)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SpellTeam)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SpellTrample)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SpellFirstStrike)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SpellGrant)]
    public async Task Baseline_AReadingFromEachPartition()
    {
        var proof = ProofRunner.For(new PumpUntilEndOfTurnProof());
        // The shared reading audit plays every case. This test supplies a real game for each declared baseline cell.
        foreach (var partition in proof.Cases.GroupBy(proof.PartitionOf))
            await proof.Baseline(partition.First());
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Enters)]
    public Task EntersUnderAnotherControllersControl() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Enters)]
    public Task ThirdSeatChoosesItsOwnTarget() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Enters)]
    public Task TokenCopiesGetTheirOwnEntryTrigger() => Sweep(Variant.Copy);

    private Task Sweep(Variant variant) => new PumpUntilEndOfTurnProof().Sweep(Enters, variant, PlayCard, output,
        (name, v) => PlayCard(name, v, omitLine: true));

    private static Task PlayCard(string name, Variant variant) => PlayCard(name, variant, omitLine: false);

    private static async Task PlayCard(string name, Variant variant, bool omitLine)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var bystander = (Creature)game.Place(table.Foe, "Grizzly Bears");
        var target = (Creature)game.Place(table.You, "Hill Giant");
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var (p, t) = PumpUntilEndOfTurnProof.Amounts(Reader.LinesOf(name).Single().Reading);
        game.Script(table.You).QueueTargets([target]);
        var firings = game.Record<StackObjectAddedEvent>();
        var before = Snapshot.Of(game);
        var source = (Permanent)game.Place(table.Owner, name, variant == Variant.Copy ? ZoneType.Battlefield : ZoneType.Hand);
        if (omitLine)
            source.RemoveAbility(source.Abilities.OfType<TriggeredAbility>().Single(a => a.TargetRequests.Count == 1));

        Permanent entered = source;
        if (variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            entered = TokenFactory.CreateCopies(source, table.You, zones: game.Services.Zones).Single();
            // Copies use copiable characteristics. Remove the resulting ability before it can be stacked.
            if (omitLine) game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(0));
        }
        else if (variant == Variant.Plain)
        {
            game.AddMana(table.You, KeywordLines.Mana(FaceCast.Front(row).ManaCost));
            (await game.CastAsync(table.You, source)).Should().BeTrue();
        }
        else
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, table.You);
        }

        (target.Power, target.Toughness).Should().Be((3, 3));
        await game.ResolveAsync();
        var firing = firings.Select(e => e.StackObject).OfType<TriggeredAbility>().Should().ContainSingle().Which;
        firing.Source.Should().BeSameAs(entered);
        game.Script(table.You).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Contain(target);
        entered.Controller.Should().BeSameAs(table.You);
        entered.Zone.Should().Be(ZoneType.Battlefield);
        (target.Power, target.Toughness).Should().Be((3 + p, 3 + t));
        (bystander.Power, bystander.Toughness).Should().Be((2, 2));
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
        await game.RunTurnAsync(table.Active);
        (target.Power, target.Toughness).Should().Be((3, 3));
    }

    [Theory]
    [InlineData("source leaves", true)]
    [InlineData("target leaves", false)]
    [InlineData("target blinks", false)]
    [InlineData("target gains hexproof", false)]
    [InlineData("target stops being a creature", false)]
    [InlineData("target changes controller", true)]
    [InlineData("source targets itself", true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Enters)]
    public async Task TheStackedTargetRemainsTheOnlyTarget(string change, bool applies)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var bystander = (Creature)game.Place(game.Alice, "Hill Giant");
        var source = (Creature)await game.EnterAsync(game.Alice, Skirmisher);
        var target = change == "source targets itself" ? source : (Creature)game.Place(game.Carol, "Grizzly Bears");
        var initial = (target.Power, target.Toughness);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var trigger = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Subject;
            trigger.ChosenTargets.SelectMany(group => group).Should().ContainSingle().Which.Should().BeSameAs(target);
            (target.Power, target.Toughness).Should().Be(initial);
            switch (change)
            {
                case "source leaves": game.Leave(source, ZoneType.Exile); break;
                case "target leaves": game.Leave(target, ZoneType.Exile); break;
                case "target blinks":
                    game.Leave(target, ZoneType.Exile);
                    game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
                    break;
                case "target gains hexproof": EffectDef.GrantKeywords.GrantTo(target, "Hexproof"); break;
                case "target stops being a creature": game.Services.Effects.Register(TypeEffects.NotACreature(target)); break;
                case "target changes controller": game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob)); break;
            }
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        (target.Power, target.Toughness).Should().Be(applies ? (initial.Power + 1, initial.Toughness + 1) : initial);
        (bystander.Power, bystander.Toughness).Should().Be((3, 3));
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle();
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Enters)]
    public async Task OnlyActualEntriesTrigger()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var exiled = game.Game.CreateCard(game.Alice, Skirmisher);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, exiled) && intent.ToZone == ZoneType.Battlefield,
            (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true));
        var added = game.Record<StackObjectAddedEvent>();
        await game.EnterAsync(game.Alice, exiled);
        exiled.Zone.Should().Be(ZoneType.Exile);
        await game.ResolveAsync();
        added.Should().BeEmpty();
        (target.Power, target.Toughness).Should().Be((2, 2));

        game.Script(game.Alice).QueueTargets([target]);
        var entered = await game.EnterAsync(game.Alice, Skirmisher);
        await game.ResolveAsync();
        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.Source.Should().BeSameAs(entered);
        (target.Power, target.Toughness).Should().Be((3, 3));
    }

    [Fact]
    public async Task HeldEntryReplacementDoesNotTriggerWhileTheChoiceIsOpen()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = game.Game.CreateCard(game.Alice, Skirmisher);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, source) && intent.ToZone == ZoneType.Battlefield,
            (intent, _) => intent,
            async (intent, _, _) =>
            {
                asked.SetResult();
                await answer.Task;
                return intent with { EntersTapped = true };
            }, oneShot: true));
        game.Script(game.Alice).QueueTargets([target]);
        var entry = game.EnterAsync(game.Alice, source);
        try
        {
            await asked.Task.WaitAsync(HangGuard.Bound);
            source.Zone.Should().Be(ZoneType.Hand);
            game.Services.Triggers.PendingCount.Should().Be(0);
            (target.Power, target.Toughness).Should().Be((2, 2));
        }
        finally
        {
            answer.TrySetResult();
            await entry.WaitAsync(HangGuard.Bound);
        }
        await game.ResolveAsync();
        ((Permanent)source).IsTapped.Should().BeTrue();
        (target.Power, target.Toughness).Should().Be((3, 3));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(16, false)]
    [InlineData(64, false)]
    [InlineData(1, true)]
    public async Task SimultaneousEntriesKeepSeparateTargetsInApnapOrder(int bystanders, bool ward)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var alice = game.Alice;
        var carol = game.Carol!;
        var first = game.Place(alice, Skirmisher, ZoneType.Hand);
        var second = game.Place(carol, Hound, ZoneType.Hand);
        var target = (Creature)game.Place(game.Bob, ward ? "Tolarian Terror" : "Grizzly Bears");
        var before = (target.Power, target.Toughness);
        var other = (Creature)game.Place(carol, "Hill Giant");
        var crowd = Enumerable.Range(0, bystanders)
            .Select(i => (Creature)game.Place(game.Players[i % game.Players.Count], "Grizzly Bears")).ToArray();
        game.Script(alice).QueueTargets([other]);
        game.Script(carol).QueueTargets([target]);
        var adds = game.Record<StackObjectAddedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(second, ZoneType.Battlefield, carol), new(first, ZoneType.Battlefield, alice)]);
        await game.ResolveAsync();
        adds.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(t => t.Source)
            .Where(source => source == first || source == second).Should().Equal(first, second);
        var resolvedSources = resolved.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(t => t.Source);
        resolvedSources.Should().Contain(first);
        if (ward)
        {
            resolvedSources.Should().Contain(target, "its ward resolved");
            resolvedSources.Should().NotContain(second, "the payer had no mana for ward");
        }
        else resolvedSources.Should().Contain(second);
        (target.Power, target.Toughness).Should().Be(ward ? before : (before.Power, before.Toughness + 3));
        (other.Power, other.Toughness).Should().Be((4, 4));
        crowd.Should().OnlyContain(c => c.Power == 2 && c.Toughness == 2);
    }

    [Fact]
    public async Task CloneCopiesTheEntryAbilityWithoutCopyingTheTemporaryBonus()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Creature)await game.EnterAsync(game.Alice, Skirmisher);
        game.Script(game.Alice).QueueTargets([source]);
        await game.ResolveAsync();
        (source.Power, source.Toughness).Should().Be((3, 3));

        var target = (Creature)game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(source);
        game.Script(game.Alice).QueueTargets([target]);
        var copy = (Creature)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();

        copy.GetEffectiveName().Should().Be(Skirmisher);
        (copy.Power, copy.Toughness).Should().Be((2, 2));
        (target.Power, target.Toughness).Should().Be((4, 4));
        (source.Power, source.Toughness).Should().Be((3, 3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PumpStacksWithCountersAndASwitch_ThenExpiresWithDamage(bool switchFirst)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var creature = (Creature)game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(PtEffects.BecomesPt(creature, 1, 3));
            CountersService.Add(creature, CounterType.PlusOnePlusOne, 1);
            if (switchFirst) game.Services.Effects.Register(PtEffects.SwitchPt(creature));
        }
        await PumpWith("Daybreak Charger");
        if (!switchFirst) game.Services.Effects.Register(PtEffects.SwitchPt(creature));
        (creature.Power, creature.Toughness).Should().Be((4, 4));
        await PumpWith(Skirmisher);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(creature, -1, 0));
        (creature.Power, creature.Toughness).Should().Be((5, 4));
        creature.MarkDamage(3);
        await game.RunTurnAsync(game.Alice);
        creature.Zone.Should().Be(ZoneType.Battlefield, "cleanup removes damage and expires the pump at the same time (CR 514.2)");
        creature.MarkedDamage.Should().Be(0);
        (creature.Power, creature.Toughness).Should().Be((4, 2));

        async Task PumpWith(string name)
        {
            game.Script(game.Alice).QueueTargets([creature]);
            await game.EnterAsync(game.Alice, name);
            await game.ResolveAsync();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcessionRemovesTheTriggerOrItsTarget(bool controllerLeaves)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = ScenarioKit.Steal(game, game.Bob, game.Alice, Skirmisher);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var untouched = (Creature)game.Place(game.Carol, "Hill Giant");
        game.Script(game.Alice).QueueTargets([target]);
        Task? concession = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>().Which.Source.Should().BeSameAs(source);
            concession = game.Game.ConcedeWhenNextChecked(controllerLeaves ? game.Alice : game.Bob);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);
        (target.Power, target.Toughness).Should().Be((2, 2));
        (untouched.Power, untouched.Toughness).Should().Be((3, 3));
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(Skirmisher, "Plains", false, 3, null)]
    [InlineData("Glorious Charge", "Plains", true, 3, null)]
    [InlineData("Awaken the Bear", "Forest", false, 5, "Trample")]
    public async Task SnapshotReplayKeepsTheChosenCreaturesAndCleanup(string name, string land, bool team, int boosted, string? keyword)
    {
        const int seed = 6002;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [name], Battlefield: team ? [land, land, land, "Grizzly Bears"] : [land, land, land]),
            new Seat(Battlefield: team ? [] : ["Grizzly Bears"]), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == name);
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (name == Skirmisher ? live.LiveStack.Top is not ITriggeredAbility : live.LiveStack.Count == 0)
            {
                GameCommand command;
                if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                    command = new ChooseTargetsCommand([Bear(live).InstanceId]);
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                    command = new ChooseManaCommand([]);
                else if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true)
                    command = LiveTable.Cast(card);
                else
                    command = SnapshotReplayTests.NextCommand(live, prompt);
                prompt = await Answer(live, prompts.Reader, prompt, command);
            }

            var pending = Fork(live);
            // #6048: the frame is carried with the target it chose as it went on the stack (CR 603.3d, 400.7),
            // and what it does there is the copy's own.
            pending.State.IsComplete.Should().BeTrue();
            Bear(live).Toughness.Should().Be(2);
            var copiedBear = (Creature)pending.State.CardMap[Bear(live).InstanceId];
            using (pending.Game.EnterScope()) copiedBear.Toughness.Should().Be(2);
            using (pending.Driver.Open()) await pending.Driver.PriorityRoundAsync();
            using (pending.Game.EnterScope()) CheckBoost(copiedBear);
            Bear(live).Toughness.Should().Be(2);

            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            var actual = await Finish(live, prompts.Reader, prompt);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        Creature Bear(GameFacade facade) => (Creature)(team ? facade.Alice : facade.Bob).Zones.Battlefield.GetCards()
            .Single(c => c.Name == "Grizzly Bears");

        static SandboxGame Fork(GameFacade facade) =>
            SandboxGame.From(facade.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: facade.LiveStack);

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
                prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
            var bear = Bear(facade);
            CheckBoost(bear);
            var copy = Fork(facade);
            var copiedBear = (Creature)copy.State.CardMap[bear.InstanceId];
            CheckBoost(copiedBear);
            using (copy.Driver.Open()) await copy.Driver.RunTurnAsync(copy.State.Players[1], 2);
            Stats(copiedBear).Should().Be((2, 2));
            if (keyword is not null) CombatAbilities.HasKeyword(copiedBear, keyword).Should().BeFalse();
            CheckBoost(bear);
            while (bear.Toughness != 2)
                prompt = await Answer(facade, reader, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
            if (keyword is not null) CombatAbilities.HasKeyword(bear, keyword).Should().BeFalse();
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }

        void CheckBoost(Creature bear)
        {
            Stats(bear).Should().Be((boosted, boosted));
            if (keyword is not null) CombatAbilities.HasKeyword(bear, keyword).Should().BeTrue();
        }
    }
}

public sealed partial class PumpUntilEndOfTurnProof : WholeLineProof<PumpUntilEndOfTurnFamily>
{
    private static readonly PumpUntilEndOfTurnFamily Reader = new();

    private static readonly Lazy<IReadOnlyDictionary<LineReading, CardEntity>> Exemplars = new(() =>
    {
        var played = Reader.PlayedCards().ToHashSet(StringComparer.Ordinal);
        return FamilyCards.PoolLines().SelectMany(c => c.Lines.Select(line => (c.Card, Reading: Reader.Read(c.Card, line.RecordText))))
            .Where(c => c.Reading is not null).GroupBy(c => c.Reading!)
            .ToDictionary(group => group.Key, group => group.OrderBy(c => !played.Contains(c.Card.Name)).First().Card);
    });

    protected override CardEntity Host(LineReading node)
    {
        if (Exemplars.Value.TryGetValue(node, out var printed)) return printed;
        var host = Exemplars.Value.FirstOrDefault(example => example.Key.Self == node.Self && example.Key.Rest == node.Rest
                && IsSpell(example.Key) == IsSpell(node)).Value
            ?? new CardEntity { Name = "Fixture", TypeLine = IsSpell(node) ? "Instant" : "Creature — Bear" };
        var partition = Partition(node);
        return PumpUntilEndOfTurnFamily.IsUnrestrictedSelf(partition)
            || partition == PumpUntilEndOfTurnFamily.LimitedSelf && node.Rest is null
            || partition == PumpUntilEndOfTurnFamily.ActivatedOtherTrample
            ? new CardEntity { Name = host.Name, TypeLine = host.TypeLine, OracleText = Family.TryRender(node) }
            : host;
    }

    internal static string Partition(LineReading node) => node.Parameters.Split(';')[0];

    public override string PartitionOf(LineReading node) => Partition(node);

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["target"] = scene.Game.Place(
            Partition(node) is PumpUntilEndOfTurnFamily.Team or PumpUntilEndOfTurnFamily.SpellTeam
                ? scene.You : scene.Game.Bob, "Grizzly Bears");
        if (IsSpell(node))
        {
            scene.Facts["printed-spell"] = node;
            return;
        }
        if (Partition(node) != PumpUntilEndOfTurnFamily.Enters)
        {
            scene.Facts["cost"] = node.Parameters.Split(';')[3];
            scene.Facts["uses"] = PumpUntilEndOfTurnFamily.IsUnrestrictedSelf(Partition(node)) ? 2 : 1;
            scene.Facts["life"] = scene.You.LifeTotal;
            if (node.Rest is not null) scene.Facts["host"] = Host(node);
        }
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        if (IsSpell(node))
        {
            await PlaySpellReading(node, scene, omitLine);
            return;
        }
        if (Partition(node) != PumpUntilEndOfTurnFamily.Enters)
        {
            await PlayActivationReading(node, scene, omitLine);
            return;
        }
        game.Script(you).QueueTargets([scene.Facts["target"]!]);
        scene.Facts["firings"] = game.Record<StackObjectAddedEvent>();
        if (Exemplars.Value.TryGetValue(node, out var row)
            && Reader.PlayedCards().Contains(row.Name))
        {
            var source = (Permanent)game.Game.CreateCard(you, row.Name);
            if (omitLine)
                source.RemoveAbility(source.Abilities.OfType<TriggeredAbility>().Single(a => a.TargetRequests.Count == 1));
            await game.EnterAsync(you, source);
        }
        else
        {
            // For a valid changed reading or a card with an unproved sibling, build just this frame.
            var builder = CardDefinition.Creature("Fixture", "", 2, 2);
            if (!omitLine) builder.WithAbility(Family.Define(node)!.Value.Single());
            await game.EnterAsync(you, (Card)DefinitionBuild.Build(builder.Build(), you));
        }
        await game.ResolveAsync();
    }

    private async Task PlayActivationReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        if (scene.Facts.TryGetValue("host", out var host) && Family.Read((CardEntity)host!, Family.TryRender(node)!) != node)
            throw new NotSupportedException("The reading must identify the printed face in this game.");
        var frame = (ActivatedAbilityDef)Family.Define(node)!.Value.Single();
        Permanent source;
        if (Exemplars.Value.TryGetValue(node, out var row) && Reader.PlayedCards().Contains(row.Name))
            source = (Permanent)game.Place(you, row.Name);
        else
            source = game.Place(you, (Permanent)DefinitionBuild.Build(
                CardDefinition.Creature("Fixture", "", 2, 2).WithAbility(frame), you));
        var affected = frame.Effect is EffectDef.ModifyPt { Who: Affected.ThisObject }
            ? source : (Creature)scene.Facts["target"]!;
        scene.Facts["affected"] = affected;
        scene.Facts["before"] = PumpUntilEndOfTurnProofTests.Stats(affected);
        // The baseline plays a distinct reading. The per-card games play each occurrence of it.
        var ability = PumpUntilEndOfTurnProofTests.PumpAbilities(source, node).First();
        if (omitLine)
        {
            source.RemoveAbility(ability);
            return;
        }
        var units = ManaPayment.Pay((string)scene.Facts["cost"]!, 0, 0).Units;
        var uses = (int)scene.Facts["uses"]!;
        var activated = 0;
        for (; activated < uses; activated++)
        {
            ManaPayment.Add(game, you, units);
            var placed = frame.Targets.Count == 0
                ? await game.ActivateAsync(you, ability)
                : await game.ActivateAsync(you, ability, scene.Facts["target"]!);
            if (!placed) break;
            await game.ResolveAsync();
        }
        scene.Facts["activated"] = activated;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var (power, toughness) = Amounts(node);
        if (IsSpell(node))
        {
            CheckSpellReading(scene);
            return;
        }
        if (Partition(node) != PumpUntilEndOfTurnFamily.Enters)
        {
            scene.Facts.TryGetValue("activated", out var activated).Should().BeTrue();
            var uses = (int)scene.Facts["uses"]!;
            activated.Should().Be(uses);
            var (p, t) = ((int, int))scene.Facts["before"]!;
            PumpUntilEndOfTurnProofTests.Stats((Permanent)scene.Facts["affected"]!).Should().Be((p + uses * power, t + uses * toughness));
            if (Partition(node) == PumpUntilEndOfTurnFamily.ActivatedOtherTrample)
                CombatAbilities.HasTrample((Permanent)scene.Facts["affected"]!).Should().BeTrue();
            scene.You.ManaPool.Total.Should().Be(0);
            scene.You.LifeTotal.Should().Be((int)scene.Facts["life"]!, "the proof pays the printed mana cost with mana");
            return;
        }
        var target = (Creature)scene.Facts["target"]!;
        ((List<StackObjectAddedEvent>)scene.Facts["firings"]!).Select(e => e.StackObject)
            .OfType<TriggeredAbility>().Should().ContainSingle();
        (target.Power, target.Toughness).Should().Be((2 + power, 2 + toughness));
        ScenarioKit.Unchanged(before, after, 1);
    }

    internal static (int Power, int Toughness) Amounts(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        return (int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (p, t) = Amounts(node);
        var partition = Partition(node);
        if (IsSpell(node))
        {
            foreach (var mutation in SpellMutations(node, p, t)) yield return mutation;
            yield break;
        }
        if (partition != PumpUntilEndOfTurnFamily.Enters)
        {
            var cost = node.Parameters.Split(';')[3];
            if (PumpUntilEndOfTurnFamily.IsUnrestrictedSelf(partition))
                yield return node with { Parameters = $"{PumpUntilEndOfTurnFamily.LimitedSelf};{p};{t};{cost}" };
            if (partition == PumpUntilEndOfTurnFamily.FixedSelfToughness)
                yield return node with { Parameters = $"{PumpUntilEndOfTurnFamily.FixedSelfPower};{p};0;{cost}" };
            yield return node with { Parameters = $"{partition};{p + 1};{t};{cost}" };
            yield return node with { Parameters = $"{partition};{p};{t + 1};{cost}" };
            yield return node with { Parameters = $"{partition};{p};{t};{{1}}{cost}" };
            yield return node with { Parameters = $"{partition};{p};{t};{cost};as-sorcery" };
            yield return node with { Parameters = $"enters;{p};{t};{cost}" };
            yield return node with { Parameters = $"{partition};{p};{t};{cost};trample" };
            yield return node with { Parameters = $"{partition};{p};{t};{cost};next-turn" };
            yield return node with { Self = "target creature" };
            yield break;
        }
        yield return node with { Parameters = $"enters;{p + 1};{t}" };
        yield return node with { Parameters = $"enters;{p};{t + 1}" };
        yield return node with { Parameters = $"spell;{p};{t}" };
        yield return node with { Parameters = $"enters;{p};{t};trample" };
        yield return node with { Parameters = $"enters;{p};{t};permanent" };
        yield return node with { Parameters = $"enters;{p};{t};next-turn" };
        yield return node with { Self = "another creature" };
    }
}
