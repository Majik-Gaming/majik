using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.TriggeredEffects;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Simulation;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The proof of the watched-event partition, one set of games for every event of the product: a departure is played
/// against a board on which creatures of every kind the words can speak of die one after another (CR 603.2, 603.10a, 700.4),
/// an entry by permanents that have, and lack, each word of the noun entering under either player (CR 603.6a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[Collection(nameof(WatchedDeathInAGameTests))]
public sealed partial class WatchedDeathInAGameTests(ITestOutputHelper output)
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = WatchedEventPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    /// <summary>Departure and source-untap games use the frame. A handwritten factory's own trigger needs its own proof.</summary>
    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        (!Departure().IsMatch(line.Text) && !(line.Text.Contains("untap ", StringComparison.Ordinal)
            && SelfReference.Normalise(line.Text, card).EndsWith("untap ~.", StringComparison.Ordinal)))
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || !EmbeddedCardRepository.HasFactory(card.Name);

    // Another permanent's departure, or the host's: never "when this creature dies".
    [GeneratedRegex(@"^(?:Whenever (?:.+ or )?(?:an?|another|one or more) .+?|When(?:ever)? (?:enchanted|equipped) (?:creature|artifact|permanent))"
        + @" (?:dies?|dies or is put into exile|(?:is|are) put into (?:a|your|an opponent's|a player's) graveyard(?: from the battlefield)?"
        + @"|(?:is|are) exiled from the battlefield|leaves? the battlefield(?: without dying)?), ")]
    private static partial Regex Departure();

    // The other readings are played by WatchedDeathInAGameTestsSecondPart, in another CI job.
    [SlicedTheory]
    [MemberData(nameof(WatchedDeathInAGameTestsSecondPart.ReadingsOfTheFirstPart),
        MemberType = typeof(WatchedDeathInAGameTestsSecondPart))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task EveryReadingTriggersOnTheDeathsItsWordsName(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Fact]
    public async Task CombatDamageToAPlayerKeepsItsAmountAndTarget()
    {
        var readings = PoolReadings().Where(reading =>
            reading.Parameters.Contains(" deals combat damage to a player^ ", StringComparison.Ordinal)
            && (reading.Parameters.Contains("^ create that many ", StringComparison.Ordinal)
                || reading.Parameters.Contains(" that player controls.", StringComparison.Ordinal))).ToArray();
        Assert.NotEmpty(readings);
        foreach (var reading in readings)
        {
            await EveryReadingTriggersOnTheDeathsItsWordsName(reading);
            using var game = Table.New(deck: ScenarioKit.Library);
            await PlayEntryOrAttackWithReplacements(game, reading);
        }
    }

    // The catalog names the theory above as the proof of every reading of the partition, and the second part's theory plays
    // most of them: neither may go missing, be skipped or lose a reading.
    [Fact]
    public void TheTwoPartsPlayEveryReadingOnce()
    {
        var played = new List<LineReading>();
        foreach (var part in new[] { typeof(WatchedDeathInAGameTests), typeof(WatchedDeathInAGameTestsSecondPart) })
        {
            var test = part.GetMethod(nameof(EveryReadingTriggersOnTheDeathsItsWordsName));
            Assert.NotNull(test);
            var theory = test.GetCustomAttribute<SlicedTheoryAttribute>();
            Assert.NotNull(theory);
            Assert.Null(theory.Skip);
            var rows = test.GetCustomAttributes<MemberDataAttribute>().SelectMany(data => data.GetData(test))
                .Select(row => (LineReading)row[0]).ToList();
            Assert.NotEmpty(rows);
            played.AddRange(rows);
        }
        var all = ((IEnumerable<object[]>)Readings()).Select(row => (LineReading)row[0]).ToList();
        all.Except(played).Should().BeEmpty("one of the two parts plays each reading");
        played.Should().HaveCount(all.Count, "and one of them alone");
    }

    [Theory]
    [InlineData("suspect enchanted creature")]
    [InlineData(UpToGoadInstructionGame.PlayerGroup)]
    [InlineData("tap up to one target creature and goad it")]
    [InlineData("put a +1/+1 counter on target creature and goad it")]
    [InlineData("goad target creature an opponent controls")]
    [InlineData("investigate for each goaded creature you control")]
    public async Task DesignationReadingsDistinguishTheirOwnEvents(string instruction)
    {
        var readings = PoolReadings().Where(reading =>
            reading.Parameters.Contains("^ " + instruction, StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(readings);
        foreach (var reading in readings)
        {
            await EveryReadingTriggersOnTheDeathsItsWordsName(reading);
            using var game = Table.New(deck: ScenarioKit.Library);
            await PlayEntryOrAttackWithReplacements(game, reading);
        }
    }

    public static TheoryData<LineReading> DeclaredAttackReadings()
    {
        var data = new TheoryData<LineReading>();
        foreach (var reading in Readings())
            if (DeclaredAttackReadingGame.Plays(TriggeredLineFamily.Frame(reading)))
                data.Add(reading);
        return data;
    }

    [Theory]
    [MemberData(nameof(DeclaredAttackReadings))]
    public Task DeclaredAttackReadingsDistinguishTheirPrintedWords(LineReading reading) =>
        EveryReadingTriggersOnTheDeathsItsWordsName(reading);

    public static TheoryData<LineReading> TapHostReadings()
    {
        var data = new TheoryData<LineReading>();
        foreach (var reading in Readings())
            if (WatchedTapPrintedGame.Knows(TriggeredLineProof.Line(reading))) data.Add(reading);
        return data;
    }

    [Theory]
    [MemberData(nameof(TapHostReadings))]
    public Task TapHostReadingsDistinguishTheirPrintedWords(LineReading reading) =>
        EveryReadingTriggersOnTheDeathsItsWordsName(reading);

    [Fact]
    public Task CaughtInTheBrightsReadsItsVehicleAttack() =>
        EveryReadingTriggersOnTheDeathsItsWordsName(new LineReading(TriggeredLineFamily.FamilyName,
            Partition + ";When a Vehicle you control attacks^ exile enchanted creature."));

    [Theory]
    [InlineData("Angelic Chorus", 1)]
    [InlineData("Ankh of Mishra", 1)]
    [InlineData("Kavu Lair", 1)]
    [InlineData("Rampaging Ferocidon", 3)]
    [InlineData("Zo-Zu the Punisher", 1)]
    public void EntryLinesStayOutsideTheDepartureInstructionRows(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(printed => printed.Number == number);
        if (Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out _) is { } syntax)
            Assert.False(TriggerProductGame.Allowed(syntax));
        Assert.Null(new TriggeredLineFamily().Read(card, line));
    }

    [Theory]
    [InlineData("Whenever another creature you control leaves the battlefield without dying^ draw a card.",
        "without dying", "")]
    [InlineData("Whenever an artifact is put into an opponent's graveyard from the battlefield^ you may draw a card.",
        "an opponent's graveyard", "your graveyard")]
    [InlineData("Whenever a creature is exiled from the battlefield^ draw a card.", "is exiled from the battlefield", "dies")]
    [InlineData("When enchanted creature dies^ return that card to the battlefield under your control.",
        "your control", "its owner's control")]
    [InlineData("When enchanted creature dies^ return that card to the battlefield tapped under its owner's control.",
        "battlefield tapped", "battlefield")]
    public async Task TheDepartureBoardRejectsAChangedEventOrArrival(string line, string from, string to)
    {
        var reading = new LineReading(TriggeredLineFamily.FamilyName, Partition + ";" + line);
        var mutation = reading with { Parameters = reading.Parameters.Replace(from, to, StringComparison.Ordinal).Replace(" ^", "^", StringComparison.Ordinal) };
        var changed = TriggeredLineFamily.Frame(mutation);
        Assert.NotNull(changed);
        Assert.NotEqual(TriggeredLineFamily.Frame(reading), changed);
        await ProofRunner.For(new TriggeredLineProof()).Baseline(reading);
        using var game = Table.New(deck: ScenarioKit.Library);
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => new WatchedEventGame().Play(game, reading, changed));
    }

    [Fact]
    public Task AnExploreFiringDistinguishesYourCreatureFromAnOpponents() =>
        EveryReadingTriggersOnTheDeathsItsWordsName(new LineReading(TriggeredLineFamily.FamilyName,
            Partition + ";Whenever a creature you control explores^ target creature an opponent controls gets -2/-2 until end of turn."));

    [Fact]
    public Task APrivateLookAndOptionalMoveDetectsLineRemoval() =>
        EveryReadingTriggersOnTheDeathsItsWordsName(new LineReading(TriggeredLineFamily.FamilyName,
            Partition + ";When ~ enters^ look at the top card of target player's library. You may put that card into their graveyard.",
            "this creature"));

    [Theory]
    [InlineData("When you control a creature with toughness 2 or less^ sacrifice ~.", "this creature")]
    [InlineData("When you control no other artifacts^ sacrifice ~.", "this creature")]
    [InlineData("When you control no lands^ sacrifice ~.", "this creature")]
    [InlineData("At the beginning of your upkeep^ if you control another nonland permanent^ sacrifice ~.", "this creature")]
    [InlineData("At the beginning of the end step^ destroy all Goblins.")]
    [InlineData("At the beginning of each end step^ create a token that's a copy of target creature token that entered the battlefield this turn.")]
    [InlineData("At the beginning of each end step^ discard your hand.")]
    [InlineData("At the beginning of each end step^ each player discards their hand.")]
    [InlineData("At the beginning of each end step^ if you gained life this turn^ create a 1/1 black Bat creature token with flying.")]
    [InlineData("At the beginning of each end step^ if you gained life this turn^ create a 4/4 white Angel creature token with flying.")]
    [InlineData("At the beginning of each end step^ if you gained life this turn^ create a 5/5 white Horse creature token.")]
    [InlineData("At the beginning of each end step^ if you gained life this turn^ put a +1/+1 counter on ~.", "Lucky")]
    [InlineData("At the beginning of each end step^ if you gained life this turn^ untap ~.", "Ragost")]
    public Task TheStateAndEndStepBoardsDistinguishThePrintedConditions(string reading, string? self = null) =>
        EveryReadingTriggersOnTheDeathsItsWordsName(new LineReading(TriggeredLineFamily.FamilyName, Partition + ";" + reading, self));

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData("Pinnacle Starcage")]
    [InlineData("Temporary Lockdown")]
    [InlineData("Sigrid, God-Favored")]
    public async Task ASourceBoundExileReadingWorksWithItsOwnSourceAndAfterDeparture(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = PrintedLines.Of(card).Select(line => new TriggeredLineFamily().Read(card, line))
            .OfType<LineReading>().Single(node => node.Parameters.Contains("until ~ leaves", StringComparison.Ordinal));

        await EveryReadingTriggersOnTheDeathsItsWordsName(reading);
        using var game = Table.New(deck: ScenarioKit.Library);
        await PlayEvent(game, reading, TriggeredLineFamily.Frame(reading), sourceLeaves: true);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task EveryCardsCopyWatchesItsOwnDeaths() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task AStolenSourceWatchesForItsController() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ControlChange, TriggeredLineProofTests.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task AThirdSeatsDeathsAreAskedTheSameWords() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ThreeSeats, TriggeredLineProofTests.Plays, output);

    // CR 113.7a, 603.10a: the ability is on the stack without its source; what it does to a player still happens.
    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheSourceLeavesWithTheFiringWaiting()
    {
        foreach (var reading in PoolReadings())
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            if (TriggeredLineFamily.Frame(reading) is { } conditional && DepartureConditionCardGame.Plays(conditional))
            {
                await DepartureConditionCardGame.PlayFixture(game, conditional, conditional, sourceLeaves: true);
                continue;
            }
            if (TriggeredLineFamily.Frame(reading) is { When: TriggerDef.ObjectLeaves } attachment
                && AttachSourceInstructionGame.MoveOf(attachment) is not null)
            {
                await AttachSourceInstructionGame.PlayReading(game, reading, attachment, attachment, sourceLeaves: true);
                continue;
            }
            if (!IsDeparture(reading) || ProductLine(reading) is { Event: WatchedDepartureEventGame })
            {
                try
                {
                    await PlayEvent(game, reading, TriggeredLineFamily.Frame(reading), doubled: false, sourceLeaves: true);
                }
                catch (Exception failure)
                {
                    throw new InvalidOperationException($"Source departure scenario for {reading.Parameters}", failure);
                }
                continue;
            }

            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            var you = Table.Of(game).You;
            var source = Source(game, you, words, TriggeredLineFamily.Frame(reading));
            var victim = TriggeredLineGames.ANamedVictim(game, words, you, source);
            if (words.Dealt is not null) TriggeredLineGames.AimDamage(game, you, words, () => source);
            var counted = words.Own as CountedAmountEffectGame;
            counted?.Arrange(game, you, words, () => source);
            var countedDamage = words.Own as CountedDamageEffectGame;
            countedDamage?.Arrange(game, you, words, () => source);
            countedDamage?.MeasureDeparture(game, victim);
            var aimedLoss = words.Own as TargetLifeLossEffectGame;
            aimedLoss?.Arrange(game, you, words, () => source);
            var discard = words.Own as PlayersDiscardEffectGame;
            discard?.Arrange(game, you, words, () => source);
            var mill = words.Own as MillTriggeredEffectGame;
            mill?.Arrange(game, you, words, () => source);
            var joined = words.Own as JoinedSeatChangesEffectGame;
            joined?.Arrange(game, you, words, () => source);
            if (words.Optional) game.Script(you).QueueYesNo(true);
            if (words.Pays is { } price) TriggeredLineGames.Fund(game, you, price);
            var counterTarget = words is { Counters: > 0, Subject: "target creature you control" }
                ? TriggerEventGame.Creature(game, you) : null;
            if (counterTarget is { } recipient) game.Script(you).OtherTargets = _ => [recipient];
            else if (words.Own is { Aims: true }) game.Script(you).OtherTargets = aim => [aim.LegalCandidates[0]];
            var to = TriggeredLineGames.NamedDestination(words.Trigger);
            var observed = words.Own as DepartureInstructionGame;
            observed?.BeforeMove(game, you, words, new ZoneMove(victim, to), fires: true);
            game.Leave(victim, to);
            game.Services.Triggers.PendingCount.Should().Be(1, reading.Parameters);
            game.Leave(source, ZoneType.Exile);
            // Words about leaving the battlefield can name the source's own leaving, a second firing.
            var firings = game.Services.Triggers.PendingCount;
            if (words.Optional && firings > 1) game.Script(you).QueueYesNo(true);
            var (hand, life) = (you.Zones.Hand.GetCards().Count(), you.LifeTotal);
            counted?.PrepareAmount(game, you, source);
            countedDamage?.Prepare(game, words, []);
            var before = counted is null && countedDamage is null && aimedLoss is null && discard is null && mill is null && joined is null && observed is null
                ? null : Snapshot.Of(game);

            await game.ResolveAsync();

            if (before is not null)
            {
                var after = Snapshot.Of(game);
                counted?.Check(game, you, words, [], before, after, firings);
                countedDamage?.Check(game, you, words, [], before, after, firings);
                aimedLoss?.Check(game, you, words, [], before, after, firings);
                discard?.Check(game, you, words, [], before, after, firings);
                mill?.Check(game, you, words, [], before, after, firings);
                joined?.Check(game, you, words, [], before, after, firings);
                observed?.Check(game, you, words, [], before, after, firings);
            }
            // A joined instruction's own check covers every seat's hand and life.
            if (discard is null && joined is null && observed is null && counted is null && countedDamage is null)
                you.Zones.Hand.GetCards().Count().Should().Be(hand + words.Draws * firings, reading.Parameters);
            var selfDamage = words.Dealt is { To: "you" } dealt ? dealt.Amount : 0;
            if (joined is null && observed is null && counted is null && countedDamage is null)
                you.LifeTotal.Should().Be(life + (words.Gains - words.YouLose - selfDamage) * firings, reading.Parameters);
            if (counterTarget is not null && words.Counter is { } counter)
                counterTarget.Counters.Count(counter).Should().Be(words.Counters * firings, reading.Parameters);
            source.Zone.Should().Be(ZoneType.Exile, reading.Parameters);
        }
    }

    // CR 614.6, 700.4: exiled instead, it never dies. CR 614.1c, 614.12: a permanent made to enter tapped is the same entry,
    // and what the ability places or creates is doubled (CR 614.1a).
    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AGraveyardReplacedByExileTriggersNothing()
    {
        foreach (var reading in PoolReadings())
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            if (TriggeredLineFamily.Frame(reading) is { } conditional && DepartureConditionCardGame.Plays(conditional))
            {
                await DepartureConditionCardGame.PlayFixture(game, conditional, conditional, deathReplaced: true);
                continue;
            }
            if (TriggeredLineFamily.Frame(reading) is { When: TriggerDef.ObjectLeaves } attachment
                && AttachSourceInstructionGame.MoveOf(attachment) is not null)
            {
                await AttachSourceInstructionGame.PlayReading(game, reading, attachment, attachment,
                    sourceLeaves: false, deathReplaced: true);
                continue;
            }
            if (!IsDeparture(reading))
            {
                await PlayEntryOrAttackWithReplacements(game, reading);
                continue;
            }

            if (RoleAndIncubateInstructionInAGameTests.IsIncubationFixture(TriggeredLineProof.Line(reading)))
            {
                await RoleAndIncubateInstructionInAGameTests.IncubationFixture(game, TriggeredLineProof.Line(reading),
                    TriggeredLineFamily.Frame(reading), deathReplaced: true);
                continue;
            }
            if (ProductLine(reading) is { Event: WatchedDepartureEventGame } death)
            {
                var watcher = CardDefinition.Creature("Fixture Source", "", 2, 8)
                    .WithAbility(TriggeredLineFamily.Frame(reading)!);
                game.Place(game.Alice, DefinitionBuild.Build(watcher.Build(), game.Alice));
                await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
                var named = TriggerEventGame.Creature(game, death.Head.Contains("an opponent controls", StringComparison.Ordinal)
                    ? game.Bob : game.Alice);
                DiesDrawProof.Kill(game, named);
                Assert.Equal(ZoneType.Exile, named.Zone);
                Assert.Equal(death.Head.EndsWith("leaves the battlefield", StringComparison.Ordinal) ? 1 : 0,
                    game.Services.Triggers.PendingCount);
                continue;
            }

            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            var you = Table.Of(game).You;
            var source = Source(game, you, words, TriggeredLineFamily.Frame(reading));
            var victim = TriggeredLineGames.ANamedVictim(game, words, you, source);
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);

            DiesDrawProof.Kill(game, victim);

            victim.Zone.Should().Be(ZoneType.Exile, reading.Parameters);
            // CR 614.6: it still left the battlefield.
            game.Services.Triggers.PendingCount.Should().Be(
                TriggeredLineGames.NamesDestination(words.Trigger, ZoneType.Exile) ? 1 : 0, reading.Parameters);
        }
    }

    [Fact]
    public async Task ColossalWhaleTargetsTheDefendingPlayerEvenWithDoublingSeason()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var card = EmbeddedCardRepository.Shared.GetByName("Colossal Whale")!;
        var reading = PrintedLines.Of(card).Select(line => new TriggeredLineFamily().Read(card, line))
            .OfType<LineReading>().Single();
        await PlayEntryOrAttackWithReplacements(game, reading);
    }

    private static async Task PlayEntryOrAttackWithReplacements(TestGame game, LineReading reading)
    {
        var line = TriggeredLineProof.Line(reading);
        if (WatchedTapPrintedGame.Knows(line))
        {
            await WatchedTapPrintedGame.PlayReading(game, line, TriggeredLineFamily.Frame(reading),
                sourceLeaves: false, doubled: true);
            return;
        }
        if (IsReturningAura(reading))
        {
            await PlayReturningAuraFixture(game, TriggeredLineFamily.Frame(reading), replace: true);
            return;
        }
        if (ProductLine(reading) is { Event: OwnerGraveyardDepartureEventGame } graveyard)
        {
            var you = game.Alice;
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            var fixture = CardDefinition.Creature("Fixture Source", "", 2, 8)
                .WithAbility(TriggeredLineFamily.Frame(reading)!);
            game.Place(you, DefinitionBuild.Build(fixture.Build(), you), ZoneType.Graveyard);
            var owner = graveyard.Head == OwnerGraveyardDepartureEventGame.Yours ? you : game.Bob;
            var victim = TriggerEventGame.Creature(game, owner);
            game.Leave(victim, ZoneType.Graveyard);
            Assert.Equal(ZoneType.Exile, victim.Zone);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            return;
        }
        if (TriggeredLineFamily.Frame(reading) is { When: TriggerDef.WatchedDamage } damage)
        {
            await WatchedDamagePrintedGames.PlayFrame(game, reading, damage, damage, sourceLeaves: false, prevented: true);
            return;
        }
        var product = ProductLine(reading);
        if (product is not { Event: SelfLeavesEventGame })
            await ScenarioKit.PutReplacement(game, game.Bob, "Thalia, Heretic Cathar");
        // The state fixture owns the permanents whose absence it is about to prove.
        await ScenarioKit.PutReplacement(game, product is { Event: ControlStateEventGame } ? game.Bob : game.Alice, "Doubling Season");
        try
        {
            var frame = TriggeredLineFamily.Frame(reading);
            if (frame is { When: TriggerDef.EntersSelf, Effect: EffectDef.PlayerSacrifices })
                await PlayEntrySacrificesWithExile(game, reading, frame);
            else
                await PlayEvent(game, reading, frame, doubled: true);
        }
        catch (Exception failure)
        {
            throw new InvalidOperationException($"Replacement scenario for {reading.Parameters}", failure);
        }
    }

    private static async Task PlayEntrySacrificesWithExile(TestGame game, LineReading reading, TriggeredAbilityDef frame)
    {
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var watcher = game.Place(game.Bob, "Blood Artist");
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();

        await PlayEvent(game, reading, frame, doubled: true);

        Assert.NotEmpty(sacrifices);
        Assert.All(sacrifices, sacrifice => Assert.Equal(ZoneType.Exile, sacrifice.SacrificedCard.Zone));
        Assert.DoesNotContain(triggers, trigger => ReferenceEquals(trigger.Ability.Source, watcher));
    }

    private const string SelfCastHead = "When you cast this spell, ";

    // A departure is played here, against a board of its own. Every other event has its game in TriggeredLineGames.
    private static bool IsDeparture(LineReading reading) =>
        TriggeredLineFamily.Frame(reading)!.When is TriggerDef.ObjectLeaves
            { To: not DepartureEvent.ReturnsToHand } departure
            && (departure.GraveyardOf is null || departure.WatchFromBattlefield);

    private static bool IsReturningAura(LineReading reading) => reading.Self == "this Aura"
        && TriggeredLineProof.Line(reading) ==
            "When ~ is put into a graveyard from the battlefield, return it to its owner's hand.";

    private static Task PlayReturningAuraFixture(TestGame game, TriggeredAbilityDef? frame,
        bool replace = false, bool changeObject = false)
    {
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var aura = CardDefinition.Enchantment("Fixture Returning Aura", "{G}").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        if (frame is not null) aura.WithAbility(frame);
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(aura.Build(), you));
        return GraveyardReturnTriggerInAGameTests.PlayAura(game, you, host, source, replace, changeObject);
    }

    // The source is on the battlefield first. It enters as the first of the entries when the words count its own entry, and
    // when they say "another", so that a source the noun names is seen to be left out (CR 603.6a).
    private static bool WantedWatchedAttack(LineReading reading, string line) =>
        WatchedAttackPrintedGame.Knows(line) &&
        TriggeredLineFamily.Frame(reading)?.When is TriggerDef.ObjectAttacks { Host: null, Goaded: false };

    private static Task PlayEvent(TestGame game, LineReading printed, TriggeredAbilityDef? frame, bool doubled = false,
        bool sourceLeaves = false)
    {
        if (TriggeredLineFamily.Frame(printed) is { } coin
            && CoinFlipEffectGame.SpecialFixture(game, coin, frame, sourceLeaves, replaced: doubled) is { } flip)
            return flip;
        if (TriggeredLineFamily.Frame(printed) is { } bound
            && BoundTokenTriggerCardGame.PlanFixture(game, bound, frame, doubled, sourceLeaves) is { } boundTokens)
            return boundTokens();
        if (TriggeredLineFamily.Frame(printed) is { } watched && WatchedConditionLineGame.Plays(watched))
            return WatchedConditionLineGame.PlayReading(game, watched, frame, sourceLeaves);
        if (TriggeredLineFamily.Frame(printed) is { When: TriggerDef.WatchedDamage } damage)
            return WatchedDamagePrintedGames.PlayFrame(game, printed, damage, frame, sourceLeaves, prevented: doubled);
        var watchedLine = TriggeredLineProof.Line(printed);
        if (RoleAndIncubateInstructionInAGameTests.IsIncubationFixture(watchedLine))
            return RoleAndIncubateInstructionInAGameTests.IncubationFixture(game, watchedLine, frame, doubled, sourceLeaves);
        if (TriggeredLineFamily.Frame(printed) is { } declared && DeclaredAttackReadingGame.Plays(declared))
        {
            var fixture = watchedLine.StartsWith("Whenever equipped creature", StringComparison.Ordinal)
                ? CardDefinition.Artifact("Fixture Source", "").WithSubtype(CardSubtype.Equipment)
                : watchedLine.StartsWith("Whenever enchanted player", StringComparison.Ordinal)
                    ? CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                        .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Player))
                    : CardDefinition.Creature("Fixture Source", "", 2, 8);
            if (frame is not null) fixture.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
            return DeclaredAttackReadingGame.Play(game, declared, watchedLine, source, sourceLeaves, doubled);
        }
        if (TriggeredLineFamily.Frame(printed)?.When is TriggerDef.BlockChange)
            return BlockChangePrintedGame.PlayReading(game, watchedLine, frame, sourceLeaves, doubled);
        if (WatchedAttachmentPrintedGame.Knows(watchedLine))
            return WatchedAttachmentPrintedGame.PlayReading(game, watchedLine, frame, sourceLeaves, doubled);
        if (WatchedTapPrintedGame.Knows(watchedLine))
            return WatchedTapPrintedGame.PlayReading(game, watchedLine, frame, sourceLeaves, doubled);
        if (WantedWatchedAttack(printed, watchedLine))
        {
            var head = watchedLine[..watchedLine.IndexOf(", ", StringComparison.Ordinal)];
            if (head.Contains("another ", StringComparison.Ordinal))
            {
                var matchingSource = WatchedCreatureFixtures.For(head).First(witness => witness.Fits).Body;
                return WatchedAttackPrintedGame.Play(game, matchingSource.Place(game, game.Alice, frame),
                    watchedLine, sourceLeaves, doubled);
            }
            var fixture = watchedLine.Contains("attacks enchanted player", StringComparison.Ordinal)
                ? CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Player))
                : CardDefinition.Creature("Fixture Source", "", 2, 8);
            if (frame is not null) fixture.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
            return WatchedAttackPrintedGame.Play(game, source, watchedLine, sourceLeaves, doubled);
        }
        if (LinkedCastInAGameTests.ReadsBargainEntry(TriggeredLineFamily.Frame(printed)))
            return LinkedCastInAGameTests.PlayEntryReading(game, printed.Rest!, frame, sourceLeaves);
        if (KickedEntryRewardInAGameTests.Reads(TriggeredLineFamily.Frame(printed)))
            return KickedEntryRewardInAGameTests.PlayReading(game, printed.Rest!, frame, sourceLeaves, doubled);
        if (KickedEntryReplacementInAGameTests.IsSweep(TriggeredLineFamily.Frame(printed)))
            return KickedEntryReplacementInAGameTests.PlayReading(game, printed.Rest!,
                TriggeredLineProof.Line(printed).Contains("destroy all lands", StringComparison.Ordinal), frame, sourceLeaves);
        if (EquipmentTokenInstructionGame.Plays(TriggeredLineFamily.Frame(printed)))
            return EquipmentTokenInstructionGame.Fixture(game, printed, frame, sourceLeaves, doubled);
        if (DungeonRulesInAGameTests.IsGraveyardCompletion(watchedLine))
            return DungeonRulesInAGameTests.PlayGraveyardReading(game, frame, sourceLeaves);
        if (TriggeredLineFamily.Frame(printed) is { } attachment && AttachSourceInstructionGame.MoveOf(attachment) is not null)
            return AttachSourceInstructionGame.PlayReading(game, printed, attachment, frame, sourceLeaves);
        if (JoinedBoardTrigger.Read(TriggeredLineProof.Line(printed)) is { } joined)
        {
            var fixture = CardDefinition.Creature("Fixture Source", "", 2, 8);
            if (joined.AimsAtAnArtifact) fixture.WithType(CardType.Artifact);
            if (frame is not null) fixture.WithAbility(frame);
            var source = DefinitionBuild.Build(fixture.Build(), game.Alice);
            return joined.Play(game, game.Alice, () => (Permanent)game.Place(game.Alice, source),
                () => (Permanent)game.Enter(game.Alice, source), sourceLeaves, doubled);
        }
        if (ProductLine(printed) is { } product)
        {
            var auraEntry = product.Event is SelfEntryEventGame && product.Event.HostedHeads.Contains(product.Head);
            var fixture = auraEntry || product.Head is SelfBecomesTargetEventGame.Enchanted or SelfBecomesTargetEventGame.EnchantedSpell
                || product.Head == AttachedAttackEventGame.Enchanted
                || product.Head.StartsWith("Whenever enchanted creature deals ", StringComparison.Ordinal)
                || product.Head == WatchedCombatDamageEventGame.EnchantedPlayer
                ? CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(
                        product.Head == WatchedCombatDamageEventGame.EnchantedPlayer
                            ? EnchantCreatureFamily.Host.Player : EnchantCreatureFamily.Host.Creature))
                : product.Head is AttachedAttackEventGame.Equipped or WatchedDepartureEventGame.EquippedDeath
                    || product.Head.StartsWith("Whenever equipped creature deals ", StringComparison.Ordinal)
                    ? CardDefinition.Artifact("Fixture Source", "").WithSubtype(CardSubtype.Equipment)
                : product.Kicked is { } kicked
                    ? CardDefinition.Creature(kicked.LinkedCardName, "{1}", 2, 8).WithAbility(new KickerDef("{1}"))
                : printed.Self == "this land" ? CardDefinition.Land("Fixture Source")
                    : product.ControlCondition == YouControlConditionGame.ExactlyOneCreature
                        ? CardDefinition.Enchantment("Fixture Source", "")
                        : CardDefinition.Creature("Fixture Source", "",
                              TriggeredLineFamily.Frame(printed)!.Effect.EventAmountNeeds == TriggerOffer.None ? 2 : 5, 8);
            if (product.Head == "When you control no other artifacts") fixture.WithType(CardType.Artifact);
            if (product.Head == WatchedEntryEventGame.AnotherDinosaur) fixture.WithSubtype(CardSubtype.Dinosaur);
            if (doubled && product.Instruction is CreatureTokensInstructionGame or SourceCountersInstructionGame)
                game.Place(game.Alice, "Doubling Season");
            TriggerProductGame.PrepareObjectAmountSource(fixture, product.Head, product.Words);
            if (product.Event is SelfBecomesTargetEventGame
                && SelfBecomesTargetEventGame.SubtypesOf(product.Head) is { Length: > 0 } kinds)
                fixture.WithSubtypes(kinds);
            if (frame is not null) fixture.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice),
                product.Event.StartsIn(0));
            return PlayProductLine(game, game.Alice, source, product, sourceLeaves);
        }
        if ((doubled || sourceLeaves) && TriggeredLineFamily.Frame(printed) is { } expected
            && LandAndTurnFactTriggerCardGame.PlanFixture(game, expected, frame, doubled, sourceLeaves) is { } play)
            return play();
        if (TriggeredLineFamily.Frame(printed) is { } growth && EntrantGrowthLineGame.Plays(growth))
            return EntrantGrowthLineGame.PlayFrame(game, growth, frame, doubled, sourceLeaves);
        var line = TriggeredLineProof.Line(printed);
        if (PermanentBanGame.IsDetain(line))
            return PermanentBanGame.PlayTriggerFixture(game, line, frame, sourceLeaves);
        if (IsReturningAura(printed))
            return PlayReturningAuraFixture(game, frame, changeObject: sourceLeaves);
        if (line.Contains(GraveyardReturnTriggerInAGameTests.BatchedReturn, StringComparison.Ordinal))
        {
            var fixture = CardDefinition.Creature("Fixture Return Watcher", "{2}{U}", 2, 3);
            if (frame is not null) fixture.WithAbility(frame);
            var watcher = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
            return GraveyardReturnTriggerInAGameTests.PlayReturnDraw(game, game.Alice, watcher,
                limited: line.EndsWith(GraveyardReturnTriggerInAGameTests.Once, StringComparison.Ordinal), sourceLeaves);
        }
        if (TriggeredLineFamily.Frame(printed) is { When: TriggerDef.SelfCast } ownCast)
        {
            if (line.StartsWith(SelfCastHead, StringComparison.Ordinal)
                && QuotedTokenEvidence.Read(line[SelfCastHead.Length..]) is { } evidence)
                return QuotedCreatureTokenEffectGame.PlayOwnCast(game, frame, evidence, sourceLeaves, doubled);
            var search = ownCast.Effect is EffectDef.SearchForLands ? line[SelfCastHead.Length..] : null;
            return SelfCastEventGame.PlayReading(game, frame, sourceLeaves, search, SelfCastEventGame.Own(line, ownCast.Effect));
        }
        var you = game.Alice;
        if (DiscoverEffectGame.CastEntryAmount(line) is { } discover)
        {
            var fixture = CardDefinition.Creature("Fixture Source", "{1}", 3, 8);
            if (frame is not null) fixture.WithAbility(frame);
            return DiscoverEffectGame.PlayCastEntry(game, you, discover,
                (Card)DefinitionBuild.Build(fixture.Build(), you), doubled, sourceLeaves);
        }
        if (line == "When ~ enters, " + CounterThenCastInstructionGame.WordsWithCondition + ".")
        {
            var fixture = CardDefinition.Creature("Fixture Source", "{1}", 3, 8).WithKeyword("Flash");
            if (frame is not null) fixture.WithAbility(frame);
            return new CounterThenCastInstructionGame().Play(game, you, game.Bob,
                game.Place(you, (Card)DefinitionBuild.Build(fixture.Build(), you), ZoneType.Hand), sourceLeaves);
        }
        if (TriggeredLineFamily.Frame(printed)?.Effect is EffectDef.AttackedPlayerRewards reward)
        {
            var aura = CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Player));
            if (frame is not null) aura.WithAbility(frame);
            var source = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(aura.Build(), you));
            return AttackedPlayerRewardsInAGameTests.PlayReading(game, you, game.Bob, source, reward,
                doubled ? 2 : 1, sourceLeaves);
        }
        var words = TriggeredWords.Of(line);
        // CR 603.4: the reading asks its words' condition and no looser or stricter one.
        if (doubled) words = words with { Doubler = you };
        if (words.VariableTokenBatch is { Amount: null } || words.Together?.Creation.ReadsAnnouncedX == true)
            return VariableTokenBatchEffectGame.PlayEntryFixture(game, you, words, frame, sourceLeaves);
        if (TriggeredIfWitness.IsKicked(words.If))
        {
            var kickedCondition = TriggeredLineFamily.Frame(printed)?.If as ConditionDef.SourceWasKicked;
            if (frame is not null) Assert.Equal(kickedCondition, frame.If);
            // The real card may still be refused by the player's offer. The fixture proves the
            // selected line independently of the other abilities on that card.
            var fixtureName = kickedCondition is { KickerIndex: not null } or { ExactCount: 2 }
                ? "Kicked Entry Fixture" : printed.Rest!;
            var fixture = words.Own is TapHostEffectGame
                ? CardDefinition.Enchantment(fixtureName, "{1}").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
                : CardDefinition.Creature(fixtureName, "{1}", 3, 8);
            if (kickedCondition is { KickerIndex: 0, KickerPrice: { } first })
                fixture.WithAbility(new KickerDef(first)).WithAbility(new KickerDef("{1}"));
            else if (kickedCondition is { KickerIndex: 1, KickerPrice: { } second })
                fixture.WithAbility(new KickerDef("{1}")).WithAbility(new KickerDef(second));
            else
            {
                fixture.WithAbility(new KickerDef("{1}"));
                if (kickedCondition is { ExactCount: 2 }) fixture.WithAbility(new KickerDef("{2}"));
            }
            if (frame is not null)
                fixture.WithAbility(fixtureName == printed.Rest ? frame
                    : frame with { If = kickedCondition! with { LinkedCardName = fixtureName } });
            var kicked = (Card)DefinitionBuild.Build(fixture.Build(), you);
            return TriggeredLineGames.Play(game, you, game.Bob, words, null, null, sourceLeaves,
                castEntry: () => KickedConditionGame.Enter(game, you, game.Place(you, kicked, ZoneType.Hand),
                    condition: kickedCondition));
        }

        if (words.Trigger == SelfCyclingInAGameTests.Head)
        {
            var fixture = CardDefinition.Creature("Fixture Cycler", "{1}", 2, 8)
                .WithAbility(new CyclingDef(new CostDef.Mana("{0}")));
            if (frame is not null) fixture.WithAbility(frame);
            var cycler = (Card)game.Place(you, DefinitionBuild.Build(fixture.Build(), you), ZoneType.Hand);
            return TriggeredLineGames.PlayCycling(game, you, game.Bob, words, cycler, sourceLeaves);
        }

        if (WhereXEffectGame.ReadsColors(words))
        {
            var converging = CardDefinition.Creature("Fixture Source", "{W}{U}{B}", 3, 8);
            if (frame is not null) converging.WithAbility(frame);
            var colored = (Card)DefinitionBuild.Build(converging.Build(), you);
            return TriggeredLineGames.Play(game, you, game.Bob, words, null, null, sourceLeaves,
                castEntry: () => WhereXEffectGame.Cast(game, you, colored));
        }

        if (words.If is { } condition && frame is not null) TriggeredIfWitness.Check(frame, condition);
        if (words.Own is ConditionalStepEffectGame && frame is not null) ConditionalStepEffectGame.CheckCondition(words, frame);
        var card = SourceCard(you, words, frame);
        return words.EntersItself || TriggeredLineGames.EntryOf(words.Trigger)?.Another == true
            ? TriggeredLineGames.Play(game, you, game.Bob, words, () => (Permanent)game.Enter(you, card), null,
                sourceLeaves, entryReplacedWithTapped: doubled && words.EntersUntapped)
            : TriggeredLineGames.Play(game, you, game.Bob, words, null, (Permanent)game.Place(you, card), sourceLeaves);
    }

    private sealed record ProductReading(TriggerEventGame Event, TriggerInstructionGame Instruction,
        string Head, string Words, bool Tapped, bool Limited, string? ControlCondition, string? DamageCondition,
        ConditionDef.SourceWasKicked? Kicked);

    internal static async Task<bool?> AskedAfterDamage(CardEntity card, string line)
    {
        if ((!line.Contains(" is dealt damage, you may ", StringComparison.Ordinal)
               && !line.Contains(" deals ", StringComparison.Ordinal))
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is null
            || new TriggeredLineFamily().Read(card, line) is not { } reading
            || ProductLine(reading) is not { Event: DamageReceivedSelfEventGame or WatchedCombatDamageEventGame
                or AttachedCombatDamageEventGame or AttachedDamageEventGame } product)
            return null;

        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        var lines = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card.Name);
        if (lines.FirstOrDefault(item => item.Reading == reading) is not { } selected) return null;
        TriggeredLineProofTests.IsolatePrintedTrigger(game, selected, lines);
        var source = CreatureAuraEnchantGame.PlaceSource(game, table, card.Name);
        await PlayProductLine(game, table.You, source, product);
        var script = game.Script(table.You);
        // CR 118.12: a price is offered as a payment, not as a plain yes or no.
        return script.YesNoAsked.Count > 0 || script.PaymentsAsked.Count > 0;
    }

    internal static async Task<bool?> AskedToSetBaseSize(CardEntity card, string line)
    {
        if (!line.Contains("you may have ", StringComparison.Ordinal)
            || !line.Contains("base power", StringComparison.Ordinal)) return null;
        var lines = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card.Name);
        var selected = lines.FirstOrDefault(item => ProductLine(item.Reading) is
            { Instruction: BecomeFormInstructionGame, Words: var words }
            && words.StartsWith("you may have ", StringComparison.Ordinal));
        if (selected is null) return null;

        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        TriggeredLineProofTests.IsolatePrintedTrigger(game, selected, lines);
        var source = CreatureAuraEnchantGame.PlaceSource(game, table, card.Name);
        await PlayProductLine(game, table.You, source, ProductLine(selected.Reading)!);
        return game.Script(table.You).YesNoAsked.Count > 0;
    }

    private const string CreatureDied = "a creature died this turn";
    private const string YourCreatureDied = "a creature died under your control this turn";

    internal static bool IsCountedSelfDeath(LineReading reading) =>
        ProductLine(reading) is { Event: SelfDeathEventGame, Instruction: CountedInstructionGame };

    internal static Task PlayCountedSelfDeath(TestGame game, LineReading printed, TriggeredAbilityDef? frame) =>
        PlayEvent(game, printed, frame);

    internal static Task PlayCountedSelfDeath(TestGame game, Table table, string card, LineReading reading) =>
        PlayProductLine(game, table.You, table.Put(card), ProductLine(reading)!);

    private static ProductReading? ProductLine(LineReading reading)
    {
        if (TriggeredLineFamily.Frame(reading) is not { } frame
            || frame is { When: TriggerDef.DungeonCompleted, FunctionsIn: ZoneType.Graveyard }
            || frame.Effect is EffectDef.ShareKeywords
            || TriggerProduct.EventOf(frame.When) is not { } on || TriggerProduct.InstructionFor(frame) is not { } then)
            return null;
        var line = TriggeredLineProof.Line(reading);
        var at = line.IndexOf(", ", StringComparison.Ordinal);
        var words = line[(at + 2)..];
        string? controlCondition = null;
        string? damageCondition = null;
        var kicked = frame.Effect is EffectDef.RestrictCombat { Requirement: not null }
            || frame.Effect.DescribeBorrowedTarget() is not null
            ? frame.If as ConditionDef.SourceWasKicked : null;
        if (words.StartsWith("if ", StringComparison.Ordinal) && words.IndexOf(", ", StringComparison.Ordinal) is > 3 and var comma)
        {
            var condition = words[3..comma];
            if (condition is YouControlConditionGame.NoUntappedLands or YouControlConditionGame.ExactlyOneCreature
                || frame is { Effect: EffectDef.SacrificeSource, If: ConditionDef.YouControl or ConditionDef.YouControlNone }
                || frame.When is TriggerDef.EachPlayerStep && condition == "you gained life this turn")
                controlCondition = condition;
            if (GainControlInstructionGame.Reads(words) && condition == "you control two or more Gates")
                damageCondition = condition;
            if (frame.When is TriggerDef.DamageDealtSelf && TriggeredIfWitness.Knows(condition))
                damageCondition = condition;
            if (condition == OpponentLostLifeConditionGame.Text && frame.When is TriggerDef.YourStep { Step: StepStateType.PostCombatMain }
                || condition == AttackedWithConditionGame.Attacked
                    && frame.When is (TriggerDef.EntersSelf
                        or TriggerDef.YourStep { Step: StepStateType.End or StepStateType.PostCombatMain }))
                damageCondition = condition;
            if (frame.If is ConditionDef.CountAtLeast { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourCreatureDeaths } }
                && frame.Effect is (EffectDef.KeywordAction { Action: KeywordActionKind.Tempt } or EffectDef.Draw))
                damageCondition = condition;
            if (condition == NoRingBearerConditionGame.Text && on is WatchedEntryRow)
                damageCondition = condition;
            if (condition == CompletedDungeonConditionGame.Words && frame.Effect is EffectDef.BecomeForm)
                damageCondition = condition;
            if (frame.When is TriggerDef.EachPlayerStep && TriggeredIfWitness.IsFact(condition))
                damageCondition = condition;
            if (kicked is not null || frame.If is ConditionDef.SourceSuspected or ConditionDef.NoRingBearer
                or ConditionDef.ChoseOtherRingBearer)
                words = words[(comma + 2)..];
            else if (controlCondition is not null || damageCondition is not null)
                words = words[(comma + 2)..];
        }
        const string died = "if " + CreatureDied + ", ";
        if (frame.When is TriggerDef.EachPlayerStep && words.StartsWith(died, StringComparison.Ordinal))
        {
            controlCondition = CreatureDied;
            words = words[died.Length..];
        }
        var returnToHand = frame is { Effect: EffectDef.ReturnSelfToOwnersHand, When:
            TriggerDef.EachPlayerStep { Wording: not TriggerDef.StepWording.EachPlayers } or TriggerDef.SpellCast { SaysWhen: true } };
        var instruction = words.TrimEnd('.');
        if (!KeywordActionGame.Designation(instruction) && !JoinedInstructionGame.Designation(instruction)
            && !GainControlInstructionGame.Reads(instruction)
            && FixedKeywordWords.Read(instruction)?.Game is not RingKeywordGame
            && frame.When is not TriggerDef.RingTempts
            && !(on is SelfDeathRow && then is CountedAmountRow && CountedInstructionGame.ReadsSourcePower(instruction))
            && instruction != UpToGoadInstructionGame.PlayerGroup && controlCondition is null && damageCondition is null && !returnToHand
            && frame.When is not TriggerDef.EachPlayerStep { Wording: not TriggerDef.StepWording.EachPlayers }
            && frame.When is not (TriggerDef.YouDiscardCard or TriggerDef.YourStep { Step: StepStateType.PostCombatMain }
                or TriggerDef.LeavesSelf or TriggerDef.BecomesTarget or TriggerDef.PlayerDiscards { AcrossPlayers: true }
                or TriggerDef.ObjectLeaves { GraveyardOf: not null }
                or TriggerDef.DamageReceivedSelf or TriggerDef.WatchedDamage or TriggerDef.AttacksOrBlocksSelf or TriggerDef.EachUpkeep
                or TriggerDef.CastOrAttacksSelf or TriggerDef.ActionCompleted or TriggerDef.DungeonCompleted or TriggerDef.BecomesTapped { Untapped: true }
                or TriggerDef.LandPlayed)
            // CR 603.5, 118.12: the optional rummage and token, and the exile that pays for what follows.
            && frame.Effect is not (EffectDef.OptionalDiscardDraw or EffectDef.IfYouDo
                or EffectDef.RestrictCombat { Requirement: not null })
            && !(frame.Optional && frame.Effect is EffectDef.CreateCreatureTokens)
            && !(frame.Effect.EventAmountNeeds != TriggerOffer.None
                && (frame.When is TriggerDef.DamageDealtSelf or TriggerDef.CombatDamageSelf or TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer
                    || frame.When is TriggerDef.LifeGain && frame.Effect is EffectDef.LoseLife))
            && on is not (WatchedCombatDamageRow or GroupCombatDamageRow or AttachedCombatDamageRow or AttachedDamageRow)
            && frame.Effect is not (EffectDef.ChooseFromRevealedHand or EffectDef.BecomeForm or EffectDef.DealDamageTogether
                or EffectDef.SacrificeSource or EffectDef.PlayersDraw { Who: Drawers.YouAnd } or EffectDef.DoubleSourcePower
                or EffectDef.SwitchPowerAndToughness or EffectDef.MayPay { Price: CostDef.ReturnPermanents }
                or EffectDef.ReturnChosenToOwnersHand { Who: Drawers.TriggeringPlayer })
            && frame.Effect is not EffectDef.Instructions { Steps: [EffectDef.Untap, EffectDef.BecomeForm] }
            && frame.Effect is not EffectDef.InsteadIf { Usually: EffectDef.BecomeForm, Instead: EffectDef.BecomeForm }
            && !(frame.When is TriggerDef.AttacksSelf or TriggerDef.CombatDamageSelf && frame.Effect is EffectDef.ExileTopForPlay)
            && !(frame.When is TriggerDef.CombatDamageSelf && words.TrimEnd('.') == DestroyTargetInstructionGame.DamagedPlayersArtifact)
            && frame is not { When: TriggerDef.YourCreatureSubtypeHitsAPlayer,
                Effect: EffectDef.RevealTopAndPlace { Then: not null } }
            && words.TrimEnd('.') != JoinedInstructionGame.InitiativeAndTreasure
            && (frame.Effect switch
            {
                EffectDef.DealDamage damage => ObjectAmountWords.Print(damage.Amount),
                EffectDef.WhereX bound => ObjectAmountWords.Print(bound.Amount),
                _ => null,
            }) is null)
            return null;
        var head = frame.When switch
        {
            TriggerDef.DamageReceivedSelf or TriggerDef.DamageDealtSelf or TriggerDef.CombatDamageSelf =>
                "Whenever this creature " + frame.When.Words,
            TriggerDef.AttacksOrBlocksSelf { SaysWhen: false } => "Whenever this creature attacks or blocks",
            TriggerDef.AttacksSelf when reading.Self == "this land" => line[..at].Replace("~", "this land", StringComparison.Ordinal),
            TriggerDef.EntersSelf when reading.Self == "this Aura" => line[..at].Replace("~", "this Aura", StringComparison.Ordinal),
            _ => line[..at].Replace("~", "this creature", StringComparison.Ordinal),
        };
        if (frame.Word is { } word && head.StartsWith(word + " — ", StringComparison.Ordinal))
            head = head[(word.Length + " — ".Length)..];
        if (frame.When is TriggerDef.DamageReceivedSelf or TriggerDef.DamageDealtSelf or TriggerDef.CombatDamageSelf
            or TriggerDef.AttacksOrBlocksSelf or TriggerDef.EachUpkeep)
        {
            if (frame.If is not null && controlCondition is null && damageCondition is null) return null;
            words = words.Replace("~", "this creature", StringComparison.Ordinal);
        }
        if (frame.Effect is EffectDef.SwitchPowerAndToughness
                or EffectDef.MayPay { Price: CostDef.ReturnPermanents, Then: EffectDef.RestrictCombat }
            || frame.When is TriggerDef.ActionCompleted
            || frame.When is TriggerDef.BecomesTarget && words.StartsWith("~ deals ", StringComparison.Ordinal))
            words = words.Replace("~", "this creature", StringComparison.Ordinal);
        if (frame.If is ConditionDef.SourceInZone { Zone: ZoneType.Graveyard })
        {
            const string condition = "if " + OwnerGraveyardDepartureEventGame.Condition;
            head += ", " + condition;
            words = words[(condition.Length + 2)..];
        }
        var @event = TriggerEventGame.All.Single(game => game.Id == on.Id);
        if (!@event.PlaysPrintedHead(head) && !@event.HostedHeads.Contains(head, StringComparer.Ordinal))
            return null;
        if (frame.OnceEachTurn && words.EndsWith(GraveyardReturnTriggerInAGameTests.Once, StringComparison.Ordinal))
            words = words[..^GraveyardReturnTriggerInAGameTests.Once.Length];
        words = words.TrimEnd('.');
        var tapped = words.StartsWith("if ~ is tapped, ", StringComparison.Ordinal);
        if (tapped) words = words["if ~ is tapped, ".Length..];
        return new ProductReading(@event, TriggerInstructionGame.All.Single(game => game.Id == then.Id),
            head, words, tapped, frame.OnceEachTurn, controlCondition, damageCondition, kicked);
    }

    private static async Task PlayProductLine(TestGame game, Player you, Permanent source, ProductReading reading,
        bool sourceLeaves = false, Func<Permanent>? enter = null, Player? caster = null)
    {
        var (on, then, head, words, tapped, limited, controlCondition, damageCondition, kicked) = reading;
        if (damageCondition is not null and not (OpponentLostLifeConditionGame.Text or AttackedWithConditionGame.Attacked
            or YourCreatureDied or NoRingBearerConditionGame.Text))
            TriggeredIfWitness.Arrange(game, you, new TriggeredWords(head, "~", 0, 0, [], null, 0, []) { If = damageCondition }, source);
        if (on is EachPlayerStepEventGame)
            game.SetTurn(game.Players.Last(player => player != you));
        if (controlCondition is not null)
        {
            var condition = new YouControlConditionGame();
            // The attack's game starts before untap, so set its board condition on the way to the attack.
            if (on is EachPlayerStepEventGame && controlCondition == "you gained life this turn")
            {
                using (game.Game.EnterScope()) you.GainLife(1);
            }
            // CR 603.4, 700.4: a death in the turn whose end step is about to begin, whoever controlled the creature.
            else if (on is EachPlayerStepEventGame && controlCondition == CreatureDied)
                game.Leave(game.Place(you, "Memnite"), ZoneType.Graveyard);
            else if (on is SelfAttackEventGame)
                game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
                {
                    condition.Set(game, you, controlCondition, met: true);
                    return PriorityAction.Pass;
                });
            else if (then is not SacrificeSourceInstructionGame)
                condition.Set(game, you, controlCondition, met: true);
            else if (controlCondition == "you control another nonland permanent")
            {
                var hasOther = you.Zones.Battlefield.CardsView.OfType<Permanent>().Any(permanent =>
                    permanent != source && permanent.IsPresentOnBattlefield && !permanent.HasType(CardType.Land));
                if (!hasOther && source.Name == "Fixture Source"
                    && source.Abilities.OfType<TriggeredAbility>().SingleOrDefault()?.Definition?.If is { } printed)
                    Assert.False(printed.Holds(source, you));
                game.Place(you, "Sol Ring");
            }
        }
        if (on is WatchedEntryEventGame) WatchedEntryEventGame.CheckOwnEntry(game, you, source, head);
        var sourceBody = words.Contains("damage equal to its power", StringComparison.Ordinal) && on is (SelfDeathEventGame or SelfEntryEventGame)
            || CountedBoostWords.Of(words) is { IsObjectAmount: true, Noun: var noun }
                && (noun.EndsWith("'s power", StringComparison.Ordinal) && noun != "that creature's power"
                    || noun.EndsWith("'s toughness", StringComparison.Ordinal));
        if (sourceBody && source.IsPresentOnBattlefield) ObjectAmountWitness.SeparateBody(game, source);
        if (tapped) source.Tap();
        if (words.StartsWith(TriggerProductGame.May, StringComparison.Ordinal))
            for (var pick = 0; pick < (on is WatchedCombatDamageEventGame
                || on is WatchedEntryEventGame && then is (BecomeFormInstructionGame or GainControlInstructionGame)
                || on is (WatchedEntryEventGame or YourCastEventGame) && then is SwitchPowerAndToughnessInstructionGame ? 2 : 1); pick++)
                game.Script(you).QueueYesNo(true);
        then.ArrangeFor(on, game, you, source, head, words);
        Action<int> Watch() => Observe(allowDeparture: true);
        Action<int> Observe(bool allowDeparture)
        {
            var leaves = sourceLeaves && allowDeparture;
            // CR 608.2h: when the Aura leaves, the firing still knows its last host.
            var lastHost = leaves && (words == "suspect enchanted creature"
                || then is DeclarationRequirementInstructionGame && on is AttachedAttackEventGame
                || then is BecomeFormInstructionGame
                    && words.Contains("equal to this creature's power and toughness", StringComparison.Ordinal))
                ? then.WatchFor(on, game, you, source, head, words) : null;
            var losesGraveyardCondition = leaves && on.SourceStartsIn == ZoneType.Graveyard;
            if (losesGraveyardCondition)
                game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Exile);
            else if (leaves && !tapped && on is not (WatchedEntryEventGame or WatchedDepartureEventGame)
                && source.IsPresentOnBattlefield)
                game.Leave(source, ZoneType.Exile);
            var check = lastHost ?? then.WatchFor(on, game, you, source, head, words);
            return losesGraveyardCondition || leaves && !tapped && then is SourcePumpInstructionGame
                ? _ => check(0) : check;
        }

        if (on is SelfDeathEventGame && !source.IsToken
            && words.Contains("damage equal to its power", StringComparison.Ordinal))
        {
            var start = game.Services.Triggers.PendingCount;
            game.Leave(source, ZoneType.Exile);
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(start), firing => firing.Source == source);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
            if (!ReferenceEquals(source.Controller, you)) source.ChangeController(you);
            if (sourceBody) ObjectAmountWitness.SeparateBody(game, source);
        }
        if (kicked is not null)
        {
            var castBy = caster ?? you;
            source = await KickedConditionGame.Enter(game, castBy, source, castBy == you ? null : you, kicked);
            var check = Watch();
            await game.ResolveAsync();
            check(1);
        }
        else if (then is TimedTopPlayInstructionGame && on is SelfCombatDamageEventGame)
            await TimedTopPlayInstructionGame.AfterCombatHits(game, you, source, () => Observe(allowDeparture: false), sourceLeaves);
        else if (damageCondition == AttackedWithConditionGame.Attacked && on is SelfEntryEventGame)
            await new AttackedWithConditionGame().PlayAfterAttack(game, you, StepStateType.PostCombatMain, Watch, () =>
            {
                if (enter is null) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
                else source = enter();
            });
        else if (damageCondition == AttackedWithConditionGame.Attacked)
            await new AttackedWithConditionGame().PlayAfterAttack(game, you,
                head.EndsWith("second main phase", StringComparison.Ordinal) ? StepStateType.PostCombatMain : StepStateType.End, Watch);
        else if (damageCondition == YourCreatureDied)
            await YourStepEventGame.AtStep(game, you, StepStateType.End, Watch,
                () => game.Leave(game.Place(you, "Memnite"), ZoneType.Graveyard));
        else if (damageCondition == OpponentLostLifeConditionGame.Text)
            await YourStepEventGame.AtStep(game, you, StepStateType.PostCombatMain, Watch,
                () => new OpponentLostLifeConditionGame().Set(game, you, damageCondition, met: true));
        else if (on is PlayerDiscardsEventGame && limited)
            await PlayerDiscardsEventGame.Play(game, you, source, head, Watch, limited: true);
        else if (on is WatchedEntryEventGame conditionalEntry && damageCondition == NoRingBearerConditionGame.Text)
        {
            // CR 603.4: both lands enter together. The first trigger names this creature, so the second fails its recheck.
            game.Place(you, "Memnite");
            await conditionalEntry.Cause(game, you, source, head, Watch,
                beforeResolution: sourceLeaves ? () => game.Leave(source, ZoneType.Exile) : null, expected: 1);
        }
        else if (sourceLeaves && on is WatchedEntryEventGame entry)
            await entry.Cause(game, you, source, head, Watch, beforeResolution: () => game.Leave(source, ZoneType.Exile));
        else if (on is WatchedDepartureEventGame departure)
            await departure.Cause(game, you, source, head, Watch,
                beforeResolution: sourceLeaves ? () => game.Leave(source, ZoneType.Exile) : null, checkOwnDeath: !sourceLeaves);
        else if (enter is null)
            await on.Cause(game, you, source, head, Watch);
        else
        {
            if (on is ControlStateEventGame && head is ControlStateEventGame.Dwarf or ControlStateEventGame.SmallCreature)
                ControlStateEventGame.MatchingCreature(game, you, head);
            source = enter();
            if (sourceBody) ObjectAmountWitness.SeparateBody(game, source);
            var check = Watch();
            await game.ResolveAsync();
            check(1);
        }
        await then.Finish(game, you);
        if (on is SelfBecomesTargetEventGame becomes && SelfBecomesTargetEventGame.IsWatched(head) && !sourceLeaves)
            await becomes.Probe(game, you, source, head, words, limited);
    }

    private static LineReading[] PoolReadings()
    {
        var proof = new TriggeredLineProof();
        var readings = proof.PoolReadings.Where(reading => proof.PartitionOf(reading) == Partition).ToArray();
        readings.Should().NotBeEmpty();
        return readings;
    }

    /// <summary>A card of the test's own carrying the reading: it has the types the words name, so that "a" would catch it.</summary>
    private static Permanent Source(TestGame game, Player owner, TriggeredWords words, TriggeredAbilityDef? frame) =>
        (Permanent)game.Place(owner, SourceCard(owner, words, frame));

    private static Card SourceCard(Player owner, TriggeredWords words, TriggeredAbilityDef? frame)
    {
        // CR 301.5, 303.4m: an attachment names its host by either word.
        var definition = words.EntersUntapped ? CardDefinition.Land("Fixture Source")
            : words.Own is DoubleCountersEffectGame && words.Subject == "enchanted creature"
            ? CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : words.Own is DoubleCountersEffectGame && words.Subject == "equipped creature"
            ? CardDefinition.Artifact("Fixture Source", "").WithSubtype(CardSubtype.Equipment)
            : words.Trigger.StartsWith("When enchanted artifact ", StringComparison.Ordinal)
            ? CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Artifact))
            : TriggeredLineGames.NamesAHost(words.Trigger)
            || words.Trigger is AttachedAttackEventGame.Equipped or AttachedAttackEventGame.Enchanted
            || TriggeredLineGames.IsAttachedDamage(words.Trigger)
            ? CardDefinition.Artifact("Fixture Source", "").WithSubtypes(CardSubtype.Equipment)
            // CR 303.4c: words that tap an enchanted permanent are an Aura's.
            : words.Own is TapHostEffectGame && words.Subject != "~"
            ? CardDefinition.Enchantment("Fixture Source", "").WithSubtypes(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : (PrintedBaseSize.Of(words.Trigger) ?? PrintedBaseSize.Of(words.Subject)) is { } size
            ? CardDefinition.Creature("Fixture Source", "", size.Power, size.Toughness)
            // "power 2 or less" and "power 5 or greater" are ones the source meets, so that "another" has it to leave out.
            : EventCounterGames.SourceDefinition(words,
                // Match the source colour so "another" has a qualified object to leave out.
                words.Trigger.Contains("another white ", StringComparison.Ordinal) ? "{W}"
                : words.Trigger.Contains("another blue ", StringComparison.Ordinal) ? "{U}"
                : words.Trigger.Contains("another black ", StringComparison.Ordinal) ? "{B}"
                : words is { WhileSource: true, Own: GroupRemovalEffectGame } ? "{6}" : "",
                Regex.Match(words.Trigger, @"with power (\d+) or (?:less|greater)") is { Success: true } most
                    ? int.Parse(most.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
                    // The board includes a 9-power Yargle. The source must be bigger to distinguish "other."
                    : words.Boost?.CountsGreatestPower == true ? 10 : 3);
        var subtypeWords = Regex.Matches(words.Trigger, @"(?<!non-)\b[A-Z]\w+\b").Select(match => match.Value);
        if (words.TapsToPay is { } tap)
            subtypeWords = subtypeWords.Concat(TapNouns.Number(tap.Noun, plural: false).Split(' '));
        var subtypes = subtypeWords
            .Select(word => Enum.TryParse<CardSubtype>(word, out var type) ? type : (CardSubtype?)null)
            .OfType<CardSubtype>().ToArray();
        if (words.Own is KinshipEffectGame)
            definition.WithSubtype(CardSubtype.Elf);
        else if (subtypes.Length > 0)
            definition.WithSubtypes(subtypes);
        // Give the source the counted subtype so "other" excludes a permanent the inclusive count would see.
        if (words.Boost?.CreatureSubtype is { } countedSubtype && !subtypes.Contains(countedSubtype))
            definition.WithSubtype(countedSubtype);
        // The source has what the noun says beside a creature, so "another" has something to leave out.
        if (words.Trigger.Contains("legendary", StringComparison.Ordinal)
            || words.Subject.Contains("other target legendary creature", StringComparison.Ordinal))
            definition.WithSupertype(CardSupertype.Legendary);
        if (words.Trigger.Contains(" snow ", StringComparison.Ordinal)) definition.WithSupertype(CardSupertype.Snow);
        if (words.Trigger.Contains(" with flying", StringComparison.Ordinal)) definition.WithKeyword("Flying");
        if (words.Trigger.Contains(" artifact", StringComparison.Ordinal)) definition.WithType(CardType.Artifact);
        if (words.Subject.Contains("other target enchantment", StringComparison.Ordinal)) definition.WithType(CardType.Enchantment);
        if (frame is not null) definition.WithAbility(frame);
        return (Card)DefinitionBuild.Build(definition.Build(), owner);
    }

    private sealed class WatchedEventGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            if (printed.Parameters.Contains(" attach ", StringComparison.Ordinal)
                && AttachSourceInstructionGame.MoveOf(TriggeredLineFamily.Frame(printed)) is not null
                || ProductLine(printed) is not null || !IsDeparture(printed))
                return PlayEvent(game, printed, frame);
            var words = TriggeredWords.Of(TriggeredLineProof.Line(printed));
            var source = Source(game, game.Alice, words, frame);
            return TriggeredLineGames.PlayDeaths(game, game.Alice, words, source);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var proof = new TriggeredLineProof();
            var lines = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card)
                .Where(found => proof.PartitionOf(found.Reading) == Partition).ToArray();
            // Each death line of the card is played on a game of its own, with every other triggered ability silenced.
            return PlayLines(game, table, card, lines);
        }

        private static async Task PlayLines(TestGame first, Table table, string card, IReadOnlyList<FoundLine> lines)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                using var next = i == 0 ? null : Table.New(table.Variant, ScenarioKit.Library);
                var game = next ?? first;
                var at = next is null ? table : Table.Of(next);
                if (TriggeredLineFamily.Frame(lines[i].Reading) is
                    { Effect: EffectDef.FlipCoins, When: TriggerDef.HitsCreatureSelf or TriggerDef.SpellCast } coin)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    var flipper = at.Put(card);
                    if (coin.When is TriggerDef.SpellCast)
                        await CoinFlipsInAGameTests.CounterOnLose(game, flipper, CoinFace.Heads, sourceLeaves: false);
                    else
                        await CoinFlipsInAGameTests.AttackIntoBlockerAndFlip(game, flipper, "Grizzly Bears",
                            CoinFace.Heads, sourceLeaves: false);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { Effect: EffectDef.FlipCoins } loss
                    && (loss.When is TriggerDef.DamageReceivedSelf && CoinFlipEffectGame.SacrificesOnLoss(loss)
                        || CoinFlipEffectGame.DeathDamage(loss) is not null))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    var flipper = at.Put(card);
                    if (CoinFlipEffectGame.DeathDamage(loss) is { } amount)
                        await CoinFlipEffectGame.PlayDeath(game, flipper, amount);
                    else
                        await CoinFlipEffectGame.PlaySacrificeOnDamage(game, flipper);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { } watched && WatchedConditionLineGame.Plays(watched))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    var conditioned = AuraEnchant.Clause(EmbeddedCardRepository.Shared.GetByName(card)?.OracleText) == "creature"
                        ? AttachedCombatRestrictionInAGameTests.PlaceAura(game, at, card, TriggerEventGame.Creature(game, at.Foe), textRoute: false)
                        : at.Put(card);
                    await WatchedConditionLineGame.Play(game, conditioned, watched);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { } growth && EntrantGrowthLineGame.Plays(growth))
                {
                    await EntrantGrowthLineGame.Play(game, at.You, at.Put(card), growth);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading)?.Effect is EffectDef.CounterThenCast)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await new CounterThenCastInstructionGame().Play(game, at.You, at.Foe,
                        (Card)game.Place(at.You, card, ZoneType.Hand),
                        steal: at.Variant == Variant.ControlChange, copy: at.Variant == Variant.Copy);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { } attachment
                    && AttachSourceInstructionGame.MoveOf(attachment) is not null)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await AttachSourceInstructionGame.PlayCard(game, at, card, lines[i].Reading, attachment);
                    continue;
                }
                if (EquipmentTokenInstructionGame.Plays(TriggeredLineFamily.Frame(lines[i].Reading)))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await EquipmentTokenInstructionGame.PlayCard(game, at, card, lines[i].Reading);
                    continue;
                }
                if (JoinedBoardTrigger.Read(TriggeredLineProof.Line(lines[i].Reading)) is { } joined)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await joined.Play(game, at.You, () => at.Put(card), () => TriggeredLineProofTests.Entry(game, at, card));
                    continue;
                }
                var line = TriggeredLineProof.Line(lines[i].Reading);
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { } declared && DeclaredAttackReadingGame.Plays(declared))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    game.Services.Triggers.AddAbilitySuppression(card, ability => ability is TriggeredAbility
                        { Source: ICard { Name: var name }, KeywordName: "Exalted" } && name == card);
                    await DeclaredAttackReadingGame.Play(game, declared, line, at.Put(card));
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading)?.When is TriggerDef.BlockChange)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await BlockChangePrintedGame.PlayCard(game, at, card, line);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { When: TriggerDef.WatchedDamage } damage)
                {
                    await WatchedDamagePrintedGames.PlayDeclared(game, card, damage, line);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { } departure && DepartureConditionCardGame.Plays(departure))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i], lines);
                    await DepartureConditionCardGame.PlayCard(game, at, card, departure);
                    continue;
                }
                if (WatchedAttachmentPrintedGame.Knows(line))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await WatchedAttachmentPrintedGame.PlayCard(game, at, card, line);
                    continue;
                }
                if (WatchedTapPrintedGame.Knows(line))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await WatchedTapPrintedGame.PlayCard(game, at, card, line);
                    continue;
                }
                if (WantedWatchedAttack(lines[i].Reading, line))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await WatchedAttackPrintedGame.Play(game, at.Put(card), line);
                    continue;
                }
                if (EmbeddedCardRepository.Shared.GetByName(card) is { } tokenCard
                    && TriggeredLineFamily.FrameOn(tokenCard, lines[i].Reading) is { } tokenFrame
                    && BoundTokenTriggerCardGame.Plan(game, at, tokenCard, tokenFrame) is { } tokenGame)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await tokenGame();
                    continue;
                }
                if (ProductLine(lines[i].Reading) is { } product)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    if (product.Kicked is not null)
                    {
                        // CR 707.10, 608.3f: a resolving copy of a kicked spell is kicked, too.
                        var caster = at.Variant == Variant.Copy ? at.Foe : at.You;
                        var spell = (Permanent)game.Place(caster, card, ZoneType.Hand);
                        await PlayProductLine(game, at.You, spell, product, caster: caster);
                    }
                    else if (product.Event is SelfCastOrAttackEventGame or SelfCastEventGame)
                    {
                        var spell = (Permanent)game.Place(at.Owner, card, ZoneType.Hand);
                        await PlayProductLine(game, at.You, spell, product);
                    }
                    else if (product.Event.StartsIn(0) == ZoneType.Hand)
                    {
                        var entering = (Permanent)game.Game.CreateCard(at.Owner, card);
                        await PlayProductLine(game, at.You, entering, product, enter: () => TriggeredLineProofTests.Entry(game, at, card));
                    }
                    else if (product.Event.SourceStartsIn == ZoneType.Graveyard)
                        await PlayProductLine(game, at.Owner, (Permanent)game.Place(at.Owner, card, ZoneType.Graveyard), product);
                    else if (product.Event is SelfLeavesEventGame
                        && AuraEnchant.Clause(EmbeddedCardRepository.Shared.GetByName(card)?.OracleText)
                            is "creature" or "artifact or creature" or "permanent")
                    {
                        var host = (Permanent)game.Place(at.Foe, "Grizzly Bears");
                        var aura = AttachedCombatRestrictionInAGameTests.PlaceAura(game, at, card, host, textRoute: false);
                        await PlayProductLine(game, at.You, aura, product);
                    }
                    else if (product.Head == WatchedCombatDamageEventGame.EnchantedPlayer)
                    {
                        var player = InstructionGame.Opponent(game, at.You);
                        game.Script(at.Owner).QueueChoice(_ => [player]);
                        var aura = (Permanent)await game.EnterAsync(at.Owner, card);
                        Assert.Same(player, aura.Enchanted);
                        if (at.Owner != at.You) aura.ChangeController(at.You);
                        await PlayProductLine(game, at.You, aura, product);
                    }
                    else if (EmbeddedCardRepository.Shared.GetByName(card)?.TypeLine?.Contains("Aura", StringComparison.Ordinal) == true)
                    {
                        var bearer = TriggerEventGame.Creature(game, at.You);
                        var aura = AttachedCombatRestrictionInAGameTests.PlaceAura(game, at, card, bearer, textRoute: false);
                        await PlayProductLine(game, at.You, aura, product);
                    }
                    else
                        await PlayProductLine(game, at.You, at.Put(card), product);
                    continue;
                }
                if (DungeonRulesInAGameTests.IsGraveyardCompletion(line))
                {
                    await DungeonRulesInAGameTests.PlayGraveyardReturn(game, at.Owner, card, accepts: true);
                    continue;
                }
                if (IsReturningAura(lines[i].Reading))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    var printed = EmbeddedCardRepository.Shared.GetByName(card)!;
                    // An Aura for one basic land type gets such a land as its host (CR 702.5a), every other one the staged creature.
                    var aura = AuraEnchant.Clause(printed.OracleText) is ("Plains" or "Island" or "Swamp" or "Mountain" or "Forest") and var land
                        ? AttachedCombatRestrictionInAGameTests.PlaceAura(game, at, card, (Permanent)game.Place(at.You, land), textRoute: false)
                        : WatchedDamagePrintedGames.StageAura(game, at, printed);
                    await GraveyardReturnTriggerInAGameTests.PlayAura(game, at.You, Assert.IsAssignableFrom<Permanent>(aura.AttachedTo), aura);
                    continue;
                }
                if (line.Contains(GraveyardReturnTriggerInAGameTests.BatchedReturn, StringComparison.Ordinal))
                {
                    await GraveyardReturnTriggerInAGameTests.PlayReturnDraw(game, at.You, at.Put(card),
                        limited: line.EndsWith(GraveyardReturnTriggerInAGameTests.Once, StringComparison.Ordinal), sourceLeaves: false);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading) is { When: TriggerDef.SelfCast } ownCast)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    if (line.StartsWith(SelfCastHead, StringComparison.Ordinal)
                        && QuotedTokenEvidence.Read(line[SelfCastHead.Length..]) is { } evidence)
                    {
                        await QuotedCreatureTokenEffectGame.PlayOwnCast(game, at.You,
                            (Card)game.Place(at.Owner, card, ZoneType.Hand), evidence,
                            sourceLeaves: false, doubled: false, copyTrigger: at.Variant == Variant.Copy);
                        continue;
                    }
                    var search = ownCast.Effect is EffectDef.SearchForLands ? line[SelfCastHead.Length..] : null;
                    await SelfCastEventGame.PlayCard(game, at, card, search, SelfCastEventGame.Own(line, ownCast.Effect));
                    continue;
                }
                if (DiscoverEffectGame.CastEntryAmount(line) is { } discover)
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    await DiscoverEffectGame.PlayCastEntry(game, at.You, discover,
                        (Card)game.Game.CreateCard(at.You, card), copy: at.Variant == Variant.Copy,
                        changeControl: at.Variant == Variant.ControlChange);
                    continue;
                }
                if (TriggeredLineFamily.Frame(lines[i].Reading)?.Effect is EffectDef.AttackedPlayerRewards reward)
                {
                    game.Script(at.You).QueueChoice(_ => [at.You]);
                    await AttackedPlayerRewardsInAGameTests.PlayReading(game, at.You, at.Foe, at.Put(card), reward);
                    continue;
                }
                if (LinkedCastInAGameTests.ReadsBargainEntry(TriggeredLineFamily.Frame(lines[i].Reading)))
                {
                    await LinkedCastInAGameTests.PlayEntry(card, at.Variant, game.Players.Count);
                    continue;
                }
                var words = TriggeredWords.Of(line);
                if (words.Trigger == SelfCyclingInAGameTests.Head)
                {
                    var cycler = game.Place(at.You, card, ZoneType.Hand);
                    // CR 702.29a, 707.10: the owner cycles from hand. A copy is made on the stack.
                    await TriggeredLineGames.PlayCycling(game, at.You, at.Foe, words, cycler,
                        copyTrigger: at.Variant == Variant.Copy);
                    continue;
                }
                // CR 303.4f: a copied Aura needs a legal host before Put can create it.
                var enchant = AuraEnchant.Clause(EmbeddedCardRepository.Shared.GetByName(card)?.OracleText);
                if (TriggeredLineGames.NamesAHost(words.Trigger)
                    || words.Trigger is AttachedAttackEventGame.Enchanted or AttachedCombatDamageEventGame.Enchanted
                        or AttachedDamageEventGame.Enchanted or AttachedDamageEventGame.AnOpponent
                    || at.Variant == Variant.Copy && !words.EntersItself
                    && enchant is "creature" or "artifact or creature")
                    game.Place(at.You, "Grizzly Bears");
                if (at.Variant == Variant.Copy && !words.EntersItself
                    && enchant == "artifact")
                    game.Place(at.You, "Prophetic Prism");
                if (!IsDeparture(lines[i].Reading))
                {
                    TriggeredLineProofTests.IsolatePrintedTrigger(game, lines[i],
                        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card));
                    if (TriggeredIfWitness.IsKicked(words.If))
                    {
                        // A token from a resolving spell copy can be kicked (CR 707.10, 608.3f).
                        var copied = at.Variant == Variant.Copy;
                        var caster = copied ? at.Foe : at.You;
                        await TriggeredLineGames.Play(game, at.You, at.Foe, words, null, null,
                            castEntry: () => KickedConditionGame.Enter(game, caster,
                                (Card)game.Place(caster, card, ZoneType.Hand), copied ? at.You : null,
                                TriggeredLineFamily.Frame(lines[i].Reading)?.If as ConditionDef.SourceWasKicked));
                    }
                    else if (WhereXEffectGame.ReadsColors(words) && at.Variant != Variant.Copy)
                    {
                        var cast = (Card)game.Game.CreateCard(at.You, card);
                        await TriggeredLineGames.Play(game, at.You, at.Foe, words, null, null,
                            castEntry: () => WhereXEffectGame.Cast(game, at.You, cast));
                    }
                    else if ((words.VariableTokenBatch is { Amount: null } || words.Together?.Creation.ReadsAnnouncedX == true)
                        && at.Variant != Variant.Copy)
                    {
                        const int x = VariableTokenBatchEffectGame.FixtureX;
                        var caster = at.You;
                        var cast = (Card)game.Game.CreateCard(caster, card);
                        await TriggeredLineGames.Play(game, caster, at.Foe, words with { EntryTokenX = x }, null, null,
                            castEntry: () => VariableTokenBatchEffectGame.CastSource(game, caster, cast, x));
                    }
                    else
                    {
                        if (WhereXEffectGame.ReadsColors(words)) WhereXEffectGame.Uncast(game);
                        var triggerSource = words.EntersItself ? null
                            : enchant == "creature an opponent controls" ? TriggeredLineProofTests.Entry(game, at, card)
                            : at.Put(card);
                        await TriggeredLineGames.Play(game, at.You, at.Foe, words,
                            words.EntersItself ? () => TriggeredLineProofTests.Entry(game, at, card) : null, triggerSource);
                        if (at.Variant == Variant.Plain && words is { Returns: true, Subject: "land you control",
                            Trigger: "At the beginning of your end step" })
                            await EndStepWithoutALand(card);
                    }
                    continue;
                }
                var source = at.Put(card);
                var frame = TriggeredLineFamily.Frame(lines[i].Reading)!;
                game.Services.Triggers.AddAbilitySuppression(lines[i], ability => ability is TriggeredAbility { Source: var by }
                    && ReferenceEquals(by, source) && !(ability is TriggeredAbility
                        { Program: TriggerProgram.FrameProgram program } && program.Frame == frame));
                await TriggeredLineGames.PlayDeaths(game, at.You, words, source);
            }
        }

        private static async Task EndStepWithoutALand(string card)
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var you = game.Alice;
            var source = Table.Of(game).Put(card);
            var opponentLands = game.Players.Where(seat => seat != you).Select(seat => game.Place(seat, "Forest")).ToArray();
            var handCounts = game.Players.Select(seat => seat.Zones.Hand.CardsView.Count).ToArray();

            // CR 609.3: the end-step trigger resolves even if its controller has no land to return.
            await game.BeginStepAsync(StepStateType.End);
            await game.ResolveAsync();

            Assert.True(source.IsPresentOnBattlefield);
            Assert.All(opponentLands, land => Assert.Equal(ZoneType.Battlefield, land.Zone));
            Assert.Equal(handCounts, game.Players.Select(seat => seat.Zones.Hand.CardsView.Count));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            string[] changed =
            [
                Regex.Replace(line, "you control", "an opponent controls"),
                Regex.Replace(line, "an opponent controls", "you control"),
                // CR 702.29c: a source on the battlefield is never the card cycled, so "another" changes nothing there.
                line.Contains("you cycle another card", StringComparison.Ordinal) ? line
                    : line.Replace("tap another untapped ", "tap an untapped ", StringComparison.Ordinal)
                        .Replace("another ", "a ", StringComparison.Ordinal),
                line.Replace("other ", "", StringComparison.Ordinal),
                line.Replace("may have other attacking creatures get", "may have other creatures you control get", StringComparison.Ordinal),
                Regex.Replace(line, @"tap X untapped [^.]+ you control", "tap X untapped creatures you control"),
                line.Replace("gets +X/+0", "gets +1/+0", StringComparison.Ordinal),
                line.Replace("deals X damage to the player or planeswalker it's attacking", "deals X damage to defending player", StringComparison.Ordinal),
                line.Replace(" dies,", " leaves the battlefield,", StringComparison.Ordinal),
                line.Replace(" leaves the battlefield,", " dies,", StringComparison.Ordinal),
                line.Replace(" is put into a graveyard from the battlefield,", " leaves the battlefield,", StringComparison.Ordinal),
                line.Replace("nontoken ", "", StringComparison.Ordinal),
                line.Replace("creature token", "nontoken creature", StringComparison.Ordinal),
                line.Replace("one or more tokens you control enter", "a token you control enters", StringComparison.Ordinal),
                line.Replace("one or more tokens you control enter", "one or more creature tokens you control enter", StringComparison.Ordinal),
                line.Contains("damage equal to ", StringComparison.Ordinal)
                    ? line.Replace("to up to one target creature.", "to target creature.", StringComparison.Ordinal) : line,
                Regex.Replace(line, @"(power|toughness) (\d+)", m => $"{m.Groups[1].Value} {int.Parse(m.Groups[2].Value) + 2}"),
                line.Replace("nonbasic ", "", StringComparison.Ordinal),
                line.Replace("noncreature permanents are returned to hand", "nonland permanents are returned to hand", StringComparison.Ordinal),
                line.Replace(GraveyardReturnTriggerInAGameTests.Once, "", StringComparison.Ordinal),
                line.Replace(" for the first time each turn", "", StringComparison.Ordinal),
                line.Replace("counter that spell unless its controller discards a card", "counter that spell", StringComparison.Ordinal),
                line.Replace("deals damage equal to its power", "deals 1 damage", StringComparison.Ordinal),
                line.Replace("damage equal to its power", "damage equal to its toughness", StringComparison.Ordinal),
                line.Replace("damage equal to its power", "damage equal to that creature's power", StringComparison.Ordinal),
                line.Replace("damage equal to that creature's power", "damage equal to its power", StringComparison.Ordinal),
                line.Replace("if this card is in your graveyard, ", "", StringComparison.Ordinal),
                Regex.Replace(line, @"each opponent loses (\d+) life", "~ deals $1 damage to each opponent"),
                Regex.Replace(line, @"~ deals (\d+) damage to each opponent", "each opponent loses $1 life"),
                Regex.Replace(line, @"each opponent loses (\d+) life", "you lose $1 life"),
                Regex.Replace(line, @"you lose (\d+) life", "each opponent loses $1 life"),
                Regex.Replace(line, @"(loses?|deals) (\d+)", m => $"{m.Groups[1].Value} {int.Parse(m.Groups[2].Value) + 1}"),
                line.Replace(", investigate.", ", create a Treasure token.", StringComparison.Ordinal),
                line.Replace("a Treasure token", "a Food token", StringComparison.Ordinal),
                line.Replace("a Food token", "two Food tokens", StringComparison.Ordinal),
                line.Replace("that creature's controller creates a token that's a copy", "create a token that's a copy",
                    StringComparison.Ordinal),
                line.Replace("tapped ", "", StringComparison.Ordinal),
                Regex.Replace(line, @"you gain (\d+) life", m => $"you gain {int.Parse(m.Groups[1].Value) + 1} life"),
                line.Replace("draw a card", "draw two cards", StringComparison.Ordinal),
                line.Replace("its controller mills three cards", "its controller mills two cards", StringComparison.Ordinal),
                line.Replace("a -0/-2 counter on it", "two -0/-2 counters on it", StringComparison.Ordinal),
                Regex.Replace(line, @"discover (\d+)", m => $"discover {int.Parse(m.Groups[1].Value) - 1}"),
                line.Replace("you may destroy ", "destroy ", StringComparison.Ordinal),
                line.Replace("destroy all artifacts and enchantments", "destroy all artifacts", StringComparison.Ordinal),
                line.Replace("destroy all artifacts and enchantments", "destroy all enchantments", StringComparison.Ordinal),
                line.Replace("target artifact or enchantment", "target artifact", StringComparison.Ordinal),
                line.Replace("target artifact or enchantment", "target enchantment", StringComparison.Ordinal),
                line.Replace("double the number of each kind of counter", "double the number of +1/+1 counters", StringComparison.Ordinal),
                line.Replace("double the number of +1/+1 counters", "double the number of charge counters", StringComparison.Ordinal),
                line.Replace("target permanent", "target creature", StringComparison.Ordinal),
                line.Replace("target creature.", "target permanent.", StringComparison.Ordinal),
                Regex.Replace(line, @" unless you pay ((?:\{[^}]+\})+)", static match =>
                    " unless you pay " + ManaCost.Parse(match.Groups[1].Value).AddGenericCost(1).ToBraceString()),
            ];
            return changed.Where(mutant => mutant != line && !RedundantAnother(line, mutant)).Distinct(StringComparer.Ordinal);
        }

        // A creature is never strictly bigger than itself at either check (CR 603.4).
        private static bool RedundantAnother(string line, string mutant) =>
            line.StartsWith("Whenever another creature you control enters", StringComparison.Ordinal)
            && line.Contains(" than ~", StringComparison.Ordinal)
            && mutant == line.Replace("another creature you control enters", "a creature you control enters", StringComparison.Ordinal);
    }
}
