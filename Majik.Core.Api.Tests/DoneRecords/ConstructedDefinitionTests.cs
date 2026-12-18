using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Layers;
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

    [Theory]
    [InlineData(TextBinder)]
    [InlineData(NamedFactory)]
    [InlineData(Generated)]
    [InlineData(Tower)]
    [InlineData("Spinning Wheel")]
    [InlineData("Alpine Meadow")]
    [InlineData("Amrou Seekers")]
    [InlineData("Bloodscale Prowler")]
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

    // CR 614.1c, 712.8: the replacement belongs to the face the line is printed on.
    [Fact]
    public void AnEntryReplacementThatIsMissingOrOnAnotherFaceFails()
    {
        Problems("Alpine Meadow", (card, owner) => RemoveReplacements(card, owner)).Should().NotBeEmpty();
        Problems("Alpine Meadow", (card, owner) => OnAnotherFace(card, owner)).Should().NotBeEmpty();
    }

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
