using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5985 step 1 — the prompt for what pays part of a spell's total cost
/// (convoke CR 702.51a, delve CR 702.66a, improvise CR 702.126a) offers every
/// object that alone can pay for one mana of what is left, says how many may
/// pay together as its maximum (so the list can be longer than the maximum),
/// and refuses an answer whose objects cannot each pay (CR 601.2h) instead of
/// dropping the ones that cannot. Real games through the facade, every answer a
/// wire command: a remote seat's refused answer leaves the same prompt open.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TotalCostPaymentMenuInAGameTests
{
    private static bool IsPartPayment(PromptDto p, string keyword) =>
        p.ExpectedKinds.Contains(nameof(ChoiceCommand)) && p.Label?.StartsWith(keyword + ":", StringComparison.Ordinal) == true;

    private static List<PromptDto> Asked(LiveTable t, string keyword)
    {
        lock (t.Prompts)
            return t.Prompts.Where(p => p.PlayerId == t.Alice.Id && IsPartPayment(p, keyword)).ToList();
    }

    private static List<Guid> Ids(PromptDto p) =>
        p.ChoiceOptions?.Select(o => o.Id).ToList()
        ?? (p.Candidates ?? Array.Empty<CardSnapshotDto>()).Select(c => c.InstanceId).ToList();

    private static Func<PromptDto, GameCommand?> Answer(string keyword, params ICard[] cards) =>
        p => IsPartPayment(p, keyword) ? new ChoiceCommand(p.ChoiceView!.Kind, cards.Select(c => c.InstanceId).ToList()) : null;

    private static List<Permanent> Named(LiveTable t, ZoneType zone, string name, Player? owner = null) =>
        (owner ?? t.Alice).Zones.GetZone(zone).GetCards().Where(c => c.Name == name).OfType<Permanent>().ToList();

    private static string[] Many(string name, int count) => Enumerable.Repeat(name, count).ToArray();

    // ── Convoke ─────────────────────────────────────────────────────────

    /// <summary>Ledev Guardian {3}{W}, convoke: five Savannah Lions can each pay
    /// for one mana, but only four of them are paid for. All five are offered;
    /// the player keeps back the one they like (before this the list was cut at
    /// four, and the player had no say which).</summary>
    [Fact]
    public async Task LedevGuardian_FiveLions_AreAllOffered_AtMostFourMayBeChosen()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Ledev Guardian"], Battlefield: Many("Savannah Lions", 5)), new Seat());
        var guardian = t.In(t.Alice, ZoneType.Hand, "Ledev Guardian");
        var lions = Named(t, ZoneType.Battlefield, "Savannah Lions");
        t.ChoiceAnswer = Answer("Convoke", lions[0], lions[1], lions[3], lions[4]);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        var prompt = Asked(t, "Convoke").Should().ContainSingle().Subject;
        Ids(prompt).Should().BeEquivalentTo(lions.Select(l => l.InstanceId), "each Lion can pay for {1} or {W} (CR 702.51a)");
        (prompt.ChoiceView!.Min, prompt.ChoiceView.Max).Should().Be((0, 4), "{3}{W} is four mana");
        lions.Select(l => l.IsTapped).Should().Equal([true, true, false, true, true], "exactly the four the player named");
        guardian.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>Stoke the Flames {2}{R}{R}, convoke, three Savannah Lions, Raging
    /// Goblin and one Mountain. The Lions can only pay {1}: two of them and the
    /// Goblin (for {R}) pay together, the Mountain pays the other {R}. All four
    /// creatures are offered; three may be chosen.</summary>
    [Fact]
    public async Task Stoke_AColourOnlyOneCreaturePays_IsOffered_AndTheMostIsWhatCanPayTogether()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Stoke the Flames"], Battlefield: [.. Many("Savannah Lions", 3), "Raging Goblin", "Mountain"]),
            new Seat());
        var stoke = t.In(t.Alice, ZoneType.Hand, "Stoke the Flames");
        var lions = Named(t, ZoneType.Battlefield, "Savannah Lions");
        var goblin = Named(t, ZoneType.Battlefield, "Raging Goblin").Single();
        var mountain = Named(t, ZoneType.Battlefield, "Mountain").Single();
        t.ChoiceAnswer = Answer("Convoke", lions[0], lions[1], goblin);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(stoke)));

        t.Problems.Should().BeEmpty();
        var prompt = Asked(t, "Convoke").Should().ContainSingle().Subject;
        Ids(prompt).Should().BeEquivalentTo(new[] { lions[0], lions[1], lions[2], goblin }.Select(c => c.InstanceId));
        prompt.ChoiceView!.Max.Should().Be(3, "a third Lion would pay for nothing: the {R}{R} are red");
        (lions[0].IsTapped, lions[1].IsTapped, lions[2].IsTapped, goblin.IsTapped, mountain.IsTapped)
            .Should().Be((true, true, false, true, true));
        t.Bob.LifeTotal.Should().Be(16, "the spell resolved");
    }

    /// <summary>CR 601.2h — every answer that names objects which cannot each
    /// pay is refused and the prompt stays open; nothing is tapped for the
    /// refused answer. The table then gives its plain answer (the first
    /// object), and the cast goes through with that one Lion.</summary>
    [Theory]
    [InlineData("three Lions: only two of them can pay {2}", "only 2 of the 3")]
    [InlineData("more than the most", "4 chosen, between 0 and 3 allowed")]
    [InlineData("the same Lion twice", "the same option twice")]
    [InlineData("a creature of the opponent's", "not in the offered candidate set")]
    public async Task Stoke_AnAnswerThatCannotAllPay_IsRefused_AndThePromptStaysOpen(string answer, string why)
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Stoke the Flames"], Battlefield: [.. Many("Savannah Lions", 3), "Raging Goblin", .. Many("Mountain", 3)]),
            new Seat(Battlefield: ["Savannah Lions"]));
        var stoke = t.In(t.Alice, ZoneType.Hand, "Stoke the Flames");
        var lions = Named(t, ZoneType.Battlefield, "Savannah Lions");
        var goblin = Named(t, ZoneType.Battlefield, "Raging Goblin").Single();
        var theirs = Named(t, ZoneType.Battlefield, "Savannah Lions", t.Bob).Single();
        ICard[] picks = answer switch
        {
            "three Lions: only two of them can pay {2}" => [lions[0], lions[1], lions[2]],
            "more than the most" => [lions[0], lions[1], lions[2], goblin],
            "the same Lion twice" => [lions[0], lions[0]],
            _ => [theirs],
        };
        var refusedOnce = false;
        t.ChoiceAnswer = p =>
        {
            if (!IsPartPayment(p, "Convoke") || refusedOnce) return null;
            refusedOnce = true;
            return Answer("Convoke", picks)(p);
        };

        await t.RunAsync(t.InMain(() => LiveTable.Cast(stoke)));

        t.Problems.Should().ContainSingle().Which.Should().StartWith("ChoiceCommand rejected").And.Contain(why);
        Asked(t, "Convoke").Should().ContainSingle("the refusal leaves the same prompt open, and the plain answer is given on it");
        Named(t, ZoneType.Battlefield, "Savannah Lions").Concat([goblin]).Count(c => c.IsTapped)
            .Should().Be(1, "only the plain answer's creature is tapped: nothing was tapped for the refused one");
        theirs.IsTapped.Should().BeFalse();
        t.Bob.LifeTotal.Should().Be(16, "the cast went through with the plain answer");
    }

    /// <summary>Three seats: only the caster's own creatures can convoke (CR
    /// 702.51a "untapped creature you control", 109.5).</summary>
    [Fact]
    public async Task Convoke_ThreeSeats_OnlyTheCastersCreaturesAreOffered()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Ledev Guardian"], Battlefield: [.. Many("Savannah Lions", 2), "Plains", "Plains"]),
            new Seat(Battlefield: Many("Savannah Lions", 2)),
            new Seat(Battlefield: Many("Savannah Lions", 2)));
        var guardian = t.In(t.Alice, ZoneType.Hand, "Ledev Guardian");
        var lions = Named(t, ZoneType.Battlefield, "Savannah Lions");
        t.ChoiceAnswer = Answer("Convoke", lions.ToArray());

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        var prompt = Asked(t, "Convoke").Should().ContainSingle().Subject;
        Ids(prompt).Should().BeEquivalentTo(lions.Select(l => l.InstanceId));
        prompt.ChoiceView!.Max.Should().Be(2);
        guardian.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Improvise ───────────────────────────────────────────────────────

    /// <summary>Kappa Cannoneer {5}{U}, improvise: seven artifacts can pay, five
    /// may (improvise pays only {1}, CR 702.126a).</summary>
    [Fact]
    public async Task KappaCannoneer_SevenArtifacts_AreAllOffered_AtMostFiveMayBeChosen()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Kappa Cannoneer"], Battlefield: [.. Many("Ornithopter", 7), "Island"]), new Seat());
        var kappa = t.In(t.Alice, ZoneType.Hand, "Kappa Cannoneer");
        var thopters = Named(t, ZoneType.Battlefield, "Ornithopter");
        t.ChoiceAnswer = Answer("Improvise", thopters.Take(5).ToArray());

        await t.RunAsync(t.InMain(() => LiveTable.Cast(kappa)));

        t.Problems.Should().BeEmpty();
        var prompt = Asked(t, "Improvise").Should().ContainSingle().Subject;
        Ids(prompt).Should().BeEquivalentTo(thopters.Select(a => a.InstanceId));
        prompt.ChoiceView!.Max.Should().Be(5, "the total has five generic mana");
        thopters.Count(a => a.IsTapped).Should().Be(5);
        kappa.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Delve ───────────────────────────────────────────────────────────

    /// <summary>Gurmag Angler {6}{B}: eight cards can each pay for {1}, six may.</summary>
    [Fact]
    public async Task GurmagAngler_EightCards_AreAllOffered_AtMostSixMayBeChosen()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Gurmag Angler"], Battlefield: ["Swamp"],
                Graveyard: ["Opt", "Opt", "Shock", "Shock", "Grizzly Bears", "Craw Wurm", "Forest", "Llanowar Elves"]),
            new Seat());
        var angler = t.In(t.Alice, ZoneType.Hand, "Gurmag Angler");
        var graveyard = t.Alice.Zones.Graveyard.GetCards().ToList();
        t.ChoiceAnswer = Answer("Delve", graveyard.Take(6).ToArray());

        await t.RunAsync(t.InMain(() => LiveTable.Cast(angler)));

        t.Problems.Should().BeEmpty();
        var prompt = Asked(t, "Delve").Should().ContainSingle().Subject;
        Ids(prompt).Should().BeEquivalentTo(graveyard.Select(c => c.InstanceId));
        (prompt.ChoiceView!.Min, prompt.ChoiceView.Max).Should().Be((0, 6));
        graveyard.Take(6).Should().OnlyContain(c => c.Zone == ZoneType.Exile);
        graveyard.Skip(6).Should().OnlyContain(c => c.Zone == ZoneType.Graveyard, "the two the player kept back");
        angler.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 601.2h — too many, the same card twice, a card of someone
    /// else's graveyard: refused, the prompt left open, nothing exiled for the refused
    /// answer.</summary>
    [Theory]
    [InlineData("seven", "7 chosen, between 0 and 6 allowed")]
    [InlineData("twice", "the same option twice")]
    [InlineData("theirs", "not in the offered candidate set")]
    public async Task GurmagAngler_AnAnswerOutsideTheMenu_IsRefused_AndThePromptStaysOpen(string answer, string why)
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Gurmag Angler"], Battlefield: Many("Swamp", 6),
                Graveyard: ["Opt", "Opt", "Shock", "Shock", "Grizzly Bears", "Craw Wurm", "Forest", "Llanowar Elves"]),
            new Seat(Graveyard: ["Opt"]));
        var angler = t.In(t.Alice, ZoneType.Hand, "Gurmag Angler");
        var graveyard = t.Alice.Zones.Graveyard.GetCards().ToList();
        var theirs = t.Bob.Zones.Graveyard.GetCards().Single();
        ICard[] picks = answer switch
        {
            "seven" => graveyard.Take(7).ToArray(),
            "twice" => [graveyard[0], graveyard[0]],
            _ => [theirs],
        };
        var refusedOnce = false;
        t.ChoiceAnswer = p =>
        {
            if (!IsPartPayment(p, "Delve") || refusedOnce) return null;
            refusedOnce = true;
            return Answer("Delve", picks)(p);
        };

        await t.RunAsync(t.InMain(() => LiveTable.Cast(angler)));

        t.Problems.Should().ContainSingle().Which.Should().StartWith("ChoiceCommand rejected").And.Contain(why);
        Asked(t, "Delve").Should().ContainSingle("the refusal leaves the same prompt open, and the plain answer is given on it");
        t.Alice.Zones.Exile.GetCards().Should().ContainSingle("only the plain answer's card: nothing was exiled for the refused one");
        theirs.Zone.Should().Be(ZoneType.Graveyard);
        angler.Zone.Should().Be(ZoneType.Battlefield);
    }
}
