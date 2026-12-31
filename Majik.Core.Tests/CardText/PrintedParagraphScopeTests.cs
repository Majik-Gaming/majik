using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

[Trait("Category", "Guard")]
public sealed class PrintedParagraphScopeTests
{
    private const string EntryCounters = "Dragons you control enter with an additional +1/+1 counter on them.";
    private const string GroupKeyword = "Creatures you control have haste.";
    private const string UpkeepExile = "At the beginning of your upkeep, exile the top card of your library. You may play that card this turn.";
    private const string Activation = "{T}: draw a card.";
    private const string Destroy = "{1}, Sacrifice this creature: Destroy target artifact or enchantment.";
    private const string QualifiedCopy = "You may have this creature enter as a copy of a creature you control with power 4 or greater, "
        + "except it's a Dragon in addition to its other types and it has flying.";
    private const string ExtraLand = "You may play an additional land on each of your turns.";
    private const string LandCountSelection = "{4}{G}{G}, {T}: Look at the top six cards of your library. You may reveal a creature card "
        + "with mana value less than or equal to the number of lands you control from among them and put it onto "
        + "the battlefield. Put the rest on the bottom in a random order.";

    [Theory]
    [InlineData(Destroy, false)]
    [InlineData(Destroy, true)]
    [InlineData(QualifiedCopy, false)]
    [InlineData(QualifiedCopy, true)]
    [InlineData(ExtraLand, false)]
    [InlineData(ExtraLand, true)]
    [InlineData(LandCountSelection, false)]
    [InlineData(LandCountSelection, true)]
    public void TheOrdinaryOccurrenceReadsBesideAnIdenticalQuotedCopy(string text, bool quotedFirst)
    {
        static CardEntity Creature(string oracle) => new() { Name = "Fixture", TypeLine = "Creature", OracleText = oracle };
        WholeLineFamily family = text switch
        {
            Destroy => new DestroyTargetFamily(),
            QualifiedCopy => new QualifiedCreatureEntryCopyFamily(),
            ExtraLand => new AdditionalLandPlayStaticFamily(),
            _ => new LandCountCreatureSelectionFamily(),
        };
        var reading = Assert.IsType<LineReading>(family.Read(Creature(text), text));
        var citation = family.Cite(reading);
        var grant = $"Other creatures you control have “{text}”";
        var card = Creature(quotedFirst ? $"{grant}\n{text}" : $"{text}\n{grant}");
        var lines = PrintedLines.Of(card);
        var ordinary = lines[quotedFirst ? 2 : 1];
        var quoted = lines[quotedFirst ? 1 : 2];

        Assert.Null(family.Read(card, text));
        Assert.Null(family.Uncite(citation, card));
        Assert.Null(Grammar.Engine.ReadLine<LineReading>(text, card, out _));
        Assert.Equal(reading, family.Read(card, ordinary));
        Assert.Equal(reading, family.Uncite(citation, card, ordinary));
        Assert.Equal(reading, Grammar.Engine.ReadLine<LineReading>(ordinary, card, out _));
        Assert.Null(family.Read(card, quoted));
        Assert.Null(family.Uncite(citation, card, quoted));
        Assert.Null(Grammar.Engine.ReadLine<LineReading>(quoted, card, out _));

        var scopedOnly = Creature(grant);
        Assert.Null(family.Read(scopedOnly, PrintedLines.Of(scopedOnly)[1]));
        Assert.Null(family.Read(scopedOnly, text));
        var ordinaryTwice = Creature($"{text}\n{text}");
        Assert.Equal(reading, family.Read(ordinaryTwice, text));
        Assert.All(PrintedLines.Of(ordinaryTwice).Skip(1), occurrence => Assert.Equal(reading, family.Read(ordinaryTwice, occurrence)));
    }

