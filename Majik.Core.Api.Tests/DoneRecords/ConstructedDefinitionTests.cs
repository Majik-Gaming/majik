using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using ManaCost = Majik.Core.ValueObjects.ManaCost;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>#6319 — what <see cref="ConstructedDefinitionComparison"/> refuses on a real deck-built card, with one
/// installed object removed, doubled or changed, against its own record. Each card is a different build route.</summary>
[Trait("Category", "Guard")]
public sealed class ConstructedDefinitionTests
{
    private const string TextBinder = "Fyndhorn Elder";
    private const string NamedFactory = "Alloy Myr";
    private const string Generated = "Ancient Den";
    private const string Tower = "Command Tower";
    private const string LibraryPermissions = "Thundermane Dragon";
    private const string LinkedCreatureType = "Herald's Horn";

    [Theory]
    [InlineData(TextBinder)]
    [InlineData(NamedFactory)]
    [InlineData(Generated)]
    [InlineData(Tower)]
    [InlineData("Spinning Wheel")]
    [InlineData("Alpine Meadow")]
    [InlineData("Amrou Seekers")]
    [InlineData("Orgg")]
    [InlineData("Bloodscale Prowler")]
    [InlineData("Path of Ancestry")]
    [InlineData("Explore")]
    [InlineData("Anger")]
    [InlineData(LibraryPermissions)]
    [InlineData(LinkedCreatureType)]
    public void TheBuiltCardHasWhatItsLinesDefine(string name) => Problems(name).Should().BeEmpty();

    // CR 605.1a. The three guards that ran before this one passed a card built with no abilities at all.
    [Theory]
    [InlineData(TextBinder)]
    [InlineData(NamedFactory)]
    [InlineData(Generated)]
    public void ACardBuiltWithNoAbilitiesNamesItsLine(string name) =>
        Problems(name, Empty).Should().Contain(p => p.StartsWith(name, StringComparison.Ordinal)
            && p.Contains("line 1", StringComparison.Ordinal) && p.Contains("not installed", StringComparison.Ordinal));

    // CR 106.1
    [Fact]
    public void AManaAbilityOfAnotherAmountIsNotTheLine() => Problems(TextBinder, (card, owner) =>
    {
        Remove(card, card.AbilitiesOfEveryFace.OfType<ManaAbility>());
        card.AddAbility(new ManaAbility(card, owner, ManaCost.Parse("G")));
    }).Should().ContainSingle().Which.Should().Contain("not installed");

