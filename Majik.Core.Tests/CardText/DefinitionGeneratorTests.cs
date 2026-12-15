using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #5893, the whole-line part of the definition generator (#4625): the card it writes a
/// definition for, the reasons it writes none, the class name and the file text.
/// The pool cards named here are read from the embedded seed.
/// </summary>
[Trait("NotAGuard", "unit tests of the generator; the guard over the generated cards is GeneratedDefinitionGuardTests")]
public sealed class DefinitionGeneratorTests
{
    internal static CardEntity Row(
        string name, string typeLine = "Creature — Bird", string? text = null, string? cost = "{1}{W}",
        string? power = "2", string? toughness = "2", string layout = "normal", IReadOnlyList<string>? indicator = null) => new()
    {
        Name = name,
        TypeLine = typeLine,
        OracleText = text,
        ManaCost = cost,
        Power = power,
        Toughness = toughness,
        Layout = layout,
        ColorIndicator = indicator,
        JoinedPool = "2026-12-07",
    };

    private static CardEntity Pool(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    private static GeneratedCard Written(CardEntity row)
    {
        var result = DefinitionGenerator.Generate(row);
        result.Refusals.Should().BeEmpty($"{row.Name} should be written");
        return result.Card!;
    }

    private static IReadOnlyList<string> Refused(CardEntity row)
    {
        var result = DefinitionGenerator.Generate(row);
        result.Card.Should().BeNull($"{row.Name} must get no definition");
        return result.Refusals;
    }

    private static IEnumerable<string> KeywordsOf(GeneratedCard card) =>
        card.Definition.Faces[0].Abilities.OfType<AbilityDef.Keyword>().Select(k => k.Name);

    [Fact]
    public void TargetedEntryPump_RegeneratesTheCommittedDefinition()
    {
        var row = Pool("Kinsbaile Skirmisher");
        var generated = Written(row);
        var target = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 1, 1, new())
            { Description = "target creature" };
        generated.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.ModifyPt(new Affected.Target(0),
                new QuantityDef.Fixed(1), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn), Seq.Of(target)));
        var committed = typeof(CardDefinition).Assembly.GetTypes()
            .Single(t => DefinitionGenerator.CardOfGenerated(t) == row.Name);
        committed.GetProperty("Definition")!.GetValue(null).Should().Be(generated.Definition);
        DefinitionSource.Write(generated).Should().NotContain(row.OracleText!);
    }

    [Theory]
    [InlineData("this creature", "")]
    [InlineData("Fixture", "CardName[..7]")]
    [InlineData("Fixture the Guardian", "CardName")]
    [InlineData("this permanent", "\"this permanent\"")]
    public void RegenerateSelf_WritesTheTypedActivationWithoutItsRulesLine(string subject, string referenceSource)
    {
        var line = $"{{1}}{{B/G}}: Regenerate {subject}.";
        var row = Row("Fixture the Guardian", "Legendary Creature — Bird", text: line);
        var card = Written(row);

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which
            .Should().Be(Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, row, out _));
        DefinitionSource.Write(card).Should().NotContain(line).And.Contain(
            $".Activated(static c => c.Mana(\"{{1}}{{B/G}}\"), static t => {{ }}, new EffectDef.Regenerate(new Affected.ThisObject({referenceSource})))");
    }

    // #5996: a line of this family is written only when it is exactly the family's frame.
    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void ArtifactSacrificeDraw_OnlyWritesCountsSupportedByTheFamily(int count)
    {
        var card = Written(Row("Fixture Rock", "Artifact", "{1}{U}, {T}, Sacrifice this artifact: Draw two cards.", cost: "{2}", power: null, toughness: null));
        var unsupported = CardDefinition.Artifact(card.Card, "{2}")
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}{U}"), new CostDef.TapSelf(), new CostDef.SacrificeSelf("this artifact")),
                default, new EffectDef.Draw(new QuantityDef.Fixed(count)), TimingDef.AnyTime))
            .Build();
        Assert.Throws<NotSupportedException>(() => DefinitionSource.Write(card with { Definition = unsupported }));
    }

    [Fact]
    public void ArtifactSacrificeDraw_IsWrittenForAnArtifactWithOnlyThatLine()
    {
        var row = Row("Fixture Rock", "Artifact", "{1}{U}, {T}, Sacrifice this artifact: Draw two cards.", cost: "{2}", power: null, toughness: null);

        Written(row).Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(
            ArtifactSacrificeDraw.Definition(new CostDef.Mana("{1}{U}"), new CostDef.TapSelf(), new CostDef.SacrificeSelf("this artifact"), 2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void DiesDraw_OnlyWritesCountsSupportedByTheFamily(int count)
    {
        var card = Written(Row("Fixture Dier", text: "When this creature dies, draw a card."));
        var unsupported = CardDefinition.Creature(card.Card, "{1}", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(count))))
            .Build();
        Assert.Throws<NotSupportedException>(() => DefinitionSource.Write(card with { Definition = unsupported }));
    }

    [Theory]
    [InlineData("Bushido", 2)]
    [InlineData("Soulshift", 0)]
    public void NumberedTriggers_ShareTheSourceWriter(string name, int value)
    {
        var card = Written(Row("Fixture Keyword Bearer"));
        var definition = CardDefinition.Creature(card.Card, "{1}", 2, 2)
            .WithAbility(new AbilityDef.Keyword(name) { Value = value })
            .Build();
        DefinitionSource.Write(card with { Definition = definition }).Should().Contain($".WithKeyword(\"{name}\", {value})");
    }

    [Theory]
    [InlineData("Flying", 1)]
    [InlineData("Prowess", 1)]
    [InlineData("Bushido", -1)]
    public void TheWriterRefusesUnsupportedValuedKeywords(string name, int value)
    {
        var card = Written(Row("Fixture Keyword Bearer"));
        var definition = CardDefinition.Creature(card.Card, "{1}", 2, 2)
            .WithAbility(new AbilityDef.Keyword(name) { Value = value })
            .Build();
        Assert.Throws<NotSupportedException>(() => DefinitionSource.Write(card with { Definition = definition }));
    }

    // ── what a line must be ─────────────────────────────────────────────

    [Fact]
    public void ARulesLineNoFamilyReads_WritesNothing_AndNamesTheLine() =>
        Refused(Row("Zz Fixture Flyer", text: "Flying\nProtection from red"))
            .Should().ContainSingle().Which.Should().Contain("line 2").And.Contain("not read whole");

    [Fact]
    public void AnEquipmentBonusWithAKeyword_IsRefusedAsAWhole()
    {
        var row = Row("Zz Fixture Wing", "Artifact — Equipment",
            "Equipped creature gets +1/+1 and has flying.\nEquip {1}", power: null, toughness: null);
        Refused(row).Should().ContainSingle().Which.Should().Contain("line 1").And.Contain("not read whole");
    }

    [Fact]
    public void ANewPoolCardOneLineShort_StaysRefusedAsNew()
    {
        var card = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(c => NewCards.AwaitsDefinition(c.Name) && c.TypeLine.StartsWith("Creature", StringComparison.Ordinal)
                && PrintedLines.Of(c).Where(l => l.Number > 0).Select(l => l.Text).SequenceEqual(["Swampwalk"]))
            .OrderBy(c => c.Name, StringComparer.Ordinal).First();

        Refused(card).Should().ContainSingle().Which.Should().Contain("not read whole");
        NewCards.AwaitsDefinition(card.Name).Should().BeTrue();
        CardImplementation.IsPlayable(card.Name, out var reason).Should().BeFalse();
        reason.Should().Contain("new card with no card definition");
    }

    [Fact]
    public void ALineOfAFamilyWithNoDefinitionForm_WritesNothing_AndNamesTheFamily()
    {
        var sentinel = Pool("Kree Sentinel");

        Refused(sentinel).Should().ContainSingle().Which.Should().Contain("zone-keyword").And.Contain("no definition form");
        NewCards.AwaitsDefinition(sentinel.Name).Should().BeTrue();
    }

    [Fact]
    public void RadiantsDragoons_StillNeedsItsEchoLine()
    {
        var row = Pool("Radiant's Dragoons");

        Refused(row).Should().Equal("line 1 is not read whole by any family");
        NewCards.AwaitsDefinition(row.Name).Should().BeTrue();
        CardImplementation.IsPlayable(row.Name, out var reason).Should().BeFalse();
        reason.Should().Contain("new card with no card definition");
    }

    [Fact]
    public void ACombatKeywordAndAnEntryGain_AreWrittenInPrintedOrder()
    {
        var card = Written(Pool("Valkyrior Skyrider"));

        card.Definition.Faces[0].Abilities.Should().Equal(new AbilityDef.Keyword("Flying"),
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(4))));
        DefinitionSource.Write(card).Should().Contain(
            ".WithKeyword(\"Flying\")\n        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(4))));\n");
    }

    [Theory]
    [InlineData("Ward {2}")]
    [InlineData("Flying, ward {2}")]
    public void AKeywordWithACost_IsNotReadByTheCombatFamily_AndWritesNothing(string line) =>
        Refused(Row("Zz Fixture Warden", text: line)).Should().ContainSingle().Which.Should().Contain("not read whole");

    [Fact]
    public void AHandMadeWardKeyword_IsRefusedByTheBuilder()
    {
        var definition = CardDefinition.Creature("Zz Fixture Warden", "{W}", 1, 1)
            .WithAbility(new AbilityDef.Keyword("Ward") { Value = 2 }).Build();
        using var game = new TestGame();

        var build = () => DefinitionBuild.Build(definition, game.Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*Ward*");
    }

    [Theory]
    [InlineData("split", "Instant // Instant")]
    [InlineData("modal_dfc", "Creature // Land")]
    [InlineData("transform", "Creature — Bird // Creature — Bird")]
    [InlineData("reversible_card", "Creature — Bird // Creature — Bird")]
    public void ALayoutOtherThanNormal_IsNotGenerated(string layout, string typeLine) =>
        Refused(Row("Zz Fixture Two // Zz Fixture Faces", typeLine, "Flying", layout: layout))
            .Should().ContainSingle().Which.Should().Contain($"layout {layout}");

    [Fact]
    public void ARowWithMissingOrContradictoryLayout_IsRefusedEvenWithNoRulesLines()
    {
        var row = Row("Zz Fixture Land", "Land // Land", cost: "", power: null, toughness: null);
        Refused(row).Should().ContainSingle().Which.Should().Contain("multi-faced");
        row.Layout = null;
        Refused(row).Should().ContainSingle().Which.Should().Contain("layout (missing)");
    }

    // ── reminder text and line 0 ────────────────────────────────────────

    [Fact]
    public void ReminderText_IsNotARulesLine()
    {
        var card = Written(Row("Zz Fixture Trampler",
            text: "Trample (This creature can deal excess combat damage to the player or planeswalker it's attacking.)"));

        KeywordsOf(card).Should().Equal("Trample");
        card.Lines.Should().ContainSingle().Which.Should().Match<GeneratedLine>(l => l.Line == 1 && l.Reading.Family == "combat-keyword");
        new CombatKeywordFamily().TryRender(card.Lines[0].Reading).Should().Be("Trample");
    }

    [Fact]
    public void TheCombatKeywordFamily_DefinesOneKeywordForEachInPrintedOrder()
    {
        var family = new CombatKeywordFamily();
        var row = Row("Zz Fixture Keywords", text: "Double strike, first strike, flying");

        family.Define(family.Read(row, row.OracleText!)!)!.Value.Should().Equal(
            new AbilityDef.Keyword("Double strike"), new AbilityDef.Keyword("First strike"), new AbilityDef.Keyword("Flying"));
    }

    [Fact]
    public void UndergroundSea_IsALandWithItsBasicTypes_AndNoRulesLine()
    {
        var card = Written(Pool("Underground Sea"));

        var front = card.Definition.Faces[0];
        front.Printed.Types.Should().Equal(CardType.Land);
        front.Printed.Subtypes.Should().BeEquivalentTo(new[] { CardSubtype.Island, CardSubtype.Swamp });
        front.Abilities.Should().BeEmpty();
        card.Lines.Should().BeEmpty();
    }

    [Fact]
    public void ALegendaryCreatureWithNoText_HasItsPrintedCharacteristics()
    {
        var card = Written(Row("Zz Fixture Legend", "Legendary Creature — Human Soldier", cost: "{2}{W}", power: "3", toughness: "4"));

        var printed = card.Definition.Faces[0].Printed;
        printed.Supertypes.Should().Equal(CardSupertype.Legendary);
        printed.Subtypes.Should().Equal(CardSubtype.Human, CardSubtype.Soldier);
        printed.ManaCost.Should().Be("{2}{W}");
        printed.Power.Should().Be(3);
        printed.Toughness.Should().Be(4);
    }

    [Fact]
    public void AColorIndicator_AndASecondType_AreKept()
    {
        var card = Written(Row("Zz Fixture Construct", "Artifact Creature — Construct", cost: "", indicator: ["G"]));

        var printed = card.Definition.Faces[0].Printed;
        printed.Types.Should().BeEquivalentTo(new[] { CardType.Creature, CardType.Artifact });
        printed.ColorIndicator.Should().Equal(ManaColor.Green);
    }

    [Theory]
    [InlineData("*", "2")]
    [InlineData("2", "1+*")]
    public void ANonNumericPowerOrToughness_IsRefused(string power, string toughness) =>
        Refused(Row("Zz Fixture Shifter", power: power, toughness: toughness))
            .Should().ContainSingle().Which.Should().Contain("power and toughness");

    [Fact]
    public void ACardThatAlreadyHasAFactory_IsRefused() =>
        Refused(Pool("Aven Trooper")).Should().ContainSingle().Which.Should().Contain("already");

    // ── names and file text ─────────────────────────────────────────────

    [Theory]
    [InlineData("A.I.M. Bot", "AIMBot")]
    [InlineData("Gin'tak Charge", "GintakCharge")]
    [InlineData("Lim-Dûl the Necromancer", "LimDulTheNecromancer")]
    [InlineData("Kongming, \"Sleeping Dragon\"", "KongmingSleepingDragon")]
    [InlineData("1996 World Champion", "Card1996WorldChampion")]
    public void AClassName_IsTheCardNameInAsciiPascalCase(string card, string className) =>
        DefinitionGenerator.ClassName(card).Should().Be(className);

    [Theory]
    [InlineData("Card Definition")] // the type the generated file is written with
    [InlineData("Definition Route")] // a hand-written class of the engine
    public void AClassNameAnotherTypeHas_IsRefused_NotRenamed(string name) =>
        Refused(Row(name)).Should().ContainSingle().Which.Should().Contain("class name");

    [Fact]
    public void TheFile_IsTheSameEveryTime_AndCarriesNoRulesText()
    {
        var row = Row("Zz Fixture \"Sky\" Guard", "Legendary Creature — Bird Soldier", "Flying, vigilance (It flies and it keeps watch.)",
            cost: "{2}{W}", power: "2", toughness: "3");
        var card = Written(row);

        var text = DefinitionSource.Write(card);

        DefinitionSource.Write(Written(row)).Should().Be(text);
        text.Should().NotContain("\r").And.EndWith("}\n");
        text.Should().NotContain("keeps watch").And.NotContain("Flying, vigilance");
        text.Should().Be(
            """
            // Generated by generate-definitions (Majik-Gaming/majik#4625). Regenerate with the command; do not edit.
            using Majik.Core.Cards.Types;
            using Majik.Core.Definitions;

            namespace Majik.Core.CardData.Defined.Generated;

            [CardName(CardName)]
            public static partial class ZzFixtureSkyGuard
            {
                public const string CardName = "Zz Fixture \"Sky\" Guard";

                public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{2}{W}", 2, 3)
                    .WithSupertype(CardSupertype.Legendary)
                    .WithSubtypes(CardSubtype.Bird, CardSubtype.Soldier)
                    .WithKeyword("Flying")
                    .WithKeyword("Vigilance");
            }

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheFileOfALandWithAColorIndicatorAndASecondType_UsesTheirBuilderCalls()
    {
        var card = Written(Row("Zz Fixture Grove", "Land Creature — Forest Dryad", cost: "", power: "1", toughness: "1", indicator: ["G"]));

        var text = DefinitionSource.Write(card);

        text.Should().Contain("using Majik.Core.ValueObjects;\n")
            .And.Contain("CardDefinition.Creature(CardName, \"\", 1, 1)\n")
            .And.Contain("        .WithType(CardType.Land)\n")
            .And.Contain("        .WithColorIndicator(ManaColor.Green);\n");
    }

    // ── a generated dual land in a game (CR 305.6) ──────────────────────

    private static IEnumerable<string> ManaOf(TestGame game, Permanent permanent) =>
        EffectiveManaAbilities.For(permanent, game.Services.Effects).Select(a => a.ManaGenerated.ToBraceString()).OrderBy(s => s, StringComparer.Ordinal);

    private static Permanent BuiltSea(TestGame game) => (Permanent)game.Place(game.Alice,
        (Card)DefinitionBuild.Build(Written(Pool("Underground Sea")).Definition, game.Alice));

    [Theory]
    [InlineData("{U}")]
    [InlineData("{B}")]
    public async Task UndergroundSea_ByName_IsPlayedAsALand_AndTapsForEitherColor(string color)
    {
        using var game = new TestGame();
        var sea = (Permanent)game.Place(game.Alice, "Underground Sea", ZoneType.Hand);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(sea))).Should().BeTrue();

        sea.Zone.Should().Be(ZoneType.Battlefield);
        sea.Definition.Should().NotBeNull();
        ManaOf(game, sea).Should().Equal("{B}", "{U}");
        var ability = EffectiveManaAbilities.For(sea, game.Services.Effects).Single(a => a.ManaGenerated.ToBraceString() == color);
        ability.Activate().ToBraceString().Should().Be(color);
        sea.IsTapped.Should().BeTrue();
    }

    [Fact]
    public void AddingABasicType_GrantsOnlyTheMissingAbility()
    {
        using var game = new TestGame();
        var sea = BuiltSea(game);
        game.Services.Effects.Register(TypeEffects.AddSubtype(sea, CardSubtype.Island));
        game.Services.Effects.Register(TypeEffects.AddSubtype(sea, CardSubtype.Forest));

        ManaOf(game, sea).Should().Equal("{B}", "{G}", "{U}");
    }

    [Theory]
    [InlineData(CardSubtype.Island, "{U}")]
    [InlineData(CardSubtype.Mountain, "{R}")]
    public void SettingABasicType_ReplacesBothIntrinsicAbilities(CardSubtype type, string color)
    {
        using var game = new TestGame();
        var sea = BuiltSea(game);
        game.Services.Effects.Register(TypeEffects.SetLandTypes(sea, Selector.Source, [type]));

        ManaOf(game, sea).Should().Equal(color);
    }

    [Fact]
    public void OnlyDistinctBasicLandTypesGrantIntrinsicAbilities()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Land("Zz Fixture Land")
            .WithSubtypes(CardSubtype.Island, CardSubtype.Island, CardSubtype.Wastes).Build();

        var land = (Permanent)DefinitionBuild.Build(definition, game.Alice);

        land.Abilities.OfType<IManaAbility>().Select(a => a.ManaGenerated.ToBraceString()).Should().Equal("{U}");
    }

    [Fact]
    public void ADefinitionLandWithBasicTypes_HasTheirIntrinsicManaAbilities()
    {
        using var game = new TestGame();
        var sea = BuiltSea(game);

        sea.Abilities.OfType<ManaAbility>().Select(a => a.ManaGenerated.ToBraceString()).Should().Equal("{U}", "{B}");
    }

    [Theory]
    [InlineData("Forest")]
    [InlineData("Swamp")]
    [InlineData("Island")]
    public void ALandThatBecomesACopyOfADefinitionDualLand_TapsForBothColors(string host)
    {
        using var game = new TestGame();
        var sea = BuiltSea(game);
        var land = (Permanent)game.Place(game.Alice, host);

        CopyEffects.RegisterCopy(game.Services.Effects, land, sea);
        game.Services.Effects.SyncAbilityGrants();

        var mana = ManaOf(game, land).ToList();
        mana.Distinct().Should().Equal("{B}", "{U}");
        // #4194 also affects the old binder route when the host shares a type.
        mana.GroupBy(c => c).Should().OnlyContain(g => g.Count() <= (host == "Forest" ? 1 : 2));
    }

    [Fact]
    public void ATokenCopyOfADefinitionDualLand_TapsForBothColors()
    {
        using var game = new TestGame();
        var sea = BuiltSea(game);

        var token = TokenFactory.CreateCopies(sea, game.Alice, 1, game.Services.Zones).Single();

        ManaOf(game, (Permanent)token).Should().Equal("{B}", "{U}");
    }
}
