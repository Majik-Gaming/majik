extern alias Commands;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit.Abstractions;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// #5893 — the per-card check of a generated definition (#4625, line-shape proof design 5.1). For every definition under
/// <c>Majik.Core/CardData/Defined/Generated</c>:
/// <list type="bullet">
/// <item>check 1: every rules line of the card is read whole by a family that has a definition form for it;</item>
/// <item>check 2: the committed definition, and the file, are what the generator writes from the card data today;</item>
/// <item>check 3: the family of each rules line claims it, so its per-card game plays it;</item>
/// <item>check 5: the definition has exactly the ability instances its printed lines require.</item>
/// </list>
/// Check 6, the text hash, is the done records' (<c>CardRecordGuardTests</c>), and line 0 is proved for every card
/// with a definition by <c>CharacteristicsInAGameTests</c>.
/// </summary>
[Trait("Category", "Guard")]
public sealed class GeneratedDefinitionGuardTests(ITestOutputHelper output)
{
    private const string Command = "run `dotnet run --project Majik.Console -- generate-definitions --existing`";

    /// <summary>What is wrong with one card's committed definition and file.</summary>
    /// <param name="row">The card's row in the card data today.</param>
    /// <param name="committed">The definition its class declares.</param>
    /// <param name="file">The bytes of its file.</param>
    /// <param name="claimed">Whether a family claims a rules line of the card.</param>
    /// <param name="form">The stored file format.</param>
    private static IEnumerable<string> Problems(CardEntity row, CardDefinition committed, byte[] file, Func<GeneratedLine, bool> claimed,
        DefinitionForm form = DefinitionForm.CSharp)
    {
        var result = DefinitionGenerator.Generate(row);
        if (result.Card is not { } card)
        {
            yield return $"check 1: {row.Name} is not generated any more ({string.Join("; ", result.Refusals)}): {Command}";
            yield break;
        }

        if (committed != card.Definition)
            yield return $"check 2: {row.Name}: its definition is not what the generator writes today: {Command}";
        if (!file.AsSpan().SequenceEqual(DefinitionOutput.Bytes(card, form)))
            yield return $"check 2: {row.Name}: its file differs from the generator's UTF-8 bytes: {Command}";

        // A Class is read by its sections and no family claims a line: its done record holds a game for each (check 6).
        foreach (var line in card.Lines.Where(l => l.Citation != ClassSectionSource.Reading && !claimed(l)))
            yield return $"check 3: {row.Name} line {line.Line} has no claim for {line.Citation}, so it must have no file";

        var abilities = committed.Faces.SelectMany(f => f.Abilities).ToList();
        foreach (var ability in abilities.Distinct())
        {
            // CR 702.108b — one line may print a keyword twice, so instances are counted, not lines.
            var printed = card.Lines.Sum(l => l.Abilities.Count(a => a == ability));
            var built = abilities.Count(a => a == ability);
            if (printed != built)
                yield return $"check 5: {row.Name}: {Name(ability)} has {built} definition instances; its lines print {printed}";
        }
        foreach (var line in card.Lines.Where(l => l.Abilities.Any(a => !abilities.Contains(a))))
            yield return $"check 5: {row.Name}: line {line.Line} is missing from the definition";

        var printedSpells = card.Lines.Select(l => l.Spell).OfType<SpellDef>().ToArray();
        if (!MatchesSpellParagraphs(printedSpells, committed.Faces.Select(f => f.Spell).OfType<SpellDef>().ToArray()))
            yield return $"check 5: {row.Name}: the definition's spell does not match its printed lines";

        static string Name(AbilityDef ability) => ability is AbilityDef.Keyword keyword ? keyword.Name : ability.ToString()!;
    }

    // Check each top-level step against the corresponding printed paragraph. Keep any sequence inside a
    // paragraph intact, and compare targets separately so a rider cannot produce a new target. The targets of
    // all paragraphs are one list in printed order (CR 601.2c), so a paragraph's slots follow the earlier ones'.
    private static bool MatchesSpellParagraphs(SpellDef[] printed, SpellDef[] built)
    {
        // An "instead" paragraph replaces the first instruction and keeps its announced targets (CR 601.2c, 608.2c).
        if (printed is [var firstParagraph, { Effect: EffectDef.InsteadIf choice } replacement]
            && built is [var chosen])
            return chosen == replacement && firstParagraph.Effect == choice.Usually && firstParagraph.Targets == chosen.Targets;
        if (printed.Length < 2 || built is not [{ Effect: EffectDef.Sequence composite } spell]) return printed.SequenceEqual(built);
        if (composite.Steps.Count != printed.Length || !spell.Targets.SequenceEqual(printed.SelectMany(p => p.Targets))) return false;
        var first = 0;
        for (var i = 0; i < printed.Length; first += printed[i++].Targets.Count)
            if (!IsStepOf(printed[i], composite.Steps[i], first)) return false;
        return true;
    }

