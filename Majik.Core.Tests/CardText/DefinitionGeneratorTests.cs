using FluentAssertions;
using Majik.Console.Commands;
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
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #5893, the whole-line part of the definition generator (#4625): the card it writes a
/// definition for, the reasons it writes none, the class name and the file text.
/// The pool cards named here are read from the embedded seed. What one family writes is tested in the file of its
/// writer (<c>Families/&lt;Family&gt;WriterTests.cs</c>, #6076), not here.
/// </summary>
[Trait("NotAGuard", "unit tests of the generator; the guard over the generated cards is GeneratedDefinitionGuardTests")]
public sealed class DefinitionGeneratorTests
{
    private static IEnumerable<string> KeywordsOf(GeneratedCard card) =>
        card.Definition.Faces[0].Abilities.OfType<AbilityDef.Keyword>().Select(k => k.Name);




    // ── what a line must be ─────────────────────────────────────────────

    [Fact]
    public void AnEquipmentBonusWithAKeyword_IsWrittenAsOneStaticEffect()
    {
        var row = Row("Zz Fixture Wing", "Artifact — Equipment",
            "Equipped creature gets +1/+1 and has flying.\nEquip {1}", power: null, toughness: null);
        FileOf(row).Should().Contain("new LayerPart.PtModify(PtFormula.Of(1, 1)),").And.Contain("AbilityChange.AddKeywords(\"Flying\")");
    }

    [Fact]
    public void AnEquipmentBonusWithAKeywordThatNeedsMoreThanItsMarker_IsRefusedAsAWhole()
    {
        var row = Row("Zz Fixture Wing", "Artifact — Equipment",
            "Equipped creature gets +1/+1 and has ward {1}.\nEquip {1}", power: null, toughness: null);
        Refused(row).Should().ContainSingle().Which.Should().Contain("line 1").And.Contain("not read whole");
    }

    // CR 205.4f, 704.5k: its lines are read, but nothing puts the older world permanent into the graveyard.
    [Fact]
    public void AWorldPermanentIsRefusedUntilTheWorldRuleIsPerformed()
    {
        const string text = "Creatures with flying get +1/+1.";
        Refused(Row("Zz Fixture Aviary", "World Enchantment", text, power: null, toughness: null))
            .Should().ContainSingle().Which.Should().Contain("704.5k");
        DefinitionGenerator.Generate(Row("Zz Fixture Aviary", "Enchantment", text, power: null, toughness: null))
            .Card.Should().NotBeNull();

        var worlds = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.TypeLine.StartsWith("World ", StringComparison.Ordinal)).Select(row => row.Name).ToList();
        worlds.Should().NotBeEmpty().And.OnlyContain(name => CardImplementation.RefusalOf(name) != null);
    }

    [Fact]
    public void ANewCardWithOneUnreadLineGetsNoDefinition()
    {
        var card = Row("Zz Fixture Flyer", text: "Flying\nUnrecognized fixture line.");

        NewCards.IsNew(card).Should().BeTrue();
        Refused(card).Should().Equal("line 2 is not read whole by any family");
        KeywordsOf(Written(Row(card.Name, text: "Flying"))).Should().Equal("Flying");
    }

    [Fact]
    public void ALineOfAFamilyWithNoDefinitionForm_WritesNothing_AndNamesTheFamily()
    {
        var unearth = Row("Zz Unearth Fixture", text: "Unearth {2}");

        Refused(unearth).Should().ContainSingle().Which.Should().Contain("zone-keyword").And.Contain("no definition form");
    }

    [Fact]
    public void RadiantsDragoons_GeneratesEchoAndItsEntryAbility()
    {
        var row = Pool("Radiant's Dragoons");

        var generated = Written(row);
        generated.Lines.Select(line => line.Line).Should().Equal(1, 2);
        generated.Lines[0].Reading.Family.Should().Be("echo");
        CardImplementation.IsPlayable(row.Name, out var reason).Should().BeTrue(reason);
    }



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
    [InlineData("Card Name")]
    [InlineData("Definition")]
    [InlineData("Tarmogoy'f")]
    public void AReservedOrOccupiedDefinitionKeyIsRefused(string name) =>
        Refused(Row(name)).Should().ContainSingle().Which.Should().Contain("definition key");

    [Fact]
    public void AnUnrelatedCompiledTypeDoesNotClaimADataKey()
    {
        var row = Row("Definition Route");
        Written(row).ClassName.Should().Be("DefinitionRoute");
        var export = GenerateDefinitionsCommand.Generate([row], DefinitionForm.CSharp);
        export.Written.Should().BeEmpty();
        export.Refused.Should().ContainSingle().Which.Reason.Should().Contain("export class name");
    }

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

        ManaOf(game, land).Should().Equal(["{B}", "{U}"], "the copy has none of the host's own mana abilities (CR 707.2)");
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
