using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>#6318 — the deliberate failures of <see cref="ConstructedTriggers"/>: a real deck-built card, with one
/// installation removed, doubled or changed, against its own record.</summary>
[Trait("Category", "Guard")]
public sealed class ConstructedTriggerTests
{
    private const string Thor = "Thor Odinson";
    private const string Sword = "Bonesplitter";
    private const string Familiar = "Filigree Familiar";

    [Theory]
    [InlineData(Thor)]
    [InlineData(Sword)]
    [InlineData("Mistform Ultimus")]
    [InlineData("Nagao, Bound by Honor")]
    public void TheBuiltCardHasEveryPrintedOccurrence(string name) =>
        Visit(name, (row, card, record) => Check(row, card, record).Problems.Should().BeEmpty());

    [Fact]
    public void LosingOneOfTwoProwessTriggersOrMarkersFails() => Visit(Thor, (row, card, record) =>
    {
        var triggers = ConstructedTriggers.Own(card).ToList();
        Check(row, card, record, triggers: triggers.Skip(1).ToList())
            .Problems.Should().ContainSingle().Which.Should().Contain("no installed Prowess  trigger");

        var abilities = card.AbilitiesOfEveryFace.ToList();
        abilities.Remove(abilities.OfType<KeywordAbility>().Last(k => k.Keyword == "Prowess"));
        Check(row, card, record, abilities: abilities)
            .Problems.Should().ContainSingle().Which.Should().Contain("no installed Prowess occurrence");
    });

    [Fact]
    public void AnEquipAtAnotherCostOrWithARestrictionOrMissingFails() => Visit(Sword, (row, card, record) =>
    {
        var equip = card.AbilitiesOfEveryFace.OfType<EquipActivatedAbility>().Single();
        void Fails(IAbility? instead, string why) => Check(row, card, record,
                abilities: card.AbilitiesOfEveryFace.Where(a => a != equip).Concat(instead is null ? [] : [instead]).ToList())
            .Problems.Should().ContainSingle().Which.Should().Contain(why);

        Fails(null, "no installed equip ability");
        Fails(new EquipActivatedAbility((Permanent)card, "{9}"), "the cost differs");
        Fails(new EquipActivatedAbility((Permanent)card, equip.EquipCost, attachRestriction: _ => false),
            "the attachment target or the cost's provider differs");
    });

    [Fact]
    public void AFrameTriggerMissingDoubledOrOnAnotherEventFails() => Visit(Familiar, (row, card, record) =>
    {
        var dies = ConstructedTriggers.Own(card).Single(t => t.Program is TriggerProgram.FrameProgram);
        var frame = ((TriggerProgram.FrameProgram)dies.Program!).Frame;
        var entry = ConstructedTriggers.Own(card).Single(t => t != dies);

        // The death trigger alone is gone: the entry trigger may not stand for it.
        var without = Check(row, card, record, triggers: [entry]);
        without.Replay.Should().Contain(line => line.Number == 2 && line.UntypedOnly);
        var another = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), frame.Effect, frame.Targets)
            .Build(card, card.Owner!);
        Check(row, card, record, triggers: [entry, another]).Replay.Should().Contain(line => line.Number == 2);
        Check(row, card, record, triggers: [another]).Problems
            .Should().Contain(problem => problem.Contains("line 2") && problem.Contains("no installed trigger is this one"));

        var doubled = frame.Build(card, card.Owner!);
        Check(row, card, record, triggers: [entry, dies, doubled]).Problems
            .Should().ContainSingle().Which.Should().StartWith($"{Familiar}: installed twice");
    });

    [Fact]
    public void AClosureThatIsNotThereLeavesTheLineWithoutAGame() => Visit(Familiar, (row, card, record) =>
    {
        // Line 1 is a factory's closure. Without it only the typed death trigger is left, which it may not borrow.
        var dies = ConstructedTriggers.Own(card).Single(t => t.Program is TriggerProgram.FrameProgram);
        var findings = Check(row, card, record, triggers: [dies]);

        findings.Problems.Concat(Unmatched(findings.Replay, card, dies))
            .Should().ContainSingle(problem => problem.Contains("line 1"));
    });

    [Fact]
    public void AKeywordActivationIsNotLentToANamedLine()
    {
        Visit(Sword, (row, card, record) =>
        {
            var consumed = new HashSet<IAbility>(ReferenceEqualityComparer.Instance);
            ConstructedTriggers.Check(row, card, record, consumed);
            var equip = card.AbilitiesOfEveryFace.OfType<EquipActivatedAbility>().Single();
            consumed.Should().Contain(equip);

            var sites = ActivationReplay.Sites(card).ToArray();
            var game = nameof(ActivationReplayGames.EquipsBonesplitter);
            var method = typeof(ActivationReplayGames).GetMethod(game)!;
            var claim = new LineProofClaim($"{nameof(ActivationReplayGames)}.{game}", [], Method: method);
            var replay = new ActivationReplay(claims: new[] { claim }.ToLookup(_ => (Sword, 1)));
            var named = new ReplayLine(1, "{T}: A named activation.", 0, new FaceParagraph(1, "{T}: A named activation."),
                [claim.Test]);

            var (matched, problems) = replay.Match(Sword, [named], sites.ToDictionary(s => s.Site, s => s.Paragraph),
                sites.Where(s => consumed.Contains(s.Ability)).Select(s => s.Site).ToHashSet());

            matched.Should().BeEmpty();
            problems.Should().ContainSingle().Which.Should().Contain("no game depends on an installed ability");

            // The game does depend on the equip ability: only the keyword's claim on it keeps the line from it.
            replay.Match(Sword, [named], sites.ToDictionary(s => s.Site, s => s.Paragraph), new HashSet<ActivationSite>())
                .Matched.Should().ContainKey(1);
        });
    }

    private static IEnumerable<string> Unmatched(IReadOnlyList<ReplayLine> lines, Card card, TriggeredAbility only)
    {
        var sites = ActivationReplay.Sites(card).ToArray();
        return new ActivationReplay().Match(Familiar, lines, sites.ToDictionary(s => s.Site, s => s.Paragraph),
            sites.Where(s => s.Ability != only).Select(s => s.Site).ToHashSet()).Problems;
    }

    private static TriggerFindings Check(CardEntity row, Card card, CardRecord record,
        IReadOnlyList<TriggeredAbility>? triggers = null, IReadOnlyList<IAbility>? abilities = null) =>
        ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(ReferenceEqualityComparer.Instance),
            triggers, abilities);

    private static void Visit(string name, Action<CardEntity, Card, CardRecord> visit)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, _, built, _) => visit(row, Assert.IsAssignableFrom<Card>(built), CardRecords.All[name]));
    }
}