    [Theory]
    [InlineData(ExtraLand)]
    [InlineData(LandCountSelection)]
    public void LootReadsItsOwnedLinesBesideAnIdenticalStationContinuation(string text)
    {
        WholeLineFamily family = text == ExtraLand ? new AdditionalLandPlayStaticFamily() : new LandCountCreatureSelectionFamily();
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = $"{text}\nStation\n8+| Flying\n{text}" };
        var lines = PrintedLines.Of(card);
        Assert.Null(family.Read(card, text));
        var reading = Assert.IsType<LineReading>(family.Read(card, lines[1]));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card, lines[1]));
        Assert.Equal(reading, Grammar.Engine.ReadLine<LineReading>(lines[1], card, out _));
        Assert.Null(family.Read(card, lines[^1]));
    }

    [Theory]
    [InlineData("Solved — " + Activation)]
    [InlineData("II — " + Activation)]
    [InlineData("STATION 7+\n" + Activation)]
    [InlineData("Station\n7+ | " + Activation)]
    [InlineData("Choose one —\n• " + Activation + "\n• Draw a card.")]
    [InlineData("Equipped creature has \"Flying.\n" + Activation + "\nVigilance.\"")]
    [InlineData("Draw two cards.")]
    public void ACardBackedAbilityReadRequiresTheWholeOwnedParagraph(string oracle)
    {
        Assert.NotNull(Grammar.Engine.ReadLine<ActivatedAbilityDef>(Activation, Host(Activation), out _));
        Assert.NotNull(Grammar.Engine.Start().Read<ActivatedAbilityDef>(NodeKind.Ability, new Phrase(Activation)));
        Assert.Null(Grammar.Engine.ReadLine<ActivatedAbilityDef>(Activation, Host(oracle), out _));
        Assert.Null(Grammar.Engine.Start(Host(oracle)).Read<ActivatedAbilityDef>(NodeKind.Ability, new Phrase(Activation)));
    }

    [Fact]
    public void QuotedTriggerTextDoesNotBecomeAnAbilityOfTheObjectGrantingIt()
    {
        const string trigger = "Whenever you cast a creature spell, draw a card.";
        var grant = "Equipped creature has “Flying.\n" + trigger + "\nVigilance.”";

        Assert.DoesNotContain(trigger, LineSplitter.OwnAbilityText(grant));
        Assert.Equal(1, LineSplitter.OwnAbilityText(grant + "\n" + trigger).Split('\n').Count(line => line == trigger));

        using var game = new TestGame();
        var equipment = game.Place(game.Alice, "Bone Saw");
        Assert.Empty(OracleTriggeredAbilityBinder.Bind(equipment, Host(grant), game.Alice));
        Assert.Single(OracleTriggeredAbilityBinder.Bind(equipment, Host(grant + "\n" + trigger), game.Alice));
    }

    [Theory]
    [InlineData("“", "”", "“", "”")]
    [InlineData("\"", "\"", "“", "”")]
    [InlineData("“", "”", "\"", "\"")]
    [InlineData("\"", "\"", "\"", "\"")]
    public void NestedQuotesDoNotHideAnIdenticalScopedOccurrence(
        string outerOpen, string outerClose, string innerOpen, string innerClose)
    {
        var family = new AdditionalEntryCountersFamily();
        var reading = Assert.IsType<LineReading>(family.Read(Host(EntryCounters), EntryCounters));
        var citation = family.Cite(reading);
        const string unrelated = "Draw a card.";

        foreach (var restriction in new[] { "", " Activate only as a sorcery." })
        {
            var grant = NestedGrant(EntryCounters, outerOpen, outerClose, innerOpen, innerClose, restriction);
            Assert.Null(family.Read(Host(grant), EntryCounters));
            foreach (var oracle in new[] { EntryCounters + "\n" + grant, grant + "\n" + EntryCounters })
            {
                var card = Host(oracle + "\n" + unrelated);
                Assert.Null(family.Read(card, EntryCounters));
                Assert.Null(family.Uncite(citation, card));
                Assert.Null(Grammar.Engine.ReadLine<LineReading>(EntryCounters, card, out _));

                var lines = PrintedLines.Of(card);
                var owned = Assert.Single(lines, line => line.Text == EntryCounters);
                var quoted = Assert.Single(lines, line => line.Text.StartsWith(EntryCounters + innerClose, StringComparison.Ordinal));
                Assert.Equal(reading, family.Read(card, owned));
                Assert.Equal(reading, Grammar.Engine.ReadLine<LineReading>(owned, card, out _));
                Assert.Equal(reading, family.Uncite(citation, card, owned));
                Assert.Null(family.Read(card, quoted));
                Assert.Null(Grammar.Engine.ReadLine<LineReading>(quoted, card, out _));
                Assert.Null(family.Uncite(citation, card, quoted));
                Assert.NotNull(LineText.UnconditionalParagraph(card, unrelated));
            }
        }
    }

    [Theory]
    [InlineData("“", "”", "“", "”")]
    [InlineData("\"", "\"", "\"", "\"")]
    public void TheTriggerBinderKeepsTheStandaloneCopyOfANestedQuotation(
        string outerOpen, string outerClose, string innerOpen, string innerClose)
    {
        const string trigger = "Whenever you cast a creature spell, draw a card.";
        var grant = NestedGrant(trigger, outerOpen, outerClose, innerOpen, innerClose, " Activate only as a sorcery.");
        using var game = new TestGame();
        var equipment = game.Place(game.Alice, "Bone Saw");
        Assert.Empty(OracleTriggeredAbilityBinder.Bind(equipment, Host(grant), game.Alice));
        Assert.Single(OracleTriggeredAbilityBinder.Bind(equipment, Host(trigger + "\n" + grant), game.Alice));
        Assert.Single(OracleTriggeredAbilityBinder.Bind(equipment, Host(grant + "\n" + trigger), game.Alice));
    }

    private static string NestedGrant(string text, string outerOpen, string outerClose,
        string innerOpen, string innerClose, string restriction) =>
        $"Equipped creature has {outerOpen}{{T}}: Create a 1/1 red Dragon creature token with {innerOpen}Flying\n" +
        text + innerClose + restriction + outerClose;

    [Theory]
    [InlineData("8+|", "Station\n", true)]
    [InlineData("8+ |", "Station\n", true)]
    [InlineData("8+|", "", false)]
    [InlineData("8+ |", "", false)]
    public void ACompactThresholdRetainsTheSameScopeAsASpacedThreshold(string threshold, string header, bool station)
    {
        var family = new AdditionalEntryCountersFamily();
        var card = Host(EntryCounters + "\n" + header + threshold + " Flying\n" + EntryCounters);
        var lines = PrintedLines.Of(card);
        var expected = station ? PrintedParagraphContext.Station : PrintedParagraphContext.NumericThreshold;

        Assert.Equal(expected, lines[^2].Context);
        Assert.Equal(expected, lines[^1].Context);
        Assert.Null(LineText.UnconditionalParagraph(card, "Flying"));
        Assert.Null(family.Read(card, EntryCounters));
        Assert.Null(Grammar.Engine.ReadLine<LineReading>(EntryCounters, card, out _));
        Assert.NotNull(family.Read(card, lines[1]));
        Assert.Null(family.Read(card, lines[^1]));
    }

    [Fact]
    public void MixedScopesRequireTheExactOwnedOccurrence()
    {
        var family = new AdditionalEntryCountersFamily();
        var card = Host(EntryCounters + "\nSolved — " + EntryCounters);
        var lines = PrintedLines.Of(card);
        var reading = Assert.IsType<LineReading>(family.Read(card, lines[1]));
        var citation = family.Cite(reading);

        Assert.Null(family.Read(card, EntryCounters));
        Assert.Null(family.ParametersOf(card, EntryCounters));
        Assert.Null(family.Uncite(citation, card));
        Assert.Null(family.Read(card, lines[2]));
        Assert.Equal(reading, family.Uncite(citation, card, lines[1]));
        Assert.Null(family.Uncite(citation, card, lines[2]));
    }

    [Fact]
    public void AnExactReadingRequiresTheCurrentOccurrenceOfTheSuppliedCard()
    {
        var family = new AdditionalEntryCountersFamily();
        var donor = Host(EntryCounters);
        var own = PrintedLines.Of(donor)[1];
        var reading = Assert.IsType<LineReading>(family.Read(donor, own));
        var citation = family.Cite(reading);
        Assert.Equal(reading, family.Uncite(citation, donor, own));
        Assert.Equal(reading, Grammar.Engine.ReadLine<LineReading>(own, donor, out _));

        var recipient = Host("Flying");
        Refuses(recipient, own);
        Refuses(Host(EntryCounters), own);
        Refuses(recipient, PrintedLines.Of(recipient)[1] with { Text = own.Text, Parts = own.Parts });
        Refuses(donor, own with { Number = 2 });
        Refuses(donor, Assert.Single(LineSplitter.Lines(EntryCounters)));

        donor.OracleText = "Target creature gains “Flying.\n" + EntryCounters + "\nVigilance.”";
        Refuses(donor, own);
        Refuses(donor, PrintedLines.Of(donor)[2] with { Parts = own.Parts });

        void Refuses(CardEntity card, PrintedLine occurrence)
        {
            Assert.Null(family.Read(card, occurrence));
            Assert.Null(family.Uncite(citation, card, occurrence));
            Assert.Null(Grammar.Engine.ReadLine<LineReading>(occurrence, card, out _));
        }
    }

    [Fact]
    public void AFaceActivationRequiresTheCurrentFaceText()
    {
        var faces = new CardEntityFace[]
        {
            new("Front", TypeLine: "Artifact", OracleText: "Flying"),
            new("Back", TypeLine: "Artifact", OracleText: Activation),
        };
        var card = new CardEntity { Name = "Front // Back", TypeLine = "Artifact // Artifact", Faces = faces };
        var occurrence = PrintedLines.Of(card)[2];
        Assert.Equal("Back", occurrence.Face);
        Assert.NotNull(Grammar.Engine.ReadLine<ActivatedAbilityDef>(occurrence, card, out var session));
        Assert.Equal("Back", session.Card?.Name);

        faces[1] = faces[1] with { OracleText = "Vigilance" };
        Assert.Null(Grammar.Engine.ReadLine<ActivatedAbilityDef>(occurrence, card, out _));
        Assert.Null(Grammar.Engine.Start(card).ReadOccurrence<ActivatedAbilityDef>(occurrence, card));
    }

    [Fact]
    public void TheLegacyTriggerScanLeavesModalBulletsToTheirModeChoice()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Charming Prince");
        var prince = EmbeddedCardRepository.Shared.GetByName("Charming Prince")!;
        var trigger = Assert.Single(OracleTriggeredAbilityBinder.Bind(source, prince, game.Alice));
        var modes = Assert.IsType<EffectDef.Modal>(trigger.Definition?.Effect);
        Assert.Equal(3, modes.Modes.Count);
        Assert.IsType<EffectDef.LibraryLook>(modes.Modes[0].Effect);
        Assert.IsType<EffectDef.GainLife>(modes.Modes[1].Effect);
        Assert.Contains("Exile", modes.Modes[2].Text);

        const string upkeep = "At the beginning of your upkeep, draw a card.";
        var modal = "When this creature enters, choose one —\n• " + upkeep + "\n• Scry 2.";
        Assert.Empty(OracleTriggeredAbilityBinder.Bind(source, Host(modal), game.Alice));
        Assert.Single(OracleTriggeredAbilityBinder.Bind(source, Host(modal + "\n" + upkeep), game.Alice));
        Assert.Single(OracleTriggeredAbilityBinder.Bind(source, Host(upkeep + "\n" + modal), game.Alice));
    }

    [Fact]
    public void IdenticalPrintedKeywordOccurrencesRetainTheirOwnReadings()
    {
        var family = new CombatKeywordFamily();
        var card = new CardEntity { Name = "Scope Fixture", TypeLine = "Creature — Bird", OracleText = "Flying\nFlying" };
        var readings = PrintedLines.Of(card).Skip(1).Select(printed => family.Read(card, printed)).ToArray();
        var reading = Assert.IsType<LineReading>(family.Read(card, "Flying"));

        Assert.Equal(2, readings.Length);
        Assert.All(readings, value => Assert.Equal(reading, value));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
    }

    [Theory]
    [InlineData("Enchantment — Class", "{1}: Level 2\n", 2)]
    [InlineData("Enchantment — Case", "Solved — ", 1)]
    public void ASectionActivationIsReadOnlyByItsMaterializer(string type, string prefix, int number)
    {
        var card = new CardEntity
        {
            Name = "Scope Fixture",
            TypeLine = type,
            OracleText = prefix + Activation,
        };
        var ability = PrintedLines.Of(card)[number];

        Assert.Null(Grammar.Engine.ReadLine<ActivatedAbilityDef>(Activation, card, out _));
        Assert.Null(Grammar.Engine.ReadLine<ActivatedAbilityDef>(ability, card, out _));
        Assert.NotNull(Grammar.Engine.ReadClassOrCaseActivation(ability, card));
        Assert.Null(Grammar.Engine.ReadClassOrCaseActivation(ability, Host("Flying")));
        Assert.Null(Grammar.Engine.ReadClassOrCaseActivation(ability with { Text = prefix + "{T}: draw two cards." }, card));
        card.OracleText = "Flying";
        Assert.Null(Grammar.Engine.ReadClassOrCaseActivation(ability, card));
    }

    [Fact]
    public void GenerationRefusesTheScopedLineEvenWithAPermissiveReader()
    {
        const string text = "Flying";
        var reader = new PermissiveFamily();
        var positive = WriterTestKit.Row("Scope Fixture", text: text);
        Assert.NotNull(DefinitionGenerator.Generate(positive, [reader]).Card);

        var scoped = WriterTestKit.Row("Scope Fixture", text: text + "\nSolved — " + text);
        var result = DefinitionGenerator.Generate(scoped, [reader]);
        Assert.Null(result.Card);
        Assert.Equal(["line 2 is not read whole by any family"], result.Refusals);
    }

    private sealed class PermissiveFamily() : WholeLineFamily("scope-fixture", "CR 113.2c")
    {
        protected override LineReading ReadLine(string text, CardEntity? card) => new(Name, text);
        protected override string PrintLine(LineReading reading) => reading.Parameters;
        public override Seq<AbilityDef>? Define(LineReading reading) => Seq.Of<AbilityDef>(new AbilityDef.Keyword("Flying"));
    }

    public static TheoryData<string, string, string> ScopedParagraphs()
    {
        var cases = new TheoryData<string, string, string>();
        foreach (var text in new[] { EntryCounters, GroupKeyword, UpkeepExile })
        {
            cases.Add("station threshold", text, "7+ | This permanent is a creature.\n" + text);
            cases.Add("station section", text, "STATION 7+\n" + text);
            cases.Add("text on a station threshold", text, "7+ | " + text);
            cases.Add("curly quotation", text, "Target creature gains “Flying.\n" + text + "\nVigilance.”");
            cases.Add("straight quotation", text, "Target creature gains \"Flying.\n" + text + "\nVigilance.\"");
            cases.Add("inline quotation", text, "Target creature gains “" + text + "”");
            cases.Add("closing quotation", text, "Target creature gains “Flying.\n" + text + "”");
            cases.Add("closing straight quotation before an instruction", text,
                "{T}: This creature gains \"Flying.\n" + text + "\" Activate only as a sorcery.");
            cases.Add("closing curly quotation before an instruction", text,
                "{T}: This creature gains “Flying.\n" + text + "” Activate only as a sorcery.");
            cases.Add("modal bullet", text, "Choose one —\n• " + text + "\n• Draw a card.");
            cases.Add("mode cost", text, "+ {2} — " + text);
            cases.Add("mode cost in a modal paragraph", text, "Choose one —\n• + {2} — " + text + "\n• Draw a card.");
            cases.Add("Case", text, "Solved — " + text);
            cases.Add("Saga", text, "II, III — " + text);
        }
        return cases;
    }

    [Theory]
    [InlineData(EntryCounters)]
    [InlineData(GroupKeyword)]
    [InlineData(UpkeepExile)]
    public void AStandaloneParagraphHasOneOccurrenceAndRepeatedParagraphsKeepTheirNumbers(string text)
    {
        var card = Host(text);
        Assert.Equal(1, LineText.UnconditionalParagraph(card, text)?.Number);
        Assert.Null(LineText.UnconditionalParagraph(Host("Draw a card."), text));

        card.OracleText = text + "\n" + text;
        Assert.Equal([1, 2], PrintedLines.Of(card).Where(line => line.Text == text).Select(line => line.Number));
        Assert.NotNull(LineText.UnconditionalParagraph(card, text));
    }

    [Theory]
    [MemberData(nameof(ScopedParagraphs))]
    public void DetachedOrAmbiguousTextCannotEstablishAnUnconditionalOccurrence(string scope, string text, string scoped)
    {
        Assert.Null(LineText.UnconditionalParagraph(Host(scoped), text));
        Assert.True(LineText.UnconditionalParagraph(Host(text + "\n" + scoped), text) is null, scope);
        Assert.True(LineText.UnconditionalParagraph(Host(scoped + "\n" + text), text) is null, scope);
    }

    [Fact]
    public void TheEntryCounterReaderUsesTheVerifiedPrintedOccurrence()
    {
        var family = new AdditionalEntryCountersFamily();
        Assert.NotNull(family.Read(Host(EntryCounters), EntryCounters));
        Assert.Null(family.Read(Host(EntryCounters + "\nSolved — " + EntryCounters), EntryCounters));
        Assert.Null(family.Read(Host("Target creature gains “Flying.\n" + EntryCounters + "\nVigilance.”"), EntryCounters));
        Assert.Null(family.Read(Host(EntryCounters + "\n{T}: This creature gains “Flying.\n" + EntryCounters +
            "” Activate only as a sorcery."), EntryCounters));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextOnlyGrammarCannotClaimAnAbilityThatAlsoAppearsAsAMode(bool modalFirst)
    {
        var modal = "Choose one —\n• " + EntryCounters + "\n• Draw a card.";
        var card = Host(modalFirst ? modal + "\n" + EntryCounters : EntryCounters + "\n" + modal);

        Assert.Null(Grammar.Engine.ReadLine<LineReading>(EntryCounters, card, out _));
        var standalone = Assert.Single(PrintedLines.Of(card), line => line.RecordText == EntryCounters);
        var reading = Grammar.Engine.ReadLine<LineReading>(standalone, card, out _);
        Assert.Equal(new AdditionalEntryCountersFamily().Read(Host(EntryCounters), EntryCounters), reading);
        Assert.NotNull(reading);
    }

    [Fact]
    public void AnUnrelatedClosedQuotationCanPrecedeAnOrdinaryParagraph()
    {
        var card = Host("{T}: This creature gains “Flying.\nVigilance.” Activate only as a sorcery.\n" + GroupKeyword);
        var lines = PrintedLines.Of(card);
        Assert.Equal("Vigilance.” Activate only as a sorcery.", lines[2].Text);
        Assert.Equal(PrintedParagraphContext.Quotation, lines[2].Context);
        Assert.Equal(PrintedParagraphContext.None, lines[3].Context);
        Assert.Equal(3, LineText.UnconditionalParagraph(card, GroupKeyword)?.Number);
    }

    [Fact]
    public void ADieRollResultDoesNotBecomeAStationSection()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Diviner's Portent")!;
        var highRoll = Assert.Single(PrintedLines.Of(card), line => line.Text.StartsWith("15+ | ", StringComparison.Ordinal));
        Assert.Equal(PrintedParagraphContext.NumericThreshold, highRoll.Context);
        Assert.Null(LineText.UnconditionalParagraph(card, highRoll.RecordText));

        var station = Host("Station\n8+ | Flying.\n" + GroupKeyword);
        var lines = PrintedLines.Of(station);
        Assert.Equal(PrintedParagraphContext.None, lines[1].Context);
        Assert.Equal(PrintedParagraphContext.Station, lines[2].Context);
        Assert.Equal(PrintedParagraphContext.Station, lines[3].Context);
        Assert.Null(LineText.UnconditionalParagraph(station, GroupKeyword));
    }

    [Fact]
    public void EachModeKeepsItsContextAndAStationMarkerInsideAQuoteStaysInsideIt()
    {
        var card = Host("Target creature gains “Choose one —\n• STATION 7+\n• Draw a card.”\n" + GroupKeyword);
        var lines = PrintedLines.Of(card);
        var modal = lines[1];
        Assert.True(modal.IsModal);
        Assert.Equal([SectionKind.None, SectionKind.Mode, SectionKind.Mode], modal.Parts.Select(part => part.Section.Kind));
        Assert.Equal([PrintedParagraphContext.None, PrintedParagraphContext.Quotation, PrintedParagraphContext.Quotation],
            modal.Parts.Select(part => part.Context));
        Assert.Equal(PrintedParagraphContext.None, lines[2].Context);
        Assert.Equal(2, LineText.UnconditionalParagraph(card, GroupKeyword)?.Number);
    }

    [Fact]
    public void AStationContinuationCanAlsoBelongToAQuotation()
    {
        var card = Host("STATION 7+\nTarget creature gains “Flying.\n" + GroupKeyword + "”\nDraw a card.");
        var lines = PrintedLines.Of(card);
        Assert.Equal([1, 2, 3, 4], lines.Skip(1).Select(line => line.Number));
        Assert.Equal(PrintedParagraphContext.Station, lines[2].Context);
        Assert.Equal(PrintedParagraphContext.Station | PrintedParagraphContext.Quotation, lines[3].Context);
        Assert.Equal(PrintedParagraphContext.Station, lines[4].Context);
        Assert.All(lines.Skip(1), line => Assert.Equal(SectionKind.None, line.Section.Kind));
    }

    [Theory]
    [InlineData("LEVEL 2-3", "", false, SectionKind.None, "")]
    [InlineData("LEVEL 2+", "LEVEL 1-2\n", false, SectionKind.LevelBand, "1-2")]
    [InlineData("{G}: Level 3", "{G}: Level 2\n", true, SectionKind.ClassLevel, "2")]
    public void AQuotedSectionDoesNotChangeTheSourcesSection(string quoted, string before, bool isClass,
        SectionKind kind, string label)
    {
        var lines = LineSplitter.Lines(before + $"Target creature gains “Flying.\n{quoted}\nVigilance.”\nWard {{2}}", isClass);
        Assert.Equal(PrintedParagraphContext.Quotation, lines[^3].Context);
        Assert.Equal(PrintedParagraphContext.None, lines[^1].Context);
        Assert.Equal(new LineSection(kind, label), lines[^1].Section);
    }

    [Theory]
    [InlineData("STATION 7+\n")]
    [InlineData("Target creature gains “Flying.\n")]
    public void StationAndQuotationContextCannotCrossFromOneFaceToAnother(string frontPrefix)
    {
        var card = new CardEntity
        {
            Name = "Front // Back",
            TypeLine = "Artifact // Enchantment",
            Faces =
            [
                new("Front", TypeLine: "Artifact", OracleText: frontPrefix + GroupKeyword),
                new("Back", TypeLine: "Enchantment", OracleText: GroupKeyword),
            ],
        };

        var lines = PrintedLines.Of(card).Where(line => line.Text == GroupKeyword).ToArray();
        Assert.Equal(["Front", "Back"], lines.Select(line => line.Face));
        Assert.Equal([2, 3], lines.Select(line => line.Number));
        Assert.Null(LineText.UnconditionalParagraph(card, lines[0].RecordText));
        Assert.Equal(3, LineText.UnconditionalParagraph(card, lines[1].RecordText)?.Number);
        Assert.Null(LineText.UnconditionalParagraph(card, GroupKeyword));
    }

    private static CardEntity Host(string oracle) => new() { Name = "Fixture", TypeLine = "Artifact", OracleText = oracle };
}
