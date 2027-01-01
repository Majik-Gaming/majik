using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardText;

[Trait("Category", "Guard")]
public sealed class GeneratedSourceReviewGuardTests(ITestOutputHelper output)
{
    private static string DeclaredSource(CardEntity row) => DefinitionSource.Write(WriterTestKit.Written(row) with
    {
        Definition = RequiredCard.Definition(row.Name),
    });

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public void GeneratedDefinitionsContainOnlyBuilderData()
    {
        var entries = GeneratedCardInventory.Entries;
        Assert.NotEmpty(entries);
        foreach (var entry in entries)
            Assert.Empty(GeneratedDataReview.Problems(WriterTestKit.Pool(entry.Name), entry.Declaration));
    }

    [Theory]
    [InlineData("Bestial Menace")]
    [InlineData("Farmer Cotton")]
    public void AGroupedCreationKeepsItsPunctuationAsBuilderData(string name)
    {
        var row = WriterTestKit.Pool(name);
        var fresh = WriterTestKit.Written(row);
        var decoded = DefinitionText.Read(DefinitionText.Write(fresh.ClassName, fresh.Definition), fresh.ClassName, name);

        Assert.Equal(fresh.Definition, decoded);
        Assert.Empty(GeneratedDataReview.Problems(row, decoded));
    }

    [Fact]
    public void AGrantedTriggerNamesItsOwnCreatureInStoredData()
    {
        var row = WriterTestKit.Pool("Retaliation");
        var fresh = WriterTestKit.Written(row);
        var text = System.Text.Encoding.UTF8.GetString(DefinitionText.Write(fresh.ClassName, fresh.Definition));
        var edited = text.Replace("\"printedReference\": \"this creature\"", "\"printedReference\": \"this land\"", StringComparison.Ordinal);
        var decoded = DefinitionText.Read(System.Text.Encoding.UTF8.GetBytes(edited), fresh.ClassName, row.Name);

        Assert.Empty(GeneratedDataReview.Problems(row, fresh.Definition));
        Assert.Collection(GeneratedDataReview.Problems(row, decoded),
            error => Assert.Contains("BlockChange.PrintedReference", error, StringComparison.Ordinal),
            error => Assert.Contains("ThisObject.PrintedReference", error, StringComparison.Ordinal));
    }

    [Fact]
    public void ACounterGroupKeepsOnlyItsPrintedName()
    {
        var row = WriterTestKit.Pool("Charmed Stray");
        var fresh = WriterTestKit.Written(row);
        var decoded = DefinitionText.Read(DefinitionText.Write(fresh.ClassName, fresh.Definition), fresh.ClassName, row.Name);

        Assert.Empty(GeneratedDataReview.Problems(row, decoded));
        Assert.False(GeneratedBuilderLiterals.IsPrintedFilterName(row, "Other Cat"));
    }