    // A paragraph read alone numbers its targets from 0. A paragraph with targets whose text shows no slot fails:
    // its slots could not be compared.
    private static bool IsStepOf(SpellDef paragraph, EffectDef step, int first)
    {
        if (first == 0 || paragraph.Targets.Count == 0) return paragraph.Effect == step;
        var alone = paragraph.Effect.ToString()!;
        var shifted = Slot.Replace(alone, m => m.Groups[1].Value + (int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) + first));
        return shifted != alone && shifted == step.ToString();
    }

    private static readonly Regex Slot = new(@"(Slot = )(\d+)", RegexOptions.CultureInvariant);

    [Fact]
    public async Task EveryGeneratedClass_HasItsFile_AndEveryFileItsClass()
    {
        var root = Ratchet.RepoRoot();
        var folder = GeneratedDefinitionTestFiles.Folder;
        MisplacedDataFiles(root, folder).Should().BeEmpty(
            $"definition data belongs directly in {DefinitionOutput.DirectoryPath} and must end in {DefinitionOutput.DataSuffix}");

        if (Environment.GetEnvironmentVariable("MAJIK_UPDATE_DEFINITIONS") == "1")
        {
            // The command may remove a card. Check compiled classes on the fresh build after regeneration.
            var exit = await Commands::Majik.Console.Commands.GenerateDefinitionsCommand.RunAsync(["--existing", "--out", GeneratedDefinitionTestFiles.Folder]);
            exit.Should().Be(0, Command);
            return;
        }

        var classes = GeneratedCardInventory.Entries;
        classes.Should().NotBeEmpty("a guard over no card proves nothing");

        var files = Directory.EnumerateFiles(folder).Select(path => Path.GetFileName(path)!)
            .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(DefinitionOutput.DataSuffix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToList();
        // A branch from before a format switch often merges without a conflict, so this is where it is stopped.
        var suffix = GeneratedDefinitionTestFiles.FileName("");
        files.Where(file => !file.EndsWith(suffix, StringComparison.Ordinal)).Should().BeEmpty(
            $"the generated definitions are {suffix} files; convert the branch as docs/reference/definition-cutover.md says");
        files.Should()
            .Equal(classes.Select(c => GeneratedDefinitionTestFiles.FileName(c.ClassKey)).Order(StringComparer.Ordinal), Command);
    }

    private static IEnumerable<string> MisplacedDataFiles(string root, string folder)
    {
        folder = Path.GetFullPath(folder);
        var committed = Path.GetFullPath(Path.Combine(root, DefinitionOutput.DirectoryPath));
        var defined = Path.GetDirectoryName(committed)!;
        var cardData = Path.GetDirectoryName(defined)!;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        if (Directory.Exists(cardData))
            foreach (var path in Directory.EnumerateFiles(cardData, "*", options))
                if ((path.EndsWith(DefinitionOutput.DataSuffix, StringComparison.OrdinalIgnoreCase)
                        && (!IsDefinitionText(path) || Path.GetDirectoryName(path) != committed))
                    || (path.StartsWith(defined + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                        && IsJson(path) && !IsDefinitionText(path)))
                    yield return Path.GetRelativePath(root, path);

        if (folder != committed)
            foreach (var path in Directory.EnumerateFiles(folder, "*", options))
                if (IsJson(path) && (!IsDefinitionText(path) || Path.GetDirectoryName(path) != folder))
                    yield return path;

        static bool IsDefinitionText(string path) => path.EndsWith(DefinitionOutput.DataSuffix, StringComparison.Ordinal);
        static bool IsJson(string path) => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Defined/Generated/Nested/Fixture.def.json")]
    [InlineData("Defined/Fixture.def.json")]
    [InlineData("Defined/Fixture.json")]
    [InlineData("Defined/Generated/Fixture.json")]
    public void ADefinitionInTheWrongPlaceOrFormNamesTheFile(string relative)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var cardData = Path.Combine(root.FullName, "Majik.Core", "CardData");
            var folder = Path.Combine(root.FullName, DefinitionOutput.DirectoryPath);
            var misplaced = Path.Combine(cardData, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(misplaced)!);
            File.WriteAllText(Path.Combine(folder, "Legal.def.json"), "{}");
            File.WriteAllText(misplaced, "{}");
            MisplacedDataFiles(root.FullName, folder).Should().Equal(Path.GetRelativePath(root.FullName, misplaced));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryGeneratedDefinition_IsReadWhole_Current_Claimed_AndHidesNothing()
    {
        // Asked only for a card with a rules line: the claims walk the whole pool.
        var claims = new Lazy<HashSet<((string, int), string)>>(() => FamilyRegistry.Claims().ToHashSet());
        var problems = new List<string>();
        var folder = GeneratedDefinitionTestFiles.Folder;
        var entries = GeneratedCardInventory.Entries.OrderBy(entry => entry.Name, StringComparer.Ordinal);
        var selected = CardFilter.ForReleaseChecks().Of(entries, entry => entry.Name);
        if (selected.Count == 0 && CardFilter.IsReleaseCheck)
            output.WriteLine($"{CardFilter.NoMatchingCard} for {nameof(EveryGeneratedDefinition_IsReadWhole_Current_Claimed_AndHidesNothing)}");
        foreach (var entry in selected)
        {
            var name = entry.Name;
            var row = EmbeddedCardRepository.Shared.GetByName(name);
            var file = GeneratedDefinitionTestFiles.FileName(entry.ClassKey);
            var path = Path.Combine(folder, file);
            if (row is null || row.Name != name || !File.Exists(path))
            {
                problems.Add($"check 2: {name}: no card of the pool, or no file {file}: {Command}");
                continue;
            }
            var committed = entry.Declaration;
            problems.AddRange(Problems(row, committed, File.ReadAllBytes(path),
                line => claims.Value.Contains(((name, line.Line), line.Citation)), GeneratedDefinitionTestFiles.UsesData ? DefinitionForm.Data : DefinitionForm.CSharp));
        }

        problems.Take(40).Should().BeEmpty();
    }

    // ── each check fails for its own reason ─────────────────────────────

    private const string Fixture = "Zz Fixture Guardian";

    private static CardEntity Row(string text) => new()
    {
        Name = Fixture,
        TypeLine = "Creature — Bird",
        OracleText = text,
        ManaCost = "{2}{W}",
        Power = "2",
        Toughness = "3",
        Layout = "normal",
        JoinedPool = "2026-12-07",
    };

    private static GeneratedCard Generated(string text) => DefinitionGenerator.Generate(Row(text)).Card!;

    private static CardDefinition Definition(params string[] keywords)
    {
        var builder = CardDefinition.Creature(Fixture, "{2}{W}", 2, 3).WithSubtypes(Majik.Core.Cards.Types.CardSubtype.Bird);
        foreach (var keyword in keywords) builder.WithKeyword(keyword);
        return builder.Build();
    }

    private static IReadOnlyList<string> Check(string printed, CardDefinition committed, string file, params int[] claimed) =>
        [.. Problems(Row(printed), committed, Encoding.UTF8.GetBytes(file), line => claimed.Contains(line.Line))];

    [Fact]
    public void ACardAsGenerated_HasNoProblem()
    {
        var card = Generated("Flying, vigilance");

        Check("Flying, vigilance", card.Definition, DefinitionSource.Write(card), 1).Should().BeEmpty();
    }

    [Fact]
    public void ADroppedOrChangedSpell_FailsCheck2AndCheck5()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Brilliant Plan")!;
        var file = DefinitionSource.WriteBytes(DefinitionGenerator.Generate(row).Card!);
        var builder = CardDefinition.Sorcery(row.Name, row.ManaCost!);
        var missing = builder.Build();
        var changed = builder.Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(2))).Build();

        foreach (var committed in new[] { missing, changed })
        {
            var problems = Problems(row, committed, file, _ => true).ToList();
            problems.Should().HaveCount(2);
            problems[0].Should().StartWith("check 2");
            problems[1].Should().StartWith("check 5").And.Contain(row.Name).And.Contain("spell");
        }
    }

    [Fact]
    public void EachPrintedSpellParagraphMustAppearExactlyOnceInOrder()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Explore")!;
        var generated = DefinitionGenerator.Generate(row).Card!;
        var file = DefinitionSource.WriteBytes(generated);
        var permission = new EffectDef.AdditionalLandPlayThisTurn();
        var draw = new EffectDef.Draw(new QuantityDef.Fixed(1));
        CardDefinition With(params EffectDef[] steps) => CardDefinition.Sorcery(row.Name, row.ManaCost!)
            .Spell(static _ => { }, steps.Length == 1 ? steps[0] : new EffectDef.Sequence(Seq.Of<EffectDef>(steps))).Build();

        Problems(row, With(permission, draw), file, _ => true).Should().BeEmpty();
        var targeted = CardDefinition.Sorcery(row.Name, row.ManaCost!)
            .Spell(targets => targets.Target(TargetSpec.CreaturePermanent), new EffectDef.Sequence(Seq.Of<EffectDef>(permission, draw)))
            .Build();
        foreach (var mutant in new[] { With(permission), With(draw), With(draw, permission), With(permission, draw, draw), targeted })
        {
            var problems = Problems(row, mutant, file, _ => true).ToList();
            problems.Should().Contain(item => item.StartsWith("check 5", StringComparison.Ordinal)
                && item.Contains("spell", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void EachPrintedParagraphWithTargets_KeepsItsOwnSlot()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Common Bond")!;
        var generated = DefinitionGenerator.Generate(row).Card!;
        var file = DefinitionOutput.Bytes(generated, DefinitionForm.Data);
        static EffectDef Counter(int slot, int count = 1) =>
            new EffectDef.PutCounters(new Affected.Target(slot), CounterType.PlusOnePlusOne, count);
        IReadOnlyList<string> With(int targets, params EffectDef[] steps)
        {
            var mutant = CardDefinition.Instant(row.Name, row.ManaCost!)
                .Spell(declared => { for (var i = 0; i < targets; i++) declared.Target(TargetSpec.CreaturePermanent); },
                    new EffectDef.Sequence(Seq.Of(steps))).Build();
            var bytes = DefinitionText.Write(generated.ClassName, mutant);
            var decoded = DefinitionText.Read(bytes, generated.ClassName, row.Name);
            return [.. Problems(row, decoded, file, _ => true, DefinitionForm.Data)
                .Where(problem => problem.StartsWith("check 5", StringComparison.Ordinal))];
        }

        With(2, Counter(0), Counter(1)).Should().BeEmpty();
        With(2, Counter(0), Counter(0)).Should().ContainSingle("both paragraphs would use the first target");
        With(2, Counter(1), Counter(0)).Should().ContainSingle("the targets are in printed order");
        With(1, Counter(0), Counter(1)).Should().ContainSingle("a target is missing");
        With(3, Counter(0), Counter(1)).Should().ContainSingle("no line prints a third target");
        With(2, Counter(0), Counter(1, 2)).Should().ContainSingle("the second line prints one counter");
        With(2, Counter(0), Counter(1), Counter(1)).Should().ContainSingle("no line prints a third instruction");
    }

    [Fact]
    public void AnAddedKeyword_FailsCheck2AndCheck5()
    {
        var card = Generated("Flying");

        var problems = Check("Flying", Definition("Flying", "Haste"), DefinitionSource.Write(card), 1);

        problems.Should().HaveCount(2);
        problems[0].Should().StartWith("check 2").And.Contain(Fixture).And.Contain("--existing");
        problems[1].Should().StartWith("check 5").And.Contain("Haste has 1 definition instances; its lines print 0");
    }

    [Fact]
    public void ADroppedKeyword_FailsCheck2AndCheck5()
    {
        var card = Generated("Flying, vigilance");

        var problems = Check("Flying, vigilance", Definition("Flying"), DefinitionSource.Write(card), 1);

        problems.Should().HaveCount(2);
        problems[0].Should().StartWith("check 2").And.Contain("its definition");
        problems[1].Should().StartWith("check 5").And.Contain("line 1 is missing");
    }

    // CR 702.108b — a card may print one keyword twice (Thor Odinson), and has both instances.
    [Fact]
    public void ARepeatedKeyword_AsGenerated_HasNoProblem()
    {
        var card = Generated("Prowess, prowess");

        Check("Prowess, prowess", card.Definition, DefinitionSource.Write(card), 1).Should().BeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AWrongNumberOfARepeatedKeyword_FailsCheck2AndCheck5(int instances)
    {
        var card = Generated("Prowess, prowess");

        var problems = Check("Prowess, prowess", Definition([.. Enumerable.Repeat("Prowess", instances)]),
            DefinitionSource.Write(card), 1);

        problems.Should().HaveCount(2);
        problems[0].Should().StartWith("check 2").And.Contain("its definition");
        problems[1].Should().StartWith("check 5").And.Contain($"Prowess has {instances} definition instances; its lines print 2");
    }

    [Fact]
    public void AWrongSacrificeNounOrFilterFailsThePrintedLineCheck()
    {
        const string printed = "{R}, Sacrifice an artifact: Target creature can't block this turn.";
        var card = Generated(printed);
        var wrong = Generated(printed.Replace("an artifact", "a creature", StringComparison.Ordinal));
        var wrongFile = DefinitionSource.Write(card).Replace("\"an artifact\"", "\"a creature\"", StringComparison.Ordinal);

        Check(printed, card.Definition, wrongFile, 1)
            .Should().ContainSingle().Which.Should().StartWith("check 2").And.Contain("its file");
        Check(printed, wrong.Definition, DefinitionSource.Write(card), 1)
            .Should().Contain(p => p.StartsWith("check 5", StringComparison.Ordinal) && p.Contains("line 1"));
    }

    [Fact]
    public void ADecodedWrongSacrificeNounAndFilterFailsThePrintedLineCheck()
    {
        const string printed = "{R}, Sacrifice an artifact: Target creature can't block this turn.";
        var card = Generated(printed);
        var wrong = Generated(printed.Replace("an artifact", "a creature", StringComparison.Ordinal));
        var file = DefinitionOutput.Bytes(wrong, DefinitionForm.Data);
        var decoded = DefinitionText.Read(file, card.ClassName, card.Card);

        Problems(Row(printed), decoded, file, _ => true, DefinitionForm.Data)
            .Should().Contain(problem => problem.StartsWith("check 5", StringComparison.Ordinal)
                && problem.Contains("line 1", StringComparison.Ordinal));
    }

    [Fact]
    public void AnEditedFile_FailsCheck2()
    {
        var card = Generated("Flying");

        Check("Flying", card.Definition, DefinitionSource.Write(card) + "// by hand\n", 1)
            .Should().ContainSingle().Which.Should().StartWith("check 2").And.Contain("its file");
    }

    [Theory]
    [InlineData("\uFEFF", "\n")]
    [InlineData("", "\r\n")]
    public void AByteOrderMarkOrWindowsLineEndings_FailsCheck2(string prefix, string newLine)
    {
        var card = Generated("Flying");
        var file = prefix + DefinitionSource.Write(card).ReplaceLineEndings(newLine);
        Check("Flying", card.Definition, file, 1)
            .Should().ContainSingle().Which.Should().Contain("its file differs from the generator's UTF-8 bytes");
    }

    [Fact]
    public void ALineNoFamilyClaims_FailsCheck3()
    {
        var card = Generated("Flying");

        Check("Flying", card.Definition, DefinitionSource.Write(card))
            .Should().ContainSingle().Which.Should().StartWith("check 3").And.Contain("line 1");
    }

    [Fact]
    public void AClaimForAnotherReadingOfTheSameLine_FailsCheck3()
    {
        var card = Generated("Flying");
        var other = Generated("Haste").Lines.Single();

        Problems(Row("Flying"), card.Definition, DefinitionSource.WriteBytes(card),
            line => (line.Line, line.Citation) == (other.Line, other.Citation))
            .Should().ContainSingle().Which.Should().StartWith("check 3").And.Contain(card.Lines.Single().Citation);
    }

    [Fact]
    public void AChangedPrintedLine_IsRefusedUntilRegeneration()
    {
        var before = Generated("Flying");
        var claims = DeckValidation.DeckValidation.CheckClaims([]);
        var record = DoneRecords.DoneRecords.Of(Row("Flying"), claims);
        var proved = record with { Lines = [.. record.Lines.Select(l => l with { ProvedBy = ["SomeTest.Plays"] })] };
        CardRecords.Judge(Row("Flying"), proved).Should().BeNull();

        // The card data now prints another line: the guard names the card and the command, the record no longer counts.
        Check("Flying, vigilance", before.Definition, DefinitionSource.Write(before), 1)
            .Should().Contain(p => p.StartsWith("check 2", StringComparison.Ordinal) && p.Contains(Fixture) && p.Contains("--existing"));
        CardRecords.Judge(Row("Flying, vigilance"), proved)!.Why.Should().Contain("printed text changed");

        // Regenerated, it has both keywords and nothing is wrong.
        var after = Generated("Flying, vigilance");
        after.Definition.Faces[0].Abilities.Should().Equal(new AbilityDef.Keyword("Flying"), new AbilityDef.Keyword("Vigilance"));
        Check("Flying, vigilance", after.Definition, DefinitionSource.Write(after), 1).Should().BeEmpty();
    }

    [Fact]
    public void AChangeToALineNoFamilyReads_MakesTheFileOneThatMustGo()
    {
        var before = Generated("Flying");

        Check("Flying, protection from colorless", before.Definition, DefinitionSource.Write(before), 1)
            .Should().ContainSingle().Which.Should().StartWith("check 1").And.Contain("not read whole").And.Contain("--existing");
        NewCards.IsNew(Row("Flying, protection from colorless")).Should().BeTrue("so without a definition it stays refused");
    }
}