    // CR 106.1
    [Fact]
    public void AFiveColourLineThatLosesOneColourFails() => Problems(Tower, (card, _) =>
        Remove(card, [card.AbilitiesOfEveryFace.OfType<ManaAbility>().First(a => a.ManaGenerated == ManaCost.Parse("R"))]))
        .Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));

    // CR 605.1a: "{T}: Add {G}{G}." must not match a card that makes any other mana as well.
    [Fact]
    public void ACardThatAlsoMakesAnotherColourHasALeftOver() => Problems(TextBinder, (card, owner) =>
        card.AddAbility(new ManaAbility(card, owner, ManaCost.Parse("R"))))
        .Should().ContainSingle().Which.Should().Contain("a mana ability no printed line accounts for");

    // CR 113.7: an ability of another card, or one an effect gave, is not the card's own.
    [Fact]
    public void AnAbilityOfAnotherCardIsNotUsedForTheLine()
    {
        var problems = new List<string>();
        Card? neighbour = null;
        var rows = new[] { NamedFactory, TextBinder }.Select(EmbeddedCardRepository.Shared.GetByName).ToArray();
        NamedDeckBuild.Visit(rows!, (row, _, built, seat) =>
        {
            var card = Assert.IsAssignableFrom<Card>(built);
            if (neighbour is null)
            {
                neighbour = card;
                return;
            }
            Remove(card, card.AbilitiesOfEveryFace.OfType<ManaAbility>());
            card.AddAbility(new ManaAbility(neighbour, seat, ManaCost.Parse("GG")));
            problems.AddRange(Run(row, card, seat));
        });
        problems.Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));
    }

    // CR 602.1, 702.54a: the numbered keyword and the static rule are the card's, for the number and the filter printed.
    [Fact]
    public void ABloodthirstMarkerOfAnotherNumberOrNoneFails()
    {
        Problems("Bloodscale Prowler", (card, _) => Remove(card, card.AbilitiesOfEveryFace.OfType<KeywordAbility>()
            .Where(k => k.Keyword == "Bloodthirst"))).Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));
        Problems("Bloodscale Prowler", (card, owner) =>
        {
            Remove(card, card.AbilitiesOfEveryFace.OfType<KeywordAbility>().Where(k => k.Keyword == "Bloodthirst"));
            card.AddAbility(BloodthirstReplacement.Marker(card, owner, 2));
        }).Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));
    }

    // CR 509.1b: Amrou Seekers' restriction is a registration of the card, with the colours it names.
    [Fact]
    public void AStaticRuleThatIsMissingOrChangedFails()
    {
        Problems("Amrou Seekers", (card, _) =>
        {
            foreach (var entry in card.BattlefieldRegistrationsMade.ToList()) card.RemoveBattlefieldRegistration(entry);
        }).Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));
        Problems("Amrou Seekers", (card, _) =>
        {
            foreach (var entry in card.BattlefieldRegistrationsMade.ToList()) card.RemoveBattlefieldRegistration(entry);
            card.AddBattlefieldRegistration(() => () => { });
        }).Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));
    }

    [Fact]
    public void AGraveyardStaticRegistrationOnTheBattlefieldFails()
    {
        Problems("Anger", (card, _) =>
        {
            var entry = Assert.Single(card.BattlefieldRegistrationsMade);
            Assert.Equal(ZoneType.Graveyard, entry.Zone);
            card.RemoveBattlefieldRegistration(entry);
            card.InstallBattlefieldRegistration(new Cards.BattlefieldRegistrations.Entry(entry.Register, entry.FaceOrdinal));
        }).Should().Contain(p => p.Contains("not installed: a graveyard registration", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(typeof(LibraryTopLookDef), 2)]
    [InlineData(typeof(LibraryTopCreatureHasteDef), 3)]
    public void AZonePermissionNeedsItsRegistrationOnThePrintedFace(Type frameType, int line)
    {
        Visit(LibraryPermissions, (row, card, seat) =>
        {
            var entry = card.BattlefieldRegistrationsMade.Single(r => r.PrintedFrame?.GetType() == frameType);
            card.RemoveBattlefieldRegistration(entry);
            Check();

            card.InstallBattlefieldRegistration(new(entry.Register, faceOrdinal: 1)
            {
                PrintedFrame = entry.PrintedFrame,
            });
            Check();

            void Check() => Run(row, card, seat).Should().ContainSingle().Which.Should()
                .Contain($"line {line}").And.Contain("not installed: a battlefield registration of the line");
        });
    }

    [Theory]
    [InlineData(typeof(LibraryTopLookDef), 2)]
    [InlineData(typeof(LibraryTopCreatureHasteDef), 3)]
    public void AZonePermissionNeedsTheMarkerItsLineInstalled(Type frameType, int line)
    {
        Visit(LibraryPermissions, (row, card, seat) =>
        {
            var entry = card.BattlefieldRegistrationsMade.Single(r => r.PrintedFrame?.GetType() == frameType);
            card.RemoveBattlefieldRegistration(entry);
            var original = card.AbilitiesOfEveryFace.ToHashSet(ReferenceEqualityComparer.Instance);
            var context = new FrameBuildContext(card, new CardBuildContext(seat, row, seat.Game!.Services), 0);
            entry.PrintedFrame!.Materialize(context);
            var unattached = card.AbilitiesOfEveryFace.Single(ability => !original.Contains(ability));
            card.RemoveAbility(unattached);

            Run(row, card, seat).Should().ContainSingle().Which.Should().Contain($"line {line}")
                .And.Contain("not installed: a battlefield registration of the line");
        });
    }

    [Fact]
    public void ACorrectMarkerDoesNotCoverTheWrongZonePermission()
    {
        Visit(LibraryPermissions, (row, card, seat) =>
        {
            var entry = card.BattlefieldRegistrationsMade.Single(r => r.PrintedFrame is LibraryTopCreatureHasteDef);
            card.RemoveBattlefieldRegistration(entry);
            Remove(card, card.AbilitiesOfEveryFace.OfType<LibraryTopCreatureHasteDef.Permission>());
            var frame = Assert.IsType<LibraryTopCreatureHasteDef>(entry.PrintedFrame);
            var context = new FrameBuildContext(card, new CardBuildContext(seat, row, seat.Game!.Services), 0);
            context.WhileOnBattlefield(frame, new LibraryTopCreatureHasteDef.Permission(frame.MinimumPower), new ZonePlayPermission
            {
                From = ZoneType.Library,
                CreaturePower = new CostSpellFilter.CreaturePower(
                    new ObjectFilter.PowerCompared(frame.MinimumPower + 1, AtLeast: true)),
                GrantsCastHaste = true,
            });

            Run(row, card, seat).Should().ContainSingle().Which.Should().Contain("line 3")
                .And.Contain("not installed: a battlefield registration of the line");
        });
    }

    // CR 602.1: Spinning Wheel's five colours and its tap ability are each used once.
    [Fact]
    public void ASpinningWheelThatLosesOneColourFails() => Problems("Spinning Wheel", (card, _) =>
        Remove(card, card.AbilitiesOfEveryFace.OfType<ManaAbility>().Take(1)))
        .Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));

    // The definition route: a record that is not the line's reading is not declared.
    [Fact]
    public void ADefinitionThatDeclaresAnotherReadingIsNotDeclared() => Problems(Generated, (card, _) =>
    {
        var definition = card.Definition!;
        var other = new CardDefinition(definition.Name, definition.Layout, Seq.Of(
            new FaceDef(definition.Faces[0].Printed, Seq.Of<AbilityDef>(new TapManaDef(Seq.Of("{U}"))))), definition.DefinitionKey);
        card.PrintedBuild = other;
    }).Should().Contain(p => p.Contains("not declared", StringComparison.Ordinal));

    // CR 614.1c, 712.6: the replacement belongs to the face the line is printed on.
    [Fact]
    public void AnEntryReplacementThatIsMissingOrOnAnotherFaceFails()
    {
        Problems("Alpine Meadow", (card, owner) => RemoveReplacements(card, owner)).Should().NotBeEmpty();
        Problems("Alpine Meadow", (card, owner) => OnAnotherFace(card, owner)).Should().NotBeEmpty();
    }

    [Fact]
    public void ALinkedEntryChoiceIsComparedIndependentlyOfItsReaders() =>
        Problems(LinkedCreatureType, RemoveReplacements).Should().ContainSingle().Which.Should()
            .Contain("line 1").And.Contain("not installed: the replacement");

    [Fact]
    public void ALinkedDiscountWithAnotherAmountFailsItsPrintedLine() => Problems(LinkedCreatureType, (card, _) =>
    {
        var modifier = Assert.Single(card.AbilitiesOfEveryFace.OfType<CostModifierAbility>());
        card.RemoveAbility(modifier);
        card.AddAbility(new CostModifierAbility(modifier.Definition with { Generic = 2 }));
    }).Should().ContainSingle().Which.Should().Contain("line 2").And.Contain("not installed: CostModifierAbility");

    // CR 113.2c: a card that prints a line twice needs it installed twice. The pool has no such mana line, so the
    // printed text is doubled over a real build.
    [Fact]
    public void OneInstallationDoesNotAnswerTwoOccurrences()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(TextBinder)!;
        var twice = new CardEntity
        {
            Name = row.Name, ManaCost = row.ManaCost, TypeLine = row.TypeLine, Power = row.Power, Toughness = row.Toughness,
            Layout = row.Layout, OracleText = row.OracleText + "\n" + row.OracleText,
        };
        var printed = CardRecords.All[row.Name];
        var record = new CardRecord(row.Name, CardRecords.TextHash(twice),
            [printed.Lines[0], printed.Lines[1], printed.Lines[1] with { Line = 2 }]);

        List<string> Compare(Action<Card, Player>? mutate)
        {
            var found = new List<string>();
            Visit(TextBinder, (_, card, seat) =>
            {
                mutate?.Invoke(card, seat);
                var report = new ConstructedLineReport();
                var build = new ConstructedLineBuild(twice, twice, card, seat, "text binder", record, null, report.Problems);
                build.Run(new ConstructedLineComparison(new ConstructedDefinitionComparison()), report);
                found.AddRange(report.Problems);
            });
            return found;
        }

        Compare(null).Should().ContainSingle().Which.Should().Contain("line 2").And.Contain("not installed");
        Compare((card, owner) => card.AddAbility(new ManaAbility(card, owner, ManaCost.Parse("GG")))).Should().BeEmpty();
    }

    // CR 305.6: the mana a basic land type gives is no printed line, and no leftover.
    [Fact]
    public void ABasicLandTypesOwnManaIsNotALeftOver() => Problems("Dryad Arbor").Should().BeEmpty();

    // The check installs nothing: the card, its replacements and its registrations are as they were.
    [Theory]
    [InlineData(Tower)]
    [InlineData("Alpine Meadow")]
    [InlineData("Amrou Seekers")]
    public void TheExpectedObjectsAreBuiltWithoutInstallingThem(string name) => Visit(name, (row, card, seat) =>
    {
        var before = (card.AbilitiesOfEveryFace.Count, seat.Game!.Services.Replacements.Count, card.BattlefieldRegistrationCount);
        var problems = Run(row, card, seat);
        (card.AbilitiesOfEveryFace.Count, seat.Game!.Services.Replacements.Count, card.BattlefieldRegistrationCount)
            .Should().Be(before);
        problems.Should().BeEmpty();
    });

    // CR 605.1a, 106.7: a "could produce" line is compared with what the engine builds, not by its definition alone.
    [Theory]
    [InlineData("Exotic Orchard")]
    [InlineData("Fellwar Stone")]
    [InlineData("Harvester Druid")]
    [InlineData("Naga Vitalist")]
    [InlineData("Quirion Explorer")]
    [InlineData("Reflecting Pool")]
    [InlineData("Star Compass")]
    [InlineData("Sylvok Explorer")]
    public void ACouldProduceLineWithNoManaAbilityOrAnotherOneFails(string name)
    {
        Problems(name).Should().BeEmpty();
        Problems(name, Empty).Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));
        Problems(name, (card, owner) =>
        {
            Remove(card, card.AbilitiesOfEveryFace.OfType<ManaAbility>());
            card.AddAbility(new ManaAbility(card, owner, ManaCost.Parse("G")));
        }).Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal));
    }

    // CR 106.7: the lands whose mana is read, and colours or types, are part of the line.
    [Theory]
    [InlineData("Reflecting Pool")]
    [InlineData("Exotic Orchard")]
    public void ACouldProduceLineOfAnotherSetFails(string name)
    {
        foreach (var lands in Enum.GetValues<ReflectedLands>())
            foreach (var colorsOnly in new[] { true, false })
            {
                var other = new ManaOutputSet.CouldProduce(lands, colorsOnly);
                var found = new List<string>();
                var same = false;
                Visit(name, (row, card, seat) =>
                {
                    same = card.AbilitiesOfEveryFace.OfType<ManaAbility>().First().Reads == other;
                    Remove(card, card.AbilitiesOfEveryFace.OfType<ManaAbility>());
                    foreach (var ability in OutputSetMana.Abilities((Permanent)card, seat, other)) card.AddAbility(ability);
                    found.AddRange(Run(row, card, seat));
                });
                if (same) found.Should().BeEmpty();
                else found.Should().Contain(p => p.Contains("not installed", StringComparison.Ordinal), $"{lands}, colours only {colorsOnly}");
            }
    }

    // What a frame builds is compared field by field: a pair of definitions that differ in one parameter builds
    // objects that are not the same (mana, price, damage, cost; cycling and equip).
    [Theory]
    [MemberData(nameof(WrongPairs))]
    public void AFrameWithOneParameterChangedBuildsAnotherObject(string label, AbilityDef printed, AbilityDef other) =>
        Visit(TextBinder, (row, card, seat) =>
        {
            var (left, right) = (Build(row, card, seat, printed), Build(row, card, seat, other));
            left.Should().NotBeEmpty(label);
            LiveBinding.Same(left[0], Build(row, card, seat, printed)[0]).Should().BeTrue($"{label}: the same record builds the same object");
            (left.Count != right.Count || !LiveBinding.Same(left[0], right[0])).Should().BeTrue(label);
        });

    public static TheoryData<string, AbilityDef, AbilityDef> WrongPairs() => new()
    {
        { "mana {G} for {R}", new TapManaDef(Seq.Of("{G}")), new TapManaDef(Seq.Of("{R}")) },
        { "mana {G} for {G}{G}", new TapManaDef(Seq.Of("{G}")), new TapManaDef(Seq.Of("{G}{G}")) },
        { "mana price {1} for {2}", new TapManaDef(Seq.Of("{G}"), new CostDef.Mana("{1}")), new TapManaDef(Seq.Of("{G}"), new CostDef.Mana("{2}")) },
        { "mana for two Elves versus three Elves",
            new TapManaDef(Seq.Of("{G}"), Tap: false, MaterialCost: new CostDef.TapPermanents(2, "Elves")),
            new TapManaDef(Seq.Of("{G}"), Tap: false, MaterialCost: new CostDef.TapPermanents(3, "Elves")) },
        { "mana for a creature versus a Goblin",
            new TapManaDef(Seq.Of("{R}"), Tap: false, MaterialCost: new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 1, "a creature")),
            new TapManaDef(Seq.Of("{R}"), Tap: false, MaterialCost: new CostDef.Sacrifice(ObjectFilter.Is(CardSubtype.Goblin), 1, "a Goblin")) },
        { "mana damage 1 for 2", new TapManaDef(Seq.Of("{G}"), DamageToController: 1), new TapManaDef(Seq.Of("{G}"), DamageToController: 2) },
        { "mana damage for none", new TapManaDef(Seq.Of("{G}"), DamageToController: 1), new TapManaDef(Seq.Of("{G}")) },
        { "mana price for damage", new TapManaDef(Seq.Of("{G}"), new CostDef.Mana("{1}")), new TapManaDef(Seq.Of("{G}"), DamageToController: 1) },
        { "mana with five lands for four lands",
            new TapManaDef(Seq.Of("{C}{C}"), ActivationCondition: new ConditionDef.YouControlAtLeast(5, ObjectFilter.Is(CardType.Land))),
            new TapManaDef(Seq.Of("{C}{C}"), ActivationCondition: new ConditionDef.YouControlAtLeast(4, ObjectFilter.Is(CardType.Land))) },
        { "mana for Dragon creatures versus Goblin creatures",
            new TapManaDef(Seq.Of("{G}"), SpendOnly: new SpendOnlyDef(CostSpellFilter.CreatureOfSubtype(CardSubtype.Dragon))),
            new TapManaDef(Seq.Of("{G}"), SpendOnly: new SpendOnlyDef(CostSpellFilter.CreatureOfSubtype(CardSubtype.Goblin))) },
        { "mana for Dragon creatures versus unrestricted",
            new TapManaDef(Seq.Of("{G}"), SpendOnly: new SpendOnlyDef(CostSpellFilter.CreatureOfSubtype(CardSubtype.Dragon))),
            new TapManaDef(Seq.Of("{G}")) },
        { "mana rider scry 1 for scry 2",
            new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity(), Rider: new ManaRiderDef.ScryWhenCreatureSharesType(1)),
            new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity(), Rider: new ManaRiderDef.ScryWhenCreatureSharesType(2)) },
        { "mana grants haste to Dragon versus Goblin creatures",
            new TapManaDef(Seq.Of("{R}"), Rider: new ManaRiderDef.HasteForCreatureSubtype(CardSubtype.Dragon)),
            new TapManaDef(Seq.Of("{R}"), Rider: new ManaRiderDef.HasteForCreatureSubtype(CardSubtype.Goblin)) },
        { "mana grants haste versus plain mana",
            new TapManaDef(Seq.Of("{R}"), Rider: new ManaRiderDef.HasteForCreatureSubtype(CardSubtype.Dragon)),
            new TapManaDef(Seq.Of("{R}")) },
        { "equip {1} for {2}", new EquipDef("{1}"), new EquipDef("{2}") },
        { "cycling {2} for {3}", new CyclingDef(new CostDef.Mana("{2}")), new CyclingDef(new CostDef.Mana("{3}")) },
    };

    // CR 113.7: the same definition on another card is that card's ability.
    [Fact]
    public void TheSameFrameOnAnotherCardIsAnotherObject()
    {
        var rows = new[] { TextBinder, NamedFactory }.Select(EmbeddedCardRepository.Shared.GetByName).ToArray();
        var built = new List<IAbility>();
        NamedDeckBuild.Visit(rows!, (row, _, card, seat) =>
            built.Add(Build(row, Assert.IsAssignableFrom<Card>(card), seat, new TapManaDef(Seq.Of("{G}")))[0]));
        built.Should().HaveCount(2);
        LiveBinding.Same(built[0], built[1]).Should().BeFalse();
    }

    // A closure keeps what it captured: another number, text, card or player is another object.
    [Fact]
    public void ACapturedVariableThatDiffersIsAnotherObject()
    {
        Func<int> Number(int n) => () => n;
        Func<string> Text(string t) => () => t;
        Func<object> Thing(object o) => () => o;
        LiveBinding.Same(Number(1), Number(1)).Should().BeTrue();
        LiveBinding.Same(Number(1), Number(2)).Should().BeFalse();
        LiveBinding.Same(Text("a"), Text("b")).Should().BeFalse();
        Visit(TextBinder, (_, card, seat) =>
        {
            LiveBinding.Same(Thing(card), Thing(card)).Should().BeTrue();
            LiveBinding.Same(Thing(card), Thing(seat)).Should().BeFalse();
            LiveBinding.Same(Thing(seat), Thing(seat.Game!.Players.First(p => !ReferenceEquals(p, seat)))).Should().BeFalse();
        });
    }

    private static List<IAbility> Build(CardEntity row, Card card, Player seat, AbilityDef definition)
    {
        var host = new ListHost();
        var context = new FrameBuildContext(card, new CardBuildContext(seat, row, seat.Game!.Services), 0, host);
        DefinitionBuild.MaterializeFace(CardDefinition.Land(row.Name).Build(),
            new FaceDef(SeedFaces.Printed(SeedFaces.RowFace(row)), Seq.Of(definition)), context, seat, markers: true);
        return host.Abilities;
    }

    private sealed class ListHost : IFrameHost
    {
        internal List<IAbility> Abilities { get; } = [];

        public void Add(IAbility ability) => Abilities.Add(ability);

        public void Replace<TIntent>(IReplacementEffect<TIntent> replacement, IAbility? requirement) where TIntent : class { }

        public void WhileInZone(ZoneType zone, Func<Action> register) { }
    }

    private static void Empty(Card card, Player owner)
    {
        Remove(card, card.AbilitiesOfEveryFace.ToList());
        foreach (var entry in card.BattlefieldRegistrationsMade.ToList()) card.RemoveBattlefieldRegistration(entry);
    }

    private static void Remove(Card card, IEnumerable<IAbility> abilities)
    {
        foreach (var ability in abilities.ToList()) card.RemoveAbility(ability);
    }

    private static void RemoveReplacements(Card card, Player owner)
    {
        var bus = owner.Game!.Services.Replacements;
        foreach (var entry in bus.Registered<ZoneMoveIntent>().Where(r => ReferenceEquals(bus.MadeFor(r), card)).ToList())
            bus.Unregister(entry);
    }

    private static void OnAnotherFace(Card card, Player owner)
    {
        var bus = owner.Game!.Services.Replacements;
        foreach (var entry in bus.Registered<ZoneMoveIntent>().Where(r => ReferenceEquals(bus.MadeFor(r), card)).ToList())
        {
            bus.Unregister(entry);
            bus.RegisterFor(card, new FaceReplacement<ZoneMoveIntent>(card, 1, entry is FaceReplacement<ZoneMoveIntent> f ? f.Inner : entry));
        }
    }

    private static List<string> Problems(string name, Action<Card, Player>? mutate = null)
    {
        var problems = new List<string>();
        Visit(name, (row, card, seat) =>
        {
            mutate?.Invoke(card, seat);
            problems.AddRange(Run(row, card, seat));
        });
        return problems;
    }

    private static List<string> Run(CardEntity row, Card card, Player seat)
    {
        var report = new ConstructedLineReport();
        var build = new ConstructedLineBuild(row, row.CanonicalRow ?? row, card, seat,
            ConstructedLines.Route(card, row.CanonicalRow ?? row), CardRecords.All[row.Name], null, report.Problems);
        foreach (var comparison in ConstructedLineComparison.Discover()) build.Run(comparison, report);
        return report.Problems;
    }

    private static void Visit(string name, Action<CardEntity, Card, Player> visit)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, _, built, seat) => visit(row, Assert.IsAssignableFrom<Card>(built), seat));
    }
}