    [Fact]
    public void AZoneKeywordKeepsOnlyItsPrintedCost()
    {
        var row = WriterTestKit.Pool("Bannerhide Krushok");
        var fresh = WriterTestKit.Written(row);
        var original = fresh.Definition.Faces[0];
        var edited = original.Abilities.Select(ability =>
            ability is ZoneKeywordDef { Marker.Name: "Reinforce" } keyword ? keyword with { Parameter = "2—{2}{G}" } : ability);
        var face = new FaceDef(original.Printed, new(edited), original.Spell);
        var authored = new CardDefinition(row.Name, fresh.Definition.Layout, Seq.Of(face));

        Assert.Empty(GeneratedDataReview.Problems(row, fresh.Definition));
        Assert.Contains("ZoneKeywordDef.Parameter", Assert.Single(GeneratedDataReview.Problems(row, authored)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Skewer the Critics", "\"mana\": \"{R}\"", "\"mana\": \"{1}{R}\"")]
    [InlineData("Endurance", "\"color\": \"Green\"", "\"color\": \"Blue\"")]
    public void AKeywordPriceKeepsOnlyItsPrintedCost(string name, string printed, string changed)
    {
        var row = WriterTestKit.Pool(name);
        var fresh = WriterTestKit.Written(row);
        var text = System.Text.Encoding.UTF8.GetString(DefinitionText.Write(fresh.ClassName, fresh.Definition));
        var edited = text.Replace(printed, changed, StringComparison.Ordinal);
        Assert.NotEqual(text, edited);
        var decoded = DefinitionText.Read(System.Text.Encoding.UTF8.GetBytes(edited), fresh.ClassName, row.Name);

        Assert.Empty(GeneratedDataReview.Problems(row, fresh.Definition));
        Assert.Contains("PrintedAlternativeCostSpec.Words",
            Assert.Single(GeneratedDataReview.Problems(row, decoded)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Flying")]
    [InlineData("CR 702.9: flying")]
    public void DataRejectsTextInTheStoredOracleField(string text)
    {
        var row = WriterTestKit.Row("Zz Fixture Bird", text: "Flying");
        var fresh = WriterTestKit.Written(row);
        var original = fresh.Definition.Faces[0];
        var face = new FaceDef(original.Printed with { OracleText = text }, original.Abilities, original.Spell);
        var authored = new CardDefinition(row.Name, fresh.Definition.Layout, Seq.Of(face));
        var decoded = DefinitionText.Read(DefinitionText.Write(fresh.ClassName, authored), fresh.ClassName, row.Name);

        Assert.Contains("PrintedFace.OracleText", Assert.Single(GeneratedDataReview.Problems(row, decoded)), StringComparison.Ordinal);
    }

    [Fact]
    public void DataRejectsATokenNameTheCardDoesNotState()
    {
        var row = WriterTestKit.Pool("Verix Bladewing");
        var fresh = WriterTestKit.Written(row);
        var text = System.Text.Encoding.UTF8.GetString(DefinitionText.Write(fresh.ClassName, fresh.Definition));
        var edited = text.Replace("Karox Bladewing", "Flying", StringComparison.Ordinal);
        Assert.NotEqual(text, edited);
        var decoded = DefinitionText.Read(System.Text.Encoding.UTF8.GetBytes(edited), fresh.ClassName, row.Name);

        Assert.Contains("CreateCreatureTokens.Named", Assert.Single(GeneratedDataReview.Problems(row, decoded)), StringComparison.Ordinal);
    }

    [Fact]
    public void DataRejectsAnOrdinaryChargeThresholdOnAStationCard()
    {
        var row = WriterTestKit.Pool("Galvanizing Sawship");
        var authored = CardDefinition.Artifact(row.Name, "{1}")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)))
                { If = new ConditionDef.SelfHasFewerCounters(CounterType.Charge, 3) }).Build();
        var key = DefinitionGenerator.ClassName(row.Name);
        var decoded = DefinitionText.Read(DefinitionText.Write(key, authored), key, row.Name);

        Assert.Contains("use StationSymbolDef", Assert.Single(GeneratedDataReview.Problems(row, decoded)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("// Flying", "comment")]
    [InlineData("/* Reminder text. */", "comment")]
    [InlineData("var line = \"Flying\";", "string")]
    [InlineData("definition.WithKeyword(\"When this creature enters, draw a card.\");", "string")]
    [InlineData("definition.WithKeyword(\"Hexproof from a whole sentence.\");", "string")]
    [InlineData("EffectDef.Grant(who, \"This creature gains flying until end of turn.\");", "string")]
    [InlineData("EffectDef.Grant(who, \"Protection from red until end of turn.\");", "string")]
    [InlineData("var line = $\"Flying {answer}\";", "interpolated string")]
    [InlineData("definition.WithAbility(new EquipDef(\"Equip {1}\"));", "string")]
    [InlineData("new CostDef.Sacrifice(filter, 1, \"a creature you control with power 2 or less\");", "string")]
    [InlineData("ObjectFilter.HasKeyword(\"Flying and a whole sentence.\");", "string")]
    [InlineData("new TriggerDef.EntersSelf(\"When this creature enters\");", "string")]
    [InlineData("new Affected.ThisObject(\"this creature gets +1/+1\");", "string")]
    [InlineData("new ConditionDef.SelfHasFewerCounters(kind, 3, \"this artifact has fewer than three counters\");", "string")]
    [InlineData("new QuantityDef.SourceCounters(CounterType.Muster, \"for each muster counter on this enchantment\");", "string")]
    [InlineData("new EffectDef.ReturnSelfToOwnersHand(\"return this enchantment to its owner's hand\");", "string")]
    [InlineData("new EffectDef.AttachSource(\"attach it to target creature you control\", bearer);", "string")]
    [InlineData("new EffectDef.DealDamage(who, amount) { PrintedSource = \"this creature deals 3 damage\" };", "string")]
    [InlineData("new EffectDef.Exile(who) { UntilSourceLeaves = \"this creature leaves the battlefield\" };", "string")]
    [InlineData("new Other(who) { UntilSourceLeaves = \"this creature\" };", "string")]
    [InlineData("new AbilityDef.Keyword(\"Flying until end of turn.\");", "string")]
    [InlineData("new ProtectionGrantDef(\"Protection from white and from black.\");", "string")]
    [InlineData("new ProtectionGrantDef(\"white and from black\");", "string")]
    [InlineData("new GraveyardCreatureKeywordGrantDef(CardSubtype.Mountain, \"haste until end of turn\");", "string")]
    [InlineData("new EffectDef.BecomeForm(CardName) { Keywords = Seq.Of(\"Flying until end of turn\") };", "string")]
    [InlineData("new EffectDef.BecomeForm(\"this creature becomes a Dragon\") { Keywords = Seq.Of(\"Flying\") };", "string")]
    [InlineData("new TriggeredAbilityDef(when, effect) { Word = \"Draw a card.\" };", "string")]
    [InlineData("ObjectFilter.HasKeyword(\"flying or reach\");", "string")]
    [InlineData("new TriggeredAbilityDef(when, effect) { Word = \"Draw a card\" };", "string")]
    [InlineData("new ActivatedAbilityDef(costs, targets, effect, timing, \"Draw a card\");", "string")]
    [InlineData("new Other { Word = \"Landfall\" };", "string")]
    [InlineData("new TriggerDef.EntersSelf(\"this turn\");", "string")]
    [InlineData("new TriggerDef.YourStep(\"this creature\");", "string")]
    [InlineData("new TriggerDef.ObjectEnters(player, filter, PrintedReference: \"this creature enters\");", "string")]
    [InlineData("new TriggerDef.ObjectEnters(player, \"this creature\");", "string")]
    [InlineData("new Affected.ThisObject(\"this way\");", "string")]
    [InlineData("new CostDef.TapPermanents(1, \"creature you control gets +1/+1\");", "string")]
    [InlineData("CostDef.TapPermanents.ChosenX(\"Myr you control gets +1/+1\");", "string")]
    [InlineData("new CostDef.RemoveCounters(kind, 1, \"this artifact: Draw a card.\");", "string")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, Seq.Of(\"Flying until end of turn.\"));", "string")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, Seq.Of(\"Flying\"), keywords);", "string")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, keywords, Subtypes: Seq.Of(\"Flying\"));", "string")]
    [InlineData("new Other(count, 5, 5, color, subtypes, Seq.Of(\"Flying\"));", "string")]
    public void RulesTextIsRejectedEvenIfTheWriterEmitsIt(string source, string kind) =>
        Assert.Contains(UnexpectedText(source), issue => issue.Contains(kind, StringComparison.Ordinal));

    [Theory]
    [InlineData("new TriggerDef.EntersSelf(Unrelated: \"this creature\");")]
    [InlineData("new AbilityDef.Keyword(Unrelated: \"Flying\");")]
    [InlineData("new ProtectionGrantDef(unrelated: \"white\");")]
    [InlineData("new EffectDef.BecomeForm(CardName) { Other = Seq.Of(\"Flying\") };")]
    [InlineData("new Other.BecomeForm(CardName) { Keywords = Seq.Of(\"Flying\") };")]
    [InlineData("ObjectFilter.HasKeyword(unrelated: \"flying\");")]
    [InlineData("Other.WithKeyword(\"Flying\");")]
    [InlineData("Other.WithStationSymbol(3, null, static s => s.WithKeyword(\"Flying\"));")]
    [InlineData("CardDefinition.Artifact(CardName, \"{2}\").WithStationSymbol(3, null, s => other.WithKeyword(\"Flying\"));")]
    [InlineData("Other.Target(\"target creature\");")]
    [InlineData("EffectDef.Grant(affected, unrelated: \"Flying\");")]
    [InlineData("ObjectFilter.HasKeyword<string>(\"flying\");")]
    [InlineData("new AbilityDef.Keyword(\"Flying\"u8);")]
    [InlineData("CardDefinition.Creature(CardName, \"{2}\", 2, 2).Activated(static costs => costs.Target(\"target creature\"), static _ => { }, effect);")]
    [InlineData("CardDefinition.Creature(CardName, \"{2}\", 2, 2).WithKeyword(value: 2, \"Bushido\");")]
    [InlineData("new Other.EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, Seq.Of(\"Flying\"));")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, Keywords: subtypes, Keywords: Seq.Of(\"Flying\"));")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, Keywords: Seq.Of<CardSubtype>(\"Flying\"));")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, Keywords: Seq.Of(unrelated: \"Flying\"));")]
    [InlineData("new CopyExceptionsDef(Name: \"Flying\");")]
    [InlineData("new CopyExceptionsDef(AddSubtypes: Seq.Of(\"Flying\"));")]
    [InlineData("new Other.CopyExceptionsDef(AddKeywords: Seq.Of(\"Flying\"));")]
    [InlineData("new EffectDef.AnimateSelf(2, 2, Seq.Of(\"Flying\"), default, default, default, false);")]
    [InlineData("new EffectDef.AnimateSelf(2, 2, default, default, Seq.Of(Other.Of(\"Flying\")), default, false);")]
    public void AValidSpellingCannotFillAnUndeclaredDestination(string source) =>
        Assert.Contains(UnexpectedText(source), issue => issue.Contains("unexpected string", StringComparison.Ordinal));

    // CR 111.3, 201.5: "this token" names the object only inside an ability the token is created with.
    [Theory]
    [InlineData("new Affected.ThisObject(\"This token\");")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, keywords) { Other = Seq.Of(new Affected.ThisObject(\"This token\")) };")]
    [InlineData("new Other(count) { Abilities = Seq.Of(new Affected.ThisObject(\"This token\")) };")]
    [InlineData("new Other.EffectDef.CreateCreatureTokens(count) { Abilities = Seq.Of(new Affected.ThisObject(\"This token\")) };")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, keywords) { Abilities = Seq.Of(new Affected.ThisObject(\"This token gets +1/+0\")) };")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, keywords) { Abilities = Seq.Of(new Affected.ThisObject(\"This creature\")) };")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, keywords) { Abilities = Seq.Of(new AbilityDef.Keyword(\"This token\")) };")]
    public void ThisTokenOutsideATokensOwnAbilityIsRejected(string source) =>
        Assert.Contains(UnexpectedText(source), issue => issue.Contains("unexpected string", StringComparison.Ordinal));

    [Fact]
    public void ThisTokenInsideATokensOwnAbilityIsBuilderData() =>
        Assert.Empty(UnexpectedText("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, keywords) "
            + "{ Abilities = Seq.Of(new Affected.ThisObject(\"This token\")) };"));

    [Theory]
    [InlineData("Redwing", true)]
    [InlineData("Wrongwing", false)]
    [InlineData("Another Bird", false)]
    public void ANamedTokensOwnAbilityCanReferToItsPrintedName(string subject, bool valid)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Falcon, Winged Wonder");
        var source = "new EffectDef.CreateCreatureTokens(count, 1, 1, color, subtypes, keywords) "
            + $"{{ Named = \"Redwing\", Abilities = Seq.Of(new TriggerDef.AttacksSelf(\"{subject}\")) }};";
        var problems = UnexpectedText(source, row);
        Assert.Equal(valid, !problems.Any());
    }

    // CR 201.5a: "this creature" inside the ability an attached permanent gives names the object it is attached to.
    private const string Granted = "ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.Abilities("
        + "AbilityChange.Add(new TriggeredAbilityDef(new TriggerDef.AttacksSelf(\"this creature\"), effect))));";

    [Fact]
    public void ABearerReferenceInsideAnAttachedGrantIsBuilderData() =>
        Assert.Empty(UnexpectedText(Granted, WriterTestKit.Row("Zz Fixture", "Enchantment — Aura")));

    [Theory]
    [InlineData("Selector.AttachedTo", "Selector.Self")]
    [InlineData("AbilityChange.Add", "AbilityChange.Other")]
    [InlineData("this creature", "this land")]
    [InlineData("ContinuousEffectDef.Of", "Other.Of")]
    public void ABearerReferenceOutsideAnAttachedGrantIsRejected(string written, string invalid) =>
        Assert.Contains(UnexpectedText(Granted.Replace(written, invalid, StringComparison.Ordinal),
                WriterTestKit.Row("Zz Fixture", "Enchantment — Aura")),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));

    [Theory]
    [InlineData(CombatAbilities.Unblockable)]
    [InlineData(CombatAbilities.CantBlock)]
    [InlineData(CombatAbilities.CanBlockOnlyFlying)]
    public void IntrinsicBlockingMarkersAreBuilderData(string marker) =>
        Assert.Empty(UnexpectedText($"CardDefinition.Creature(CardName, \"{{2}}\", 2, 2).WithKeyword(\"{marker}\");"));

    [Theory]
    [InlineData("an artifact")]
    [InlineData("an artifact or land")]
    [InlineData("an artifact or creature")]
    [InlineData("a permanent")]
    [InlineData("another creature")]
    [InlineData("another creature or planeswalker")]
    [InlineData("another creature or token")]
    [InlineData("a creature with defender")]
    public void TheNounOfASacrificeCostIsBuilderData(string noun) =>
        Assert.Empty(UnexpectedText($"new CostDef.Sacrifice(filter, 1, \"{noun}\");"));

    /// <summary>Near misses of a noun: words the cost grammar does not read back as the noun of one permanent.</summary>
    [Theory]
    [InlineData("creature")]
    [InlineData("An artifact")]
    [InlineData("two creature")]
    [InlineData("eleven creatures")]
    [InlineData("X creatures")]
    [InlineData("this creature")]
    [InlineData("target creature")]
    [InlineData("an artifact and a land")]
    [InlineData("an artifact, a land")]
    [InlineData("an artifact: Draw a card")]
    [InlineData("an artifact. Draw a card")]
    [InlineData("a creature until end of turn")]
    [InlineData("a frobnicator")]
    [InlineData("a creature ")]
    public void ANearMissOfASacrificeNounIsRefused(string noun) =>
        Assert.NotEmpty(UnexpectedText($"new CostDef.Sacrifice(filter, 1, \"{noun}\");"));

    [Fact]
    public void TheNounOfATapCostIsBuilderData() =>
        Assert.Empty(UnexpectedText("new CostDef.TapPermanents(2, \"artifacts and/or creatures\");"));

    [Fact]
    public void TheNounOfATapCostWithAChosenNumberIsBuilderData() =>
        Assert.Empty(UnexpectedText("CostDef.TapPermanents.ChosenX(\"Myr\");"));

    [Theory]
    [InlineData("Creature — Bird", "new TriggerDef.AttacksSelf(\"this creature\");")]
    [InlineData("Creature — Bird", "new TriggerDef.AttacksOrBlocksSelf(\"this creature\");")]
    [InlineData("Creature — Bird", "new global::Majik.Core.Definitions.TriggerDef.EntersSelf(PrintedReference: \"this creature\");")]
    [InlineData("Land — Forest", "new Affected.ThisObject(PrintedReference: \"this land\");")]
    [InlineData("Creature — Bird", "new DurationDef.Conditional(sourceWords: \"this creature\", conditions: conditions);")]
    [InlineData("Artifact — Vehicle", "new TriggerDef.AttacksSelf(\"this Vehicle\");")]
    [InlineData("Creature — Bird", "new EffectDef.DealDamage(who, amount) { PrintedSource = \"this creature\" };")]
    [InlineData("Creature — Bird", "new EffectDef.DealDamage(who, amount) { PrintedSource = \"it\" };")]
    [InlineData("Artifact", "new EffectDef.Exile(who) { UntilSourceLeaves = \"this artifact\" };")]
    [InlineData("Creature — Bird", "new EffectDef.Exile(who) { UntilSourceLeaves = \"it\" };")]
    [InlineData("Enchantment", "new EffectDef.ReturnSelfToOwnersHand(PrintedReference: \"this enchantment\");")]
    [InlineData("Artifact — Equipment", "new EffectDef.AttachSource(\"it\", new Affected.TriggeringPermanent(\"that creature\"));")]
    [InlineData("Creature — Bird", "new TriggerDef.ObjectEnters(PrintedReference: \"this creature\", Whose: player, What: filter, OrSelf: true);")]
    [InlineData("Creature — Bird", "new TriggerDef.ObjectEnters(player, filter, true, true, false, \"this creature\");")]
    [InlineData("Creature — Bird", "new TriggerDef.ObjectLeaves(PrintedReference: \"this creature\", Whose: player, What: filter, To: to);")]
    [InlineData("Creature — Bird", "new Affected.ThisObject(PrintedReference: \"it\");")]
    [InlineData("Creature — Bird", "new Affected.ThisObject(PrintedReference: \"he\");")]
    [InlineData("Enchantment", "new QuantityDef.SourceCounters(CounterType.Rally, \"it\");")]
    [InlineData("Enchantment", "new QuantityDef.SourceCounters(CounterType.Muster, \"this enchantment\");")]
    [InlineData("Artifact", "new ConditionDef.SelfHasFewerCounters(kind, 3, \"this artifact\");")]
    [InlineData("Creature — Bird", "new EffectDef.BecomeForm(\"this creature\") { Keywords = Seq.Of(\"Flying\") };")]
    [InlineData("Creature — Bird", "new EffectDef.BecomeForm(PrintedReference: \"this creature\") { Subtypes = Seq.Of(CardSubtype.Dragon), Keywords = Seq.Of(\"Flying\") };")]
    public void ASourceReferenceIsBuilderDataForTheRightCard(string typeLine, string source) =>
        Assert.Empty(UnexpectedText(source, WriterTestKit.Row("Zz Fixture", typeLine)));

    [Theory]
    [InlineData("new TriggerDef.EntersSelf(PrintedReference: \"this Artifact\");")]
    [InlineData("new TriggerDef.EntersSelf(PrintedReference: \"this Vehicle\");")]
    [InlineData("new TriggerDef.EntersSelf(PrintedReference: \"Zz Other Card\");")]
    [InlineData("new EffectDef.DealDamage(who, amount) { PrintedSource = \"this land\" };")]
    [InlineData("new EffectDef.Exile(who) { UntilSourceLeaves = \"this land\" };")]
    [InlineData("new EffectDef.ReturnSelfToOwnersHand(\"this enchantment\");")]
    [InlineData("new QuantityDef.SourceCounters(CounterType.Muster, \"this enchantment\");")]
    [InlineData("new EffectDef.BecomeForm(\"this land\");")]
    public void ASourceReferenceIsCheckedAgainstTheCardsOwnNameAndTypes(string source) =>
        Assert.Contains(UnexpectedText(source, WriterTestKit.Row("Zz Fixture")), issue => issue.Contains("unexpected string", StringComparison.Ordinal));

    [Fact]
    public void ASearchOperandMustBeTheNameInThePrintedSearch()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Captain Kirk, Boldly Going")!;
        const string search = """new EffectDef.SearchForLands(ObjectFilter.Named("Starship Enterprise"), FoundLandsGo.IntoYourHand);""";
        Assert.Empty(UnexpectedText(search, row));
        Assert.NotEmpty(UnexpectedText(search.Replace("Starship Enterprise", "Command Tower", StringComparison.Ordinal), row));
        Assert.NotEmpty(UnexpectedText("""ObjectFilter.Named("Starship Enterprise");""", row));
    }

    [Theory]
    [InlineData("new AbilityDef.Keyword(Name: \"Flying\");")]
    [InlineData("new ProtectionGrantDef(text: \"white\");")]
    [InlineData("new ProtectionGrantDef(\"Dragons\");")]
    [InlineData("new GraveyardCreatureKeywordGrantDef(CardSubtype.Mountain, KeywordName: \"Haste\");")]
    [InlineData("new TriggeredAbilityDef(when, effect) { Word = \"Landfall\" };")]
    [InlineData("ObjectFilter.HasKeyword(keyword: \"flying\");")]
    [InlineData("new TapManaDef(Seq.Of(\"{W}\", \"{U}\"));")]
    [InlineData("CardDefinition.Creature(CardName, \"{2}\", 2, 2).WithKeyword(value: 2, keyword: \"Bushido\");")]
    [InlineData("CardDefinition.Artifact(CardName, \"\");")]
    [InlineData("CardDefinition.Artifact(CardName, \"{2}\").WithStation().WithStationSymbol(3, null, static s => s.WithKeyword(\"Flying\").WithKeyword(\"Haste\"));")]
    [InlineData("CardDefinition.Creature(CardName, \"{2}\", 2, 2).Activated(static _ => { }, static t => t.Target(phrase: \"target creature\"), effect);")]
    public void TheDeclaredSlotsAcceptTheirUsualData(string source) => Assert.Empty(UnexpectedText(source));

    [Fact]
    public void AnAddedKeywordOfAStaticAbilityIsKeywordData()
    {
        Assert.Empty(UnexpectedText("AbilityChange.AddKeywords(\"Trample\", \"First strike\");"));
        Assert.Contains(UnexpectedText("AbilityChange.AddKeywords(\"Gains a new ability\");"), issue => issue.Contains("string", StringComparison.Ordinal));
        Assert.Contains(UnexpectedText("AnotherClass.AddKeywords(\"Trample\");"), issue => issue.Contains("string", StringComparison.Ordinal));
    }

    [Fact]
    public void AGrantTakesKeywordData()
    {
        Assert.Empty(UnexpectedText("EffectDef.Grant(who, \"Flying\", \"Deathtouch\");"));
        Assert.Empty(UnexpectedText("EffectDef.Grant(who, \"Protection from red\");"));
        Assert.Contains(UnexpectedText("AnotherClass.Grant(who, \"Deathtouch\");"), issue => issue.Contains("string", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("new EffectDef.ShareKeywords(donors, recipients, Seq.Of(\"Flying\", \"Protection\", \"Landwalk\"));")]
    [InlineData("new EffectDef.CreateCreatureTokens(count, 5, 5, color, subtypes, Seq.Of(\"Flying\"));")]
    [InlineData("new EffectDef.CreateCreatureTokens(Keywords: Seq.Of<string>(\"Flying\"), Count: count, Power: 5, Toughness: 5, Colors: colors, Subtypes: subtypes);")]
    [InlineData("new EffectDef.AnimateSelf(2, 2, default, default, Seq.Of(\"Flying\"), default, false);")]
    [InlineData("new EffectDef.AnimateSelf(Power: 2, Toughness: 2, Subtypes: default, Colors: default, Keywords: Seq.Of(\"Flying\"), AddedTypes: default, ReplaceCreatureSubtypes: false);")]
    [InlineData("new CopyExceptionsDef(PowerToughness: (4, 4), AddKeywords: Seq.Of(\"Flying\"));")]
    public void OnlyTheDeclaredKeywordSequencesTakeKeywordData(string source)
    {
        Assert.Empty(UnexpectedText(source));
        Assert.Contains(UnexpectedText(source.Replace("Flying", "Flying until end of turn", StringComparison.Ordinal)),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Verdant Sun's Avatar", "PrintedReference: \"this creature\"", "Another: \"this creature\"")]
    [InlineData("Verdant Sun's Avatar", "PrintedReference: \"this creature\"", "PrintedReference: \"{G}\"")]
    [InlineData("Dragonmaster Outcast", "Seq.Of(\"Flying\")", "Seq.Of(other: \"Flying\")")]
    [InlineData("Dragonmaster Outcast", "Seq.Of(\"Flying\")", "Seq.Of(\"{W}\")")]
    [InlineData("Dragonmaster Outcast", "Seq.Of(\"Flying\")", "Seq.Of(other: \"{U}\")")]
    [InlineData("Dragonmaster Outcast", "Seq.Of(\"Flying\")", "Seq.Of<CardSubtype>(\"Flying\")")]
    [InlineData("Dragonmaster Outcast", "Seq.Of(\"Flying\")", "Seq.Of(CardSubtype.Dragon, \"Flying\")")]
    [InlineData("Dragonmaster Outcast", "Seq.Of(\"Flying\")", "Seq.Of(\"Flying\", CardSubtype.Dragon)")]
    [InlineData("Dragonmaster Outcast", "CardName = \"Dragonmaster Outcast\"", "CardName = \"When this creature enters, draw a card.\"")]
    [InlineData("Dragonmaster Outcast", "CardName = \"Dragonmaster Outcast\"", "CardName = \"Deceptive Frostkite\"")]
    [InlineData("Deceptive Frostkite", "new AbilityDef.Keyword(\"Flying\")", "new AbilityDef.Keyword(Name: \"{U}\")")]
    [InlineData("Frontier Siege", "new EffectDef.AddFixedMana(\"{G}{G}\")", "new EffectDef.AddFixedMana(Mana: \"{2/G}\")")]
    [InlineData("Frontier Siege", "new EffectDef.AddFixedMana(\"{G}{G}\")", "new EffectDef.AddFixedMana(Cost: \"{G}{G}\")")]
    [InlineData("Verix Bladewing", "Named = \"Karox Bladewing\"", "Named = \"Draw a card.\"")]
    [InlineData("Verix Bladewing", "Named = \"Karox Bladewing\"", "Named = \"Verix Bladewing\"")]
    [InlineData("Verix Bladewing", "Named = \"Karox Bladewing\"", "Other = \"Karox Bladewing\"")]
    [InlineData("Dragon's Hoard", "new CostDef.RemoveCounters(CounterType.Gold, 1, \"this artifact\")",
        "new CostDef.RemoveCounters(CounterType.Gold, 1, PrintedReference: \"this creature\")")]
    [InlineData("Dragon's Hoard", "new CostDef.RemoveCounters(CounterType.Gold, 1, \"this artifact\")",
        "new CostDef.RemoveCounters(CounterType.Gold, 1, Other: \"this artifact\")")]
    [InlineData("Selvala's Stampede", "Seq.Of(\"wild\", \"free\")", "Seq.Of(\"wild\", \"tame\")")]
    [InlineData("Selvala's Stampede", "new QuantityDef.VotesFor(\"wild\")", "new QuantityDef.VotesFor(\"Draw a card.\")")]
    [InlineData("Retaliation", "PrintedReference: \"this creature\"", "PrintedReference: \"this land\"")]
    [InlineData("Retaliation", "new Affected.ThisObject(\"this creature\")", "new Affected.ThisObject(\"this land\")")]
    public void TheCommittedAndCurrentWriterOutputPassTheSameReview(string name, string printed, string invalid)
    {
        var row = WriterTestKit.Pool(name);
        var file = DefinitionGenerator.ClassName(name) + ".cs";
        var committed = DeclaredSource(row);
        var written = WriterTestKit.FileOf(row);

        Assert.Contains(printed, committed);
        Assert.Contains(printed, written);
        Assert.Empty(UnexpectedFile(committed, file));
        Assert.Empty(UnexpectedWriter(written, row));
        Assert.Contains(UnexpectedFile(committed.Replace(printed, invalid, StringComparison.Ordinal), file),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));
        Assert.Contains(UnexpectedWriter(written.Replace(printed, invalid, StringComparison.Ordinal), row),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Dragonmaster Outcast", "Flying")]
    [InlineData("Fyndhorn Elves", "{G}")]
    public void AStringSequenceAcceptsItsNamedParamsArgument(string name, string symbol)
    {
        var row = WriterTestKit.Pool(name);
        var file = DefinitionGenerator.ClassName(name) + ".cs";
        var positional = $"Seq.Of(\"{symbol}\")";
        var named = $"Seq.Of(items: \"{symbol}\")";
        var committed = DeclaredSource(row);
        var written = WriterTestKit.FileOf(row);

        Assert.Contains(positional, committed);
        Assert.Contains(positional, written);
        Assert.Empty(UnexpectedFile(committed.Replace(positional, named, StringComparison.Ordinal), file));
        Assert.Empty(UnexpectedWriter(written.Replace(positional, named, StringComparison.Ordinal), row));
    }

    [Theory]
    [InlineData("var rules = \"{G}\";")]
    [InlineData("CardDefinition.Creature(name: \"{G}\", manaCost: \"{U}\", power: 2, toughness: 2);")]
    [InlineData("new SuspendDef(4, \"{X}{U}\");")]
    [InlineData("new SuspendDef(4, other: \"{U}\");")]
    [InlineData("new CostDef.Mana(other: \"{G}\");")]
    [InlineData("new CostDef.Mana(cost: \"{G}\\n\");")]
    [InlineData("new EquipDef(other: \"{G}\");")]
    [InlineData("new TapManaDef(Price: Seq.Of(\"{U}\"), Outputs: default);")]
    [InlineData("new TapManaDef(Outputs: Seq.Of<CardSubtype>(\"{U}\"));")]
    [InlineData("new TapManaDef(Outputs: Seq.Of(ManaColor.Blue, \"{U}\"));")]
    [InlineData("new TapManaDef(Outputs: Seq.Of(\"{X}\"));")]
    [InlineData("new TapManaDef(Outputs: Seq.Of(\"{W}\", \"Flying\"));")]
    [InlineData("new AlternateTapManaDef(condition, \"Add {C}{C}\");")]
    [InlineData("CardDefinition.Artifact(CardName, \"{1}\").Activated(static _ => { }, static c => c.Mana(\"{U}\"), effect);")]
    [InlineData("Other.Mana(\"{G}\");")]
    public void ManaSpellingCannotFillAnUndeclaredOrIncompatibleDestination(string source)
    {
        Assert.Contains(UnexpectedText(source), issue => issue.Contains("unexpected string", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("new SuspendDef(4, Mana: \"{U}\");")]
    [InlineData("new SuspendDef(3, \"{0}\");")]
    [InlineData("new CostDef.Mana(cost: \"{X}{R}\");")]
    [InlineData("new EquipDef(Cost: \"{2}\");")]
    [InlineData("new TapManaDef(Outputs: Seq.Of<string>(\"{W}\", \"{C}{U}\"), Price: new CostDef.Mana(\"{1}\"));")]
    [InlineData("new AlternateTapManaDef(condition, \"{C}{C}{C}\");")]
    [InlineData("CardDefinition.Artifact(CardName, \"{2}\").Activated(static c => c.Tap().Mana(cost: \"{G}\"), static _ => { }, effect);")]
    public void CanonicalManaRemainsAllowedInItsDeclaredSlots(string source) => Assert.Empty(UnexpectedText(source));

    [Fact]
    public void AGeneratedFileMustNameItsOwnCardAndClass()
    {
        const string file = "DragonmasterOutcast.cs";
        var source = DeclaredSource(WriterTestKit.Pool("Dragonmaster Outcast"));
        Assert.Empty(UnexpectedFile(source, file));
        Assert.NotEmpty(UnexpectedFile(source, "DeceptiveFrostkite.cs"));
        Assert.NotEmpty(UnexpectedFile(source.Replace(DefinitionGenerator.GeneratedNamespace, "Other", StringComparison.Ordinal), file));
        Assert.NotEmpty(UnexpectedFile(source.Replace("class DragonmasterOutcast", "class DeceptiveFrostkite", StringComparison.Ordinal), file));
        Assert.NotEmpty(UnexpectedFile(source.Replace("public const string CardName = \"Dragonmaster Outcast\";", "", StringComparison.Ordinal), file));
    }

    [Theory]
    [InlineData("Creature — Bird", "Whenever this creature or another creature you control enters, you gain life equal to that creature's toughness.",
        "PrintedReference: \"this creature\"", "PrintedReference: \"this Vehicle\"")]
    [InlineData("Artifact", "{2}: This artifact becomes a 2/2 Bird artifact creature with flying until end of turn.",
        "Seq.Of(\"Flying\")", "Seq.Of<CardSubtype>(\"Flying\")")]
    [InlineData("Artifact", "{T}, Put a page counter on this artifact: Scry 1.",
        "CounterRecipient.Source, \"this artifact\"", "CounterRecipient.Source, \"this creature\"")]
    public void AWriterCanBeReviewedBeforeTheCardsFileExists(string typeLine, string text, string valid, string invalid)
    {
        var row = typeLine == "Artifact"
            ? WriterTestKit.Row("Zz Generated Review Glider", typeLine, text, power: null, toughness: null)
            : WriterTestKit.Row("Zz Generated Review Bird", typeLine, text);
        Assert.False(GeneratedCardInventory.Contains(row.Name));
        var source = WriterTestKit.FileOf(row);
        Assert.Contains(valid, source);
        Assert.Empty(UnexpectedWriter(source, row));
        Assert.Contains(UnexpectedWriter(source.Replace(valid, invalid, StringComparison.Ordinal), row),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));
    }

    [Fact]
    public void AStarredCreaturesStatsMustBeTheCardsOwnPrintedOnes()
    {
        var row = WriterTestKit.Pool("Wintermoor Commander");
        var written = WriterTestKit.FileOf(row);

        Assert.Contains("CreatureWithStarStats(CardName", written);
        Assert.Empty(UnexpectedWriter(written, row));
        Assert.Contains(UnexpectedWriter(written.Replace("\"2\", \"*\")", "\"*\", \"2\")", StringComparison.Ordinal), row),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("#if false\nWithKeyword(\"Flying\");\n#endif", "disabled text")]
    [InlineData("new AbilityDef.Keyword(\"Flying\";", "malformed generated source")]
    [InlineData("using AbilityDef = Other; new AbilityDef.Keyword(\"Flying\");", "unexpected using alias")]
    public void ValidLiteralSpellingDoesNotExcuseInvalidSource(string source, string issue) =>
        Assert.Contains(UnexpectedText(source), problem => problem.Contains(issue, StringComparison.Ordinal));

    [Theory]
    [InlineData("Faerie Guidemother // Gift of the Fae")]
    [InlineData("Expansion // Explosion")]
    public void EachFaceIsNamedByItsOwnPrintedFace(string name)
    {
        var row = WriterTestKit.Pool(name);
        var written = WriterTestKit.FileOf(row);
        var front = $"\"{row.Faces[0].Name}\"";
        var back = $"\"{row.Faces[1].Name}\"";

        Assert.Empty(UnexpectedWriter(written, row));
        Assert.Contains(UnexpectedWriter(written.Replace(back, front, StringComparison.Ordinal), row),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));
        Assert.Contains(UnexpectedWriter(written.Replace(back, "\"Draw a card.\"", StringComparison.Ordinal), row),
            issue => issue.Contains("unexpected string", StringComparison.Ordinal));
    }

    [Fact]
    public void AnActivationTakesItsPrintedFlavorWordInTheFlavorWordField()
    {
        const string source = """
            class Fixture
            {
                public const string CardName = "Guild Thief";
                void Build() => new ActivatedAbilityDef(costs, targets, effect, timing, "Cunning Action");
            }
            """;
        Assert.Empty(UnexpectedText(source));
        Assert.NotEmpty(UnexpectedText(source.Replace("Cunning Action", "Unprinted Label", StringComparison.Ordinal)));
    }

    [Fact]
    public void AStationAbilityTakesItsPrintedFlavorWord()
    {
        var row = WriterTestKit.Row("Fixture Craft", "Artifact — Spacecraft",
            "Station\n4+ | Survey Flight — Whenever Fixture Craft attacks, draw a card.");
        const string source = """
            CardDefinition.Artifact(CardName, "{2}").WithStation()
                .WithStationSymbol(4, new StationCreature(2, 2), static s =>
                    s.WithAbility(new TriggeredAbilityDef(when, effect) { Word = "Survey Flight" }));
            """;
        Assert.Empty(UnexpectedText(source, row));
        Assert.NotEmpty(UnexpectedText(source.Replace("Survey Flight", "Unprinted Label", StringComparison.Ordinal), row));

        var fresh = WriterTestKit.Written(row);
        var canonical = System.Text.Encoding.UTF8.GetString(DefinitionText.Write(fresh.ClassName, fresh.Definition));
        CardDefinition Read(string text) =>
            DefinitionText.Read(System.Text.Encoding.UTF8.GetBytes(text), fresh.ClassName, row.Name);
        Assert.Empty(GeneratedDataReview.Problems(row, Read(canonical)));
        var edited = canonical.Replace("Survey Flight", "Unprinted Label", StringComparison.Ordinal);
        Assert.Contains("TriggeredAbilityDef.Word", Assert.Single(GeneratedDataReview.Problems(row, Read(edited))),
            StringComparison.Ordinal);
    }

    private static IEnumerable<string> UnexpectedFile(string source, string path) =>
        UnexpectedText(source, card: null, expectedClass: Path.GetFileNameWithoutExtension(path));

    private static IEnumerable<string> UnexpectedWriter(string source, CardEntity card) =>
        UnexpectedText(source, card, expectedClass: DefinitionGenerator.ClassName(card.Name));

    private static IEnumerable<string> UnexpectedText(string source, CardEntity? card = null, string? expectedClass = null)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = tree.GetRoot();
        var literals = new GeneratedBuilderLiterals(card, expectedClass);
        if (!literals.ExpectedCardIsDeclared(root))
            yield return "1: generated class and exact printed CardName must match the file's card";
        if (root.ContainsDiagnostics)
            foreach (var diagnostic in tree.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
                yield return $"{Line(diagnostic.Location.SourceSpan.Start)}: malformed generated source ({diagnostic.Id})";

        foreach (var trivia in root.DescendantTrivia())
        {
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && trivia.SpanStart == 0 && trivia.ToString() == DefinitionSource.Header)
                continue;
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
                || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.DisabledTextTrivia)
                || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                yield return $"{Line(trivia.SpanStart)}: unexpected comment or disabled text";
        }

        foreach (var node in root.DescendantNodes())
        {
            if (node is UsingDirectiveSyntax { Alias: not null })
                yield return $"{Line(node.SpanStart)}: unexpected using alias in generated source";
            if (node is InterpolatedStringExpressionSyntax)
                yield return $"{Line(node.SpanStart)}: unexpected interpolated string";
            if (node is LiteralExpressionSyntax literal &&
                (literal.IsKind(SyntaxKind.StringLiteralExpression) || literal.IsKind(SyntaxKind.Utf8StringLiteralExpression))
                && !literals.Allows(literal))
                yield return $"{Line(node.SpanStart)}: unexpected string outside the generated builder inputs";
        }

        int Line(int position) => tree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0)).StartLinePosition.Line + 1;
    }

    // Calibrated on main at #7622. The default projects a reader onto the largest admitted-line
    // workload. A reader that needs a different allowance keeps its own admitted-line count.
    private const int CalibrationCards = 6_590;
    private const int CalibrationOfferedLines = 12_173;
    private const int CalibrationOfferedLinesWithInsetFaces = 12_291;
    private const int CalibrationMostAdmittedLines = 11_973;
    private const int DefaultBytesPerCard = 512;
    // Put-counters-activation was the most expensive reader under the common limit.
    private static readonly FamilyLimit DefaultFamilyLimit = Calibrated(CalibrationMostAdmittedLines,
        438_200L * CalibrationMostAdmittedLines / 2_124);

    private readonly record struct FamilyLimit(int AdmittedLines, long TotalBytes)
    {
        public double BytesPerLine => (double)TotalBytes / AdmittedLines;
    }

    private static FamilyLimit Calibrated(int admittedLines, long observedBytes, int oldBytesPerCard = DefaultBytesPerCard) =>
        new(admittedLines, Math.Min((long)oldBytesPerCard * CalibrationCards, observedBytes * 5 / 4));

    // Name, admitted lines, and measured bytes. Use the higher observation when a scan paid to
    // initialize a reader. The cap leaves up to 25% room within the old total allowance.
    private static readonly Dictionary<string, FamilyLimit> FamilyLimits = new(StringComparer.Ordinal)
    {
        ["activated-conditional-steps"] = Calibrated(1_188, 674_912),
        ["activated-draw-then-hand-entry"] = Calibrated(2, 20_560),
        ["activated-loot"] = Calibrated(18, 6_032),
        ["activated-paired-draw"] = Calibrated(1, 1_008),
        ["activated-tap-group"] = Calibrated(32, 13_984),
        ["activated-whole-hand-redraw"] = Calibrated(460, 208_544),
        ["as-enters-choice"] = Calibrated(83, 28_296),
        ["attached-animation"] = Calibrated(1, 781_312),
        ["battlefield-spell-price"] = Calibrated(155, 89_384),
        ["chosen-source-shield-activation"] = Calibrated(16, 29_624),
        ["commander-choice-spell"] = Calibrated(12, 352_728),
        ["conditional-land-mana"] = Calibrated(17, 10_464),
        ["conditional-noncreature"] = Calibrated(1, 376),
        ["cumulative-upkeep"] = Calibrated(44, 15_352),
        ["damage-doubled"] = Calibrated(8, 5_672),
        ["enchanted-upkeep-untap"] = Calibrated(1, 536),
        ["enters-tapped-unless-you-control"] = Calibrated(2, 8_216),
        ["escape-keyword"] = Calibrated(7, 5_864),
        ["escaped-entry-counters"] = Calibrated(1, 408),
        ["exert-as-it-attacks"] = Calibrated(2, 17_256),
        ["intrinsic-color-protection"] = Calibrated(86, 157_896),
        ["joined-activation"] = Calibrated(2_124, 1_774_144),
        // No admitted lines yet. The reference count of one gives the inspection work a finite rate.
        ["land-animation-quoted-activation"] = Calibrated(1, 779_072),
        ["lasting-copy"] = Calibrated(25, 306_024),
        ["life-gain-replacement"] = Calibrated(6, 2_144),
        ["look-take-activation"] = Calibrated(16, 20_112),
        ["loyalty"] = Calibrated(2_124, 762_808),
        ["max-speed"] = Calibrated(1, 11_688),
        ["modal-spell"] = Calibrated(11_942, 2_241_744, 2 * 1024),
        ["modal-triggered"] = Calibrated(170, 440_728),
        ["ordered-steps-spell"] = Calibrated(11_772, 11_247_168, 6 * 1024),
        ["own-entry-counters"] = Calibrated(160, 268_760),
        ["own-spell-cost"] = Calibrated(62, 108_840),
        ["pay-and-tap-for-mana"] = Calibrated(328, 198_360),
        ["printed-mana-ward"] = Calibrated(42, 74_328),
        ["printed-sacrifice-cost"] = Calibrated(59, 76_800),
        ["printed-squad"] = Calibrated(6, 2_416),
        ["prowess"] = Calibrated(12, 12_656),
        ["quoted-mana-grant"] = Calibrated(24, 108_296),
        ["rampage"] = Calibrated(1, 480),
        ["reanimation-aura"] = Calibrated(1, 336),
        ["recent-source-keyword"] = Calibrated(1, 1_632),
        ["regenerate-self"] = Calibrated(33, 8_480),
        ["sacrifice-for-mana"] = Calibrated(35, 15_792),
        ["simple-activation"] = Calibrated(11_772, 7_917_152, 4 * 1024),
        ["spell-cost-reduction"] = Calibrated(26, 10_856),
        ["spell-instruction"] = Calibrated(11_772, 7_579_440, 4 * 1024),
        ["static-attack-protection"] = Calibrated(60, 25_632),
        ["static-damage-redirection"] = Calibrated(62, 53_752),
        ["static-goad"] = Calibrated(12, 10_720),
        ["tapped-for-mana"] = Calibrated(59, 87_672),
        ["token-creation-replacement"] = Calibrated(8, 7_272),
        ["tokens-together-spell"] = Calibrated(224, 54_912),
        ["triggered"] = Calibrated(3_726, 54_066_096, 16 * 1024),
        ["zone-ability"] = Calibrated(328, 2_823_832),
    };

    private struct ReaderCost
    {
        public long ReadBytes;
        public long InspectionBytes;
        public int Admitted;
        public int Offered;

        public readonly long TotalBytes => ReadBytes + InspectionBytes;

        public void Offer(bool admitted, long bytes)
        {
            Offered++;
            if (admitted)
            {
                Admitted++;
                ReadBytes += bytes;
            }
            else
            {
                InspectionBytes += bytes;
            }
        }

        // The parser is charged per admitted line. Gate and refusal work is charged per offered
        // line, including for a reader with no admissions. Combine at the fixed calibration ratio
        // so deleting cards does not change how much a gate miss weighs against a parser call.
        public readonly double BytesPerLine(FamilyLimit limit, bool includesInsetFaces) =>
            (double)ReadBytes / Math.Max(1, Admitted)
            + (double)InspectionBytes / Math.Max(1, Offered)
                * (includesInsetFaces ? CalibrationOfferedLinesWithInsetFaces : CalibrationOfferedLines) / limit.AdmittedLines;
    }

    // Ask all the readers in the same order as the generator. Cut the lines and mark their
    // self-references beforehand so no family is charged for work they share (LineReadingCache).
    private static (ReaderCost[] All, ReaderCost TriggeredWithoutSimplest) AllocationsByFamily(
        IReadOnlyList<CardEntity> rows, int triggered)
    {
        var families = DefinitionGenerator.Readers;
        var costs = new ReaderCost[families.Count];
        var afterRemoval = new ReaderCost();
        var allReaders = Enumerable.Range(0, families.Count).ToArray();
        var insetReaders = allReaders.Where(i => families[i].ReadsFacesAlone).ToArray();
        // Count printed paragraphs, including modes and anchors. Ties retain catalog order.
        var simplest = rows.OrderBy(row => PrintedLines.Of(row).Sum(line => line.Parts.Count))
            .Take(rows.Count / 3).ToHashSet();
        foreach (var row in rows)
        {
            var adventurer = row is { Layout: "adventure", Faces.Count: 2 };
            if (!adventurer && (row.Layout is not ("normal" or "saga")
                    || row.Faces.Count != 0 || row.TypeLine.Contains("//", StringComparison.Ordinal)))
                continue;
            var readers = adventurer ? insetReaders : allReaders;
            var keep = !simplest.Contains(row);
            using var cache = LineReadingCache.Enter();
            foreach (var line in PrintedLines.Of(row))
            {
                if (line.Number == 0) continue;
                _ = SelfReference.Normalise(LineText.Bare(line.RecordText), row);
                var read = false;
                foreach (var i in readers)
                {
                    var family = families[i];
                    var admitted = family.AcceptsPrintedLine(line)
                        && (i != triggered || TriggeredLineFamily.MayRead(line.Text));
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    read |= family.Read(row, line) is not null;
                    var spent = GC.GetAllocatedBytesForCurrentThread() - before;
                    costs[i].Offer(admitted, spent);
                    if (keep && i == triggered) afterRemoval.Offer(admitted, spent);
                }
                if (read) continue;
                foreach (var i in readers)
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    var reason = families[i].Refusal(row, line);
                    var spent = GC.GetAllocatedBytesForCurrentThread() - before;
                    costs[i].InspectionBytes += spent;
                    if (keep && i == triggered) afterRemoval.InspectionBytes += spent;
                    if (reason is not null) break;
                }
            }
        }
        return (costs, afterRemoval);
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryGeneratorRefusalForCardsAwaitingDefinitionsHasAReason()
    {
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        if (CardFilter.Current.IsActive)
        {
            var missingReasons = CardFilter.Current.Of(pool, row => row.Name).Where(row =>
            {
                var result = DefinitionGenerator.Generate(row);
                return result.Card is null && (result.Refusals.Count == 0 || result.Refusals.Any(string.IsNullOrWhiteSpace));
            }).Select(row => row.Name).ToArray();
            Assert.True(missingReasons.Length == 0,
                "Definition generator refusals need reasons for: " + string.Join(", ", missingReasons));
            return;
        }
        // The generator requires a reason for any refusal, including a named old card. Exercise
        // the bulk selection used for new work without running the generator over old cards every PR.
        var rows = pool.Where(card => NewCards.AwaitsDefinition(card.Name)).ToArray();
        Assert.NotEmpty(rows);
        // A scan of every card is what this selection avoids. About a third of the pool awaits a definition.
        Assert.True(rows.Length <= pool.Count / 2,
            $"The refusal scan covers {rows.Length:N0} of {pool.Count:N0} cards; it should read only those that await a definition.");
        // The whole scan, by the number of families, since each is asked every line: a new family brings its own room, and
        // only what makes the readers dearer on the whole fails here. On 2026-12-26 a family averaged about 140 bytes on the
        // CI runner, in the guards leg, where other tests share the patterns (about 2% more than alone).
        const long budgetPerFamily = 200;
        var averageBudget = budgetPerFamily * DefinitionGenerator.Readers.Count;
        // A phrase is read once a card (LineReadingCache), so an added event or row costs a refused line little. Locally
        // Ant-Man, Reformed Rogue (three triggers) re-reads at about 210 KB and Olag and Miau, New Friends at about 170 KB;
        // the CI runner reads about a tenth higher.
        const long singleCardBudget = 384L * 1024;
        // A first read can also initialize shared readers. The largest first read was about 8 MiB.
        const long firstReadBudget = 16L * 1024 * 1024;
        _ = DefinitionGenerator.Generate(rows[0]); // Initialize the generator's indexes outside the scan budget.
        var before = GC.GetAllocatedBytesForCurrentThread();
        var largestRead = 0L;
        var largestReadCard = rows[0].Name;
        var refused = 0;
        var missing = new List<string>();
        var largeReads = new List<CardEntity>();
        var writable = new List<(CardEntity Row, GeneratedCard Card)>();
        foreach (var row in rows)
        {
            var beforeRead = GC.GetAllocatedBytesForCurrentThread();
            var result = DefinitionGenerator.Generate(row);
            var readBytes = GC.GetAllocatedBytesForCurrentThread() - beforeRead;
            if (readBytes > singleCardBudget)
                largeReads.Add(row);
            if (readBytes > largestRead)
            {
                largestRead = readBytes;
                largestReadCard = row.Name;
            }
            if (result.Card is { } card)
            {
                writable.Add((row, card));
                continue;
            }
            refused++;
            if (result.Refusals.Count == 0 || result.Refusals.Any(string.IsNullOrWhiteSpace))
                missing.Add(row.Name);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"{rows.Length:N0} cards, {refused:N0} refused, {allocated:N0} bytes allocated during the generator scan.");
        output.WriteLine($"Largest first generator read: {largestRead:N0} bytes for {largestReadCard}.");
        output.WriteLine($"{(double)allocated / rows.Length:N0} bytes per card over {DefinitionGenerator.Readers.Count} families, "
            + $"{(double)allocated / rows.Length / averageBudget:P0} of the {averageBudget:N0} byte budget.");
        Assert.True(refused > 0, "The generator scan must exercise refusal paths.");
        Assert.True(missing.Count == 0, "The definition generator refused these cards without a non-empty reason: "
            + string.Join(", ", missing.Take(20)));
        Assert.True(largestRead <= firstReadBudget,
            $"The first scan read of {largestReadCard} allocated {largestRead:N0} bytes (first-read budget {firstReadBudget:N0}).");
        // Re-read only the outliers so shared initialization does not mask a card's recurring cost.
        foreach (var row in largeReads)
        {
            var beforeRead = GC.GetAllocatedBytesForCurrentThread();
            _ = DefinitionGenerator.Generate(row);
            var readBytes = GC.GetAllocatedBytesForCurrentThread() - beforeRead;
            Assert.True(readBytes <= singleCardBudget,
                $"Re-reading {row.Name} allocated {readBytes:N0} bytes (single-card budget {singleCardBudget:N0}).");
        }
        // Every card: a few make up most of what some families allocate, so a sample reads differently after each release.
        var readers = DefinitionGenerator.Readers;
        var triggered = Enumerable.Range(0, readers.Count).Single(i => readers[i] is TriggeredLineFamily);
        var (costs, afterRemoval) = AllocationsByFamily(rows, triggered);
        var byFamily = readers.Select((family, i) =>
        {
            var limit = FamilyLimits.GetValueOrDefault(family.Name, DefaultFamilyLimit);
            return (family.Name, Cost: costs[i], Rate: costs[i].BytesPerLine(limit, family.ReadsFacesAlone), Limit: limit.BytesPerLine);
        }).OrderByDescending(family => family.Rate / family.Limit).ToArray();
        string Table(int count) => string.Join("\n", byFamily.Take(count).Select(family =>
            $"{family.Rate,10:N1} bytes per line: {family.Name} ({family.Cost.Admitted:N0} admitted of "
            + $"{family.Cost.Offered:N0} offered, limit {family.Limit:N1})"));
        output.WriteLine(Table(byFamily.Length));
        var dear = byFamily.Where(family => family.Rate > family.Limit).ToArray();
        Assert.True(dear.Length == 0,
            "These families allocate more per admitted line than they may. Use RequiredWords or test the line's own "
            + "text before allocating (docs/reference/card-data.md, \"Reader cost\").\n"
            + string.Join("\n", dear.Select(family =>
                $"{family.Name}: {family.Rate:N1} bytes per line (limit {family.Limit:N1})")));

        var triggerLimit = FamilyLimits[readers[triggered].Name];
        var all = costs[triggered].BytesPerLine(triggerLimit, readers[triggered].ReadsFacesAlone);
        var fewer = afterRemoval.BytesPerLine(triggerLimit, readers[triggered].ReadsFacesAlone);
        var change = Math.Abs(fewer - all) / Math.Max(1, all);
        var removalResult = $"{readers[triggered].Name} allocation after removing the simplest third: "
            + $"{all:N1} bytes per line over {costs[triggered].Admitted:N0} admitted lines, "
            + $"{fewer:N1} over {afterRemoval.Admitted:N0} after removal ({change:P2} change).";
        output.WriteLine(removalResult);
        Assert.True(change < 0.03, removalResult);
        Assert.True(allocated <= averageBudget * rows.Length,
            $"The definition refusal scan averaged {(double)allocated / rows.Length:N0} bytes per card (budget {averageBudget:N0}, "
            + $"{budgetPerFamily} for each family), {costs.Sum(cost => cost.TotalBytes) / rows.Length:N0} of them in the families. "
            + $"Those that allocate most:\n{Table(15)}");

        // Review successful output after the measured generator loop, using both identity contexts.
        var unexpected = new List<string>();
        foreach (var (row, card) in writable)
        {
            var source = DefinitionSource.Write(card);
            unexpected.AddRange(UnexpectedWriter(source, row).Concat(UnexpectedFile(source, card.ClassName + ".cs"))
                .Select(issue => $"{row.Name}: {issue}"));
        }
        output.WriteLine($"{writable.Count:N0} writable outputs reviewed with both the file name and the writer's card row.");
        Assert.True(unexpected.Count == 0, string.Join("\n", unexpected.Take(20)));
    }
}
