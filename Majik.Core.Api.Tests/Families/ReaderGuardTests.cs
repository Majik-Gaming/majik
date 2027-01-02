using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// L9 (#5379, line-shape proof design 6.2, 4.4) - the whole-line families read the whole pool, not only the cards with a
/// definition: every printed line of every card of the pool, each by every family of <see cref="WholeLineFamily"/>.
/// <list type="bullet">
/// <item>No printed line is read by two families (two readers are a guard failure, 6.3).</item>
/// <item>The render round trip, which is the independent check: the line a reading renders to is the printed line
/// it was read from, for every pool line a family reads. A reader that took a line it does not carry every word of
/// fails here, whatever its own claims say.</item>
/// <item>A reading's citation reads back (<see cref="WholeLineFamily.Uncite"/>) to a reading that renders to a line
/// the family reads to the same parameters: the parameters of a done record carry the whole line.</item>
/// </list>
/// The near misses each reader must refuse are the cases of <see cref="LineFamilyGuardTests"/>.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ReaderGuardTests(ITestOutputHelper output)
{
    /// <summary>One printed line of the pool and what read it.</summary>
    private sealed record Hit(CardEntity Card, int Number, string Text, WholeLineFamily Family, LineReading Reading);

    private static IReadOnlyList<WholeLineFamily> Families => FamilyRegistry.LineFamilies;

    private static readonly Lazy<IReadOnlyList<Hit>> Pool = new(() =>
        Read(EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)));

    private static IReadOnlyList<Hit> Read(IEnumerable<CardEntity> cards)
    {
        var hits = new List<Hit>();
        foreach (var card in cards)
            foreach (var line in Majik.Core.CardText.PrintedLines.Of(card).Where(l => l.Number > 0))
                foreach (var family in Families)
                    if (family.Read(card, line) is { } reading) hits.Add(new Hit(card, line.Number, line.RecordText, family, reading));
        return hits;
    }

    /// <summary>The lines with more than one reader, each as "card line: family, family".</summary>
    private static IReadOnlyList<string> TwoReaders(IEnumerable<Hit> hits) =>
        [.. hits.GroupBy(h => (h.Card.Name, h.Number)).Where(g => g.Select(h => h.Family.Id).Distinct().Count() > 1)
            .Select(g => $"{g.Key.Name} line {g.Key.Number}: {string.Join(", ", g.Select(h => h.Family.Id))}")];

    [Fact]
    public void TheFamilies_AreDiscovered_OneForEachLineFamilySource()
    {
        Families.Select(f => f.Id).Should().OnlyHaveUniqueItems();
        var concrete = typeof(WholeLineFamily).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(WholeLineFamily))).ToArray();
        concrete.Should().OnlyContain(t => t.IsVisible && t.GetConstructor(Type.EmptyTypes) != null);
        Families.Select(f => f.GetType()).Should().BeEquivalentTo(concrete);
        Families.Should().OnlyContain(f => f.Kind == NodeKind.Ability && f.Info.Rules.Count > 0
            && (f.Info.Form == ProofForm.PerCardGames || f.Info.Form == ProofForm.Scenarios));

        var fixtures = FamilyRegistry.Families.OfType<WholeLineFamily>()
            .Where(f => f.GetType().Assembly == typeof(ReaderGuardTests).Assembly).ToArray();
        FamilyLines.CheckSources([.. Families, .. fixtures]);
        fixtures.Should().NotBeEmpty();
        FamilyRegistry.Audited.Select(f => f.Id).Should().Contain(fixtures.Select(f => f.Id));
        Families.Should().NotIntersectWith(fixtures);
    }

    [Fact]
    public void IndependentReaderAndGamePairsRegisterInEitherOrder()
    {
        var readers = new WholeLineFamily[] { new CyclingFamily(), new EntersGainLifeFamily() };
        var games = new[] { typeof(CyclingLinesInAGameTests), typeof(EntersGainLifeLinesInAGameTests) };
        readers.Select(f => f.Info.Form).Should().Equal(ProofForm.PerCardGames, ProofForm.Scenarios);
        FamilyLines.CheckSources(readers, games);
        FamilyLines.CheckSources(readers.Reverse(), games.Reverse());

        var missing = () => FamilyLines.CheckSources(readers, games.Take(1));
        missing.Should().Throw<InvalidOperationException>().WithMessage("*enters-gain-life*");
        var duplicate = () => FamilyLines.CheckSources(readers, [.. games, games[1]]);
        duplicate.Should().Throw<InvalidOperationException>().WithMessage("*Two*enters-gain-life*");
        var orphan = () => FamilyLines.CheckSources(readers.Take(1), games);
        orphan.Should().Throw<InvalidOperationException>().WithMessage("*enters-gain-life*no reader*");

        var multi = typeof(ArmyTokenAndExertLinesInAGameTests);
        FamilyLines.CheckSources(ArmyTokenAndExertLinesInAGameTests.ArmyFamilies, [multi]);
    }

    [Fact]
    public void DuplicateReaderIdsAreRejected()
    {
        var engine = typeof(WholeLineFamily).Assembly;
        var duplicate = () => NodeFamilyRegistry.Discover(engine, engine);
        duplicate.Should().Throw<InvalidOperationException>().WithMessage("*share the id*");
    }

    [Fact]
    public void NoPrintedLineOfThePool_IsReadByTwoFamilies()
    {
        Pool.Value.Should().NotBeEmpty();
        TwoReaders(Pool.Value).Should().BeEmpty("a line is read by one family, whole");
    }

    /// <summary>A line is claimed by one source: the whole-line families' claims and those of the seven older sources
    /// never cite the same line twice. The zone-keyword family leaves a plain "Cycling [cost]" line to the cycling
    /// family by its grammar.</summary>
    [Fact]
    public void NoLine_IsClaimedByTwoReaders()
    {
        var twice = FamilyRegistry.Claims().GroupBy(c => c.Item1).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key.Card} line {g.Key.Line}: {string.Join(", ", g.Select(c => c.Item2))}").ToList();
        twice.Should().BeEmpty("a line is proved by one family");
    }

    [Fact]
    public void TheGuard_FailsOnALineReadByTwoFamilies()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Serra Angel")!;
        var reading = new LineReading("combat-keyword", "flying");
        var once = new Hit(card, 1, "Flying", Families.First(f => f.Name == "combat-keyword"), reading);
        TwoReaders([once]).Should().BeEmpty();
        TwoReaders([once, once with { Family = Families.First(f => f.Name == "flash") }]).Should().ContainSingle()
            .Which.Should().Contain("Serra Angel line 1");
    }

    /// <summary>#6076, #5990 - every ability and every spell ability a family defines for a line of the pool has exactly one
    /// writer, and no reading defines both. The cached hits are all the lines the families read, so a family with no
    /// committed output yet (or one that never will) is covered; a shape no family writes, or two that write it, fails here
    /// with the card, the line and the family.</summary>
    [Fact]
    public void EveryAbilityAFamilyDefines_HasExactlyOneWriter() =>
        WriterFailures(Pool.Value, AbilitySource.Writers).Take(25).Should()
            .BeEmpty("each ability, and each spell ability, a family defines is written by one family (IAbilitySourceWriter, #6076, #5990)");

    [Theory]
    [InlineData("When Fixture Archer dies")]
    [InlineData("When Fixture Archer leaves the battlefield")]
    [InlineData("Whenever a creature dies")]
    [InlineData("Whenever a creature leaves the battlefield")]
    [InlineData("Whenever another creature you control dies")]
    [InlineData("Whenever a creature you control leaves the battlefield")]
    [InlineData("Whenever a creature an opponent controls dies")]
    [InlineData("Whenever a creature an opponent controls leaves the battlefield")]
    [InlineData("Whenever Fixture Archer or another creature dies")]
    [InlineData("Whenever a creature is put into your graveyard from the battlefield")]
    [InlineData("Whenever a creature is put into an opponent's graveyard from the battlefield")]
    [InlineData("When enchanted creature dies", "Enchantment — Aura")]
    [InlineData("Whenever equipped creature leaves the battlefield", "Artifact — Equipment")]
    public void DepartingPermanentConditionsHaveOneWriter(string trigger, string typeLine = "Creature — Human Archer")
    {
        var family = new TriggeredLineFamily();
        string[] conditions = ["Fixture Archer dealt damage to it this turn", "4 or more damage was dealt to it this turn",
            "it had a +1/+1 counter on it", "it wasn't sacrificed"];
        foreach (var condition in conditions)
        {
            var line = $"{trigger}, if {condition}, draw a card.";
            var card = new CardEntity { Name = "Fixture Archer, the Veteran", TypeLine = typeLine, OracleText = line };
            var printed = Assert.Single(PrintedLines.Of(card), row => row.Number == 1);
            var reading = Assert.IsType<LineReading>(family.Read(card, printed));
            var ability = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
            var source = AbilitySource.Write(card.Name, 0, ability, AbilitySource.Writers);

            Assert.Equal(line, family.TryRender(reading));
            Assert.Equal(source.Call, ((IAbilitySourceWriter)family).TryWriteAbility(ability, card.Name)?.Call);
        }
    }

    [Fact]
    public void TheSpellsOfThePool_AreWrittenByOneFamily_AndAreNotAbilities()
    {
        var spells = Pool.Value.Where(h => h.Family.DefineSpell(h.Reading) is not null).ToArray();

        spells.Should().NotBeEmpty("a family defines a spell ability for a line of the pool (#5990)");
        spells.Select(h => h.Family.Define(h.Reading)).Should().OnlyContain(a => a == null || a.Value.Count == 0);
        WriterFailures(spells, AbilitySource.Writers).Should().BeEmpty();
    }

    private static List<string> WriterFailures(IEnumerable<Hit> hits, IReadOnlyList<AbilitySource.Candidate> writers)
    {
        var failed = new List<string>();
        var checkedAbilities = 0;
        // Pool visits each card in printed order. Use the same index as DefinitionSource,
        // including every ability emitted by an earlier line on the card.
        CardEntity? card = null;
        var index = 0;
        foreach (var hit in hits)
        {
            if (card != hit.Card) { card = hit.Card; index = 0; }
            var abilities = hit.Family.Define(hit.Reading);
            if (hit.Family.DefineSpell(hit.Reading) is { } spell)
            {
                // One reading is abilities or a spell, never both (the generator throws on both).
                if (abilities is { Count: > 0 })
                    failed.Add($"{hit.Card.Name} line {hit.Number} ({hit.Family.Id}): defines both abilities and a spell ability");
                try
                {
                    _ = AbilitySource.WriteSpell(hit.Card.Name, spell, writers);
                }
                catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                {
                    failed.Add($"{hit.Card.Name} line {hit.Number} ({hit.Family.Id}): {e.Message}");
                }
                checkedAbilities++;
            }
            if (abilities is not { Count: > 0 }) continue;
            foreach (var ability in abilities)
            {
                checkedAbilities++;
                try
                {
                    _ = AbilitySource.Write(hit.Card.Name, index++, ability, writers);
                }
                catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                {
                    failed.Add($"{hit.Card.Name} line {hit.Number} ({hit.Family.Id}): {e.Message}");
                }
            }
        }
        checkedAbilities.Should().BeGreaterThan(0);
        return failed;
    }

    /// <summary>#6145 - every activated ability a family defines prints exactly the line it was read from, through the family's
    /// own <see cref="IAbilitySourceWriter.TryPrintAbility"/>: that line is the ability's label, which keys its once-each-turn
    /// count, and <c>ActivatedAbilityDef.Bind</c> names no family. A family that defines a frame and prints no line, or prints
    /// another, fails here with the card, the line and the family.</summary>
    [Fact]
    public void EveryActivationAFamilyDefines_PrintsItsLine()
    {
        var failures = PrintFailures(Pool.Value, AbilitySource.Writers);

        failures.Take(25).Should().BeEmpty("a family that defines an activated frame prints its line (IAbilitySourceWriter.TryPrintAbility, #6145)");
        output.WriteLine($"{Pool.Value.Count(h => h.Family.Define(h.Reading) is { } defined && defined.Any(a => a is ActivatedAbilityDef))} activated lines print");
    }

    private static List<string> PrintFailures(IEnumerable<Hit> hits, IReadOnlyList<AbilitySource.Candidate> writers)
    {
        var failed = new List<string>();
        var checkedFrames = 0;
        foreach (var hit in hits)
        {
            if (hit.Family.Define(hit.Reading) is not { } abilities) continue;
            foreach (var frame in abilities.OfType<ActivatedAbilityDef>())
            {
                checkedFrames++;
                try
                {
                    var printed = AbilitySource.PrintedLine(frame, writers);
                    var line = WithoutItsFace(hit.Text, hit.Card);
                    if (printed is null) failed.Add($"{hit.Card.Name} line {hit.Number} ({hit.Family.Id}): no family prints its line");
                    else if (!LineText.Prints(printed, line, hit.Card))
                        failed.Add($"{hit.Card.Name} line {hit.Number} ({hit.Family.Id}): read '{hit.Text}', prints '{printed}'");
                }
                catch (InvalidOperationException e)
                {
                    failed.Add($"{hit.Card.Name} line {hit.Number} ({hit.Family.Id}): {e.Message}");
                }
            }
        }
        checkedFrames.Should().BeGreaterThan(0);
        return failed;
    }

    /// <summary>CR 601.2f, 602.2b - a family that writes or prints an activated frame carries its cost reduction or refuses
    /// the frame. One that left it out would release the card at its full price.</summary>
    [Fact]
    public void NoFamily_LeavesOutTheCostReductionOfAnActivation()
    {
        var reduction = new ActivationCostReduction(1, CountNoun.Read("other artifact you control", plural: false)!);
        var failed = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var carried = 0;
        foreach (var hit in Pool.Value)
        {
            if (hit.Family.Define(hit.Reading) is not { } abilities) continue;
            foreach (var frame in abilities.OfType<ActivatedAbilityDef>())
            {
                var reduced = frame with { CostsLess = reduction };
                foreach (var writer in AbilitySource.Writers)
                {
                    var written = writer.Writer.TryWriteAbility(reduced, hit.Card.Name)?.Call;
                    var printed = writer.Writer.TryPrintAbility(reduced);
                    if ((written is null || written.Contains(nameof(ActivatedAbilityDef.CostsLess), StringComparison.Ordinal))
                        && (printed is null || printed.Contains(" less to activate for each other artifact you control.", StringComparison.Ordinal)))
                        carried += written is null ? 0 : 1;
                    else failed.TryAdd(writer.FamilyId, $"{writer.FamilyId}: {hit.Card.Name} line {hit.Number}: {printed ?? written}");
                }
            }
        }
        carried.Should().BeGreaterThan(0);
        failed.Values.Should().BeEmpty("a reduction left out is a wrong price");
    }

    // A line of one face of a card with several carries its face's name; the printed line of the frame does not.
    private static string WithoutItsFace(string line, CardEntity card) =>
        card.Faces.Select(f => f.Name + ": ").FirstOrDefault(prefix => line.StartsWith(prefix, StringComparison.Ordinal)) is { } face
            ? line[face.Length..] : line;

    [Fact]
    public void ThePrintGuard_NamesTheCardLineAndFamilyForAMissingAndADuplicatePrinter()
    {
        var hits = Pool.Value.Where(h => h.Card.Name == "Blazing Rootwalla" && h.Family.Define(h.Reading)?.Any(a => a is ActivatedAbilityDef) == true).ToArray();
        var writers = AbilitySource.Writers;
        var only = writers.Single(w => w.FamilyId == hits.Single().Family.Id);
        var duplicate = only with { FamilyId = "line.fixture" };

        PrintFailures(hits, writers).Should().BeEmpty();
        PrintFailures(hits, [.. writers.Where(w => w != only)]).Should().ContainSingle().Which.Should()
            .Contain("Blazing Rootwalla line").And.Contain(only.FamilyId).And.Contain("no family prints its line");
        PrintFailures(hits, [.. writers, duplicate]).Should().ContainSingle().Which.Should()
            .Contain("Blazing Rootwalla").And.Contain(only.FamilyId).And.Contain(duplicate.FamilyId);
    }

    [Fact]
    public void TheWriterGuard_NamesTheCardLineAndAbilityForMissingAndDuplicateWriters()
    {
        var hits = Pool.Value.Where(h => h.Card.Name == "Valkyrior Skyrider").ToArray();
        var writers = AbilitySource.Writers;
        var second = writers.Single(w => w.FamilyId == hits[1].Family.Id);
        var duplicate = second with { FamilyId = "line.fixture" };

        WriterFailures(hits, [.. writers.Where(w => w != second)]).Should().ContainSingle().Which.Should()
            .Contain("Valkyrior Skyrider line 2").And.Contain(second.FamilyId).And.Contain("no family writes ability 1");
        WriterFailures(hits, [.. writers, duplicate]).Should().ContainSingle().Which.Should()
            .Contain("Valkyrior Skyrider line 2").And.Contain("ability 1").And.Contain(second.FamilyId).And.Contain(duplicate.FamilyId);
    }

    [Fact]
    public void TheWriterGuard_NamesTheCardAndLineForAMissingAndADuplicateSpellWriter()
    {
        var hits = Pool.Value.Where(h => h.Card.Name == "Brilliant Plan").ToArray();
        var writers = AbilitySource.Writers;
        var only = writers.Single(w => w.FamilyId == hits.Single().Family.Id);
        var duplicate = only with { FamilyId = "line.fixture" };

        WriterFailures(hits, writers).Should().BeEmpty();
        WriterFailures(hits, [.. writers.Where(w => w != only)]).Should().ContainSingle().Which.Should()
            .Contain("Brilliant Plan line 1").And.Contain(only.FamilyId).And.Contain("no family writes the spell");
        WriterFailures(hits, [.. writers, duplicate]).Should().ContainSingle().Which.Should()
            .Contain("Brilliant Plan line 1").And.Contain("the spell").And.Contain(only.FamilyId).And.Contain(duplicate.FamilyId);
    }

    [Fact]
    public void EveryLineAFamilyReads_RendersBackToItself()
    {
        var failed = Pool.Value
            .Select(h => (Hit: h, Rendered: h.Family.TryRender(h.Reading)))
            .Where(x => x.Rendered is null || !LineText.Prints(x.Rendered, x.Hit.Text, x.Hit.Card))
            .Select(x => $"{x.Hit.Family.Id} {x.Hit.Card.Name} line {x.Hit.Number}: read '{x.Hit.Text}' as {x.Hit.Reading.Parameters}, renders '{x.Rendered}'")
            .Take(25).ToList();
        failed.Should().BeEmpty("Render(Read(line)) is the printed line (4.4)");
    }

    [Fact]
    public void PoolReadingsDoNotFollowTheirTextIntoOtherScopes()
    {
        var examples = Pool.Value.Where(hit => hit.Card.Faces.Count == 0)
            .GroupBy(hit => (hit.Family, Type: hit.Card.TypeLine.Split(" — ", 2)[0]))
            .Select(group => group.First()).ToArray();
        examples.Should().NotBeEmpty();
        foreach (var hit in examples)
        {
            var family = hit.Family;
            var syntax = new Grammar([family]);
            var citation = family.Cite(hit.Reading);
            var own = Fresh(hit.Card, hit.Card.OracleText);
            var occurrence = Majik.Core.CardText.PrintedLines.Of(own)[hit.Number];
            family.Read(own, occurrence).Should().Be(hit.Reading, $"{family.Id} reads {hit.Card.Name} line {hit.Number}");
            foreach (var oracle in new[]
            {
                "",
                StationSection(hit.Text),
                $"Choose one —\n• {hit.Text}\n• Draw a card.",
                $"II — {hit.Text}",
                $"Solved — {hit.Text}",
                $"Target creature gains “Flying.\n{hit.Text}\nVigilance.”",
            })
            {
                var host = Fresh(hit.Card, oracle);
                var reason = $"{family.Id} cannot read {hit.Text} as an ability in {oracle}";
                family.Read(host, hit.Text).Should().BeNull(reason);
                family.ParametersOf(host, hit.Text).Should().BeNull(reason);
                family.Uncite(citation, host).Should().BeNull(reason);
                syntax.Start(host).Read<LineReading>(NodeKind.Ability, new Phrase(hit.Text)).Should().BeNull(reason);
                foreach (var printed in Majik.Core.CardText.PrintedLines.Of(host))
                    family.Read(host, printed).Should().BeNull(reason);
            }
        }
    }

    [Fact]
    public void ReadersThatAllowScopedSiblings_PreserveTheOwnedOccurrenceWhenTheWordingMatches()
    {
        var examples = Pool.Value.Where(hit => hit.Card.Faces.Count == 0)
            .GroupBy(hit => (hit.Family, Type: hit.Card.TypeLine.Split(" — ", 2)[0]))
            .Select(group => group.First());
        var exercised = 0;
        var failures = new List<string>();
        foreach (var hit in examples)
        {
            var citation = hit.Family.Cite(hit.Reading);
            foreach (var (controlOracle, matchingOracle) in new[]
            {
                ($"{hit.Text}\nOther creatures you control have “Flying.”", $"{hit.Text}\nOther creatures you control have “{hit.Text}”"),
                ($"Other creatures you control have “Flying.”\n{hit.Text}", $"Other creatures you control have “{hit.Text}”\n{hit.Text}"),
                ($"{hit.Text}\n{StationSection("Flying", hit.Text)}", $"{hit.Text}\n{StationSection(hit.Text)}"),
            })
            {
                var control = Fresh(hit.Card, controlOracle);
                var controlLine = Owned(control, hit.Text);
                if (controlLine is null || hit.Family.Read(control, controlLine) != hit.Reading) continue;

                exercised++;
                var matching = Fresh(hit.Card, matchingOracle);
                var owned = Owned(matching, hit.Text);
                if (owned is null || hit.Family.Read(matching, owned) != hit.Reading
                    || Grammar.Engine.ReadLine<LineReading>(owned, matching, out _) != hit.Reading
                    || hit.Family.Uncite(citation, matching, owned) != hit.Reading)
                    failures.Add($"{hit.Family.Id} lost the owned paragraph on {hit.Card.Name} alongside '{matchingOracle}'");
            }
        }

        exercised.Should().BePositive();
        failures.Should().BeEmpty();

        static PrintedLine? Owned(CardEntity card, string text) => Majik.Core.CardText.PrintedLines.Of(card)
            .SingleOrDefault(line => LineText.IsUnconditional(line) && line.RecordText == text);
    }

    // A station section holding the line (CR 722). The "Station" line itself is the plain header of one (and then an
    // ability of its own), so it is put under the header spelled "STATION 7+".
    private static string StationSection(string line, string? own = null) =>
        (own ?? line).StartsWith("Station", StringComparison.Ordinal) ? $"STATION 7+ | {line}" : $"Station\n7+ | {line}";

    private static CardEntity Fresh(CardEntity source, string? oracle) => new()
    {
        Name = source.Name,
        TypeLine = source.TypeLine,
        Layout = source.Layout,
        ManaCost = source.ManaCost,
        Power = source.Power,
        Toughness = source.Toughness,
        Loyalty = source.Loyalty,
        OracleText = oracle,
        Keywords = source.Keywords,
        ColorIdentity = source.ColorIdentity,
    };

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryCitation_ReadsBack_ToTheSameLine()
    {
        var filter = CardFilter.Current;
        var hits = filter.IsActive
            ? Read(filter.Names.Select(EmbeddedCardRepository.Shared.GetByName).OfType<CardEntity>())
            : Pool.Value;
        foreach (var group in hits.GroupBy(h => (h.Family.Id, h.Card.TypeLine, h.Reading)).Select(g => g.First()))
        {
            var citation = group.Family.Cite(group.Reading);
            citation.Should().NotContain(",");
            group.Family.CitationNames.Any(n => citation.StartsWith(CardRecords.FamilyProofPrefix + n + "(", StringComparison.Ordinal))
                .Should().BeTrue($"{citation} begins with a name {group.Family.Id} cites under");
            var printed = Majik.Core.CardText.PrintedLines.Of(group.Card)[group.Number];
            var back = group.Family.Uncite(citation, group.Card, printed);
            back.Should().NotBeNull($"{citation} is a citation of {group.Family.Id}");
            back!.Parameters.Should().Be(group.Reading.Parameters);
            var textOnly = group.Family.Uncite(citation, group.Card);
            if (LineText.UnconditionalParagraph(group.Card, group.Text) is not null)
                textOnly.Should().Be(back, $"{citation} has an unambiguous printed paragraph on {group.Card.Name}");
            var rendered = group.Family.TryRender(back);
            (rendered is not null && LineText.Prints(rendered, group.Text, group.Card)).Should().BeTrue(
                $"{citation} for {group.Card.Name} stands for a line the family reads again");
        }
    }

    [Fact]
    public void ACitation_OfAnotherFamilyOrOfParametersTheFamilyDoesNotRead_IsNoReading()
    {
        foreach (var family in Families)
        {
            family.Uncite("family:no-such-family(1)").Should().BeNull();
            family.Uncite("family:" + family.Name + "(no way)").Should().BeNull();
            family.Uncite(family.Name + "(1)").Should().BeNull("a citation has its prefix");
        }
        new MaxSpeedGrantFamily().Uncite("family:max-speed(no%20way)").Should().BeNull();
    }

    /// <summary>What each reader takes of the pool, printed for the pull request: lines, distinct lines and cards.</summary>
    [Fact]
    public void Inventory_WhatEachReaderTakesOfThePool()
    {
        foreach (var family in Families)
        {
            var own = Pool.Value.Where(h => h.Family == family).ToList();
            output.WriteLine($"{family.Name}: {own.Count} lines, {own.Select(h => h.Text).Distinct().Count()} distinct, on {own.Select(h => h.Card.Name).Distinct().Count()} cards");
        }
        output.WriteLine($"all: {Pool.Value.Count} lines on {Pool.Value.Select(h => h.Card.Name).Distinct().Count()} cards of the pool");
        foreach (var family in Families)
            foreach (var text in Pool.Value.Where(h => h.Family == family).Select(h => h.Text).Distinct().OrderBy(t => t, StringComparer.Ordinal))
                output.WriteLine($"  {family.Name}\t{text}");
        Families.Where(f => !f.ReadsNoLineYet).Should().OnlyContain(f => Pool.Value.Any(h => h.Family == f), "each reader takes at least one line of the pool");
        Families.Where(f => f.ReadsNoLineYet).Should().OnlyContain(f => Pool.Value.All(h => h.Family != f), "a family that reads no line yet takes none");
    }
}
