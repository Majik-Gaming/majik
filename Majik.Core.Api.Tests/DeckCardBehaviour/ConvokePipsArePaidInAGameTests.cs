using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #3923 — a creature tapped for convoke pays {1} or one mana of its colour
/// (CR 702.51a), which includes a half of a hybrid pip (CR 107.4e) and a
/// Phyrexian pip of its colour (CR 107.4f). The caster announces the
/// nonhybrid cost and any life (CR 601.2b) before the total is locked in.
/// Real games, some through <see cref="GameFacade"/>: Merrow Skyswimmer ({3}{W/U}{W/U}), Guardian of Vitu-Ghazi
/// ({6}{G}{W}) and, since no card prints a Phyrexian convoke cost, a test
/// creature with convoke.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ConvokePipsArePaidInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static Card InHand(TestGame game, Player player, string name) => game.Place(player, name, ZoneType.Hand);

    private static Creature TestConvoker(TestGame game, Player player, string cost)
    {
        var card = new Creature("Test Convoker", cost, 2, 2);
        card.ChangeOwner(player);
        card.AddAbility(new KeywordAbility("Convoke", card, player));
        return game.Place(player, card, ZoneType.Hand);
    }

    // Answers the next choice with the option labelled `label`.
    private static void Announce(TestGame game, Player player, string label, List<string>? offered = null) =>
        game.Script(player).QueueChoice(o =>
        {
            offered?.AddRange(o.Select(x => x.ToString()!));
            return new[] { o.Single(x => x.ToString() == label) };
        });

    private static void TapAll(TestGame game, Player player) => game.Script(player).QueueChoice(o => o);

    [Theory]
    [InlineData("Savannah Lions", "Savannah Lions")]
    [InlineData("Savannah Lions", "Merfolk of the Pearl Trident")]
    [InlineData("Merfolk of the Pearl Trident", "Merfolk of the Pearl Trident")]
    public async Task MerrowSkyswimmer_TwoCreaturesPayTheHybridPips_AndManaPaysThree(string first, string second)
    {
        using var game = new TestGame();
        var merrow = InHand(game, game.Alice, "Merrow Skyswimmer");
        var one = Put(game, game.Alice, first);
        var two = Put(game, game.Alice, second);
        game.AddMana(game.Alice, "{C}{C}{C}");
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, merrow)).Should().BeTrue("CR 702.51a: the creatures pay the hybrid pips");

        (one.IsTapped, two.IsTapped).Should().Be((true, true));
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        merrow.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task MerrowSkyswimmer_CreaturesOfNeitherColour_PayOnlyGeneric_AndNothingIsTappedOnRefusal()
    {
        using var game = new TestGame();
        var merrow = InHand(game, game.Alice, "Merrow Skyswimmer");
        var one = Put(game, game.Alice, "Grizzly Bears");
        var two = Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "{C}{C}{C}");

        (await game.CastAsync(game.Alice, merrow)).Should().BeFalse("{1}{W/U}{W/U} is not paid with {C}{C}{C}");

        merrow.Zone.Should().Be(ZoneType.Hand);
        (one.IsTapped, two.IsTapped).Should().Be((false, false), "CR 734.1");
        game.Alice.ManaPool.Total.Should().Be(3);
    }

    [Fact]
    public async Task MerrowSkyswimmer_TheAnnouncedHalvesAreBinding()
    {
        using var game = new TestGame();
        var merrow = InHand(game, game.Alice, "Merrow Skyswimmer");
        var lions = Put(game, game.Alice, "Savannah Lions");
        var other = Put(game, game.Alice, "Savannah Lions");
        game.AddMana(game.Alice, "{W}{W}{U}{U}{C}{C}{C}");
        var offered = new List<string>();
        Announce(game, game.Alice, "pay {3}{U}{U}", offered);
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, merrow)).Should().BeTrue();

        offered.Should().BeEquivalentTo("pay {3}{W}{W}", "pay {3}{W}{U}", "pay {3}{U}{U}");
        (lions.IsTapped, other.IsTapped).Should().Be((true, true), "they pay generic mana");
        // {1}{U}{U} of the announced {3}{U}{U} was left, so no {U} remains.
        game.Alice.ManaPool.Blue.Should().Be(0);
        game.Alice.ManaPool.Total.Should().Be(4);
    }

    // A bot takes the first way listed, so it taps no creature it need not.
    [Fact]
    public async Task MerrowSkyswimmer_WhatManaAlonePaysIsListedFirst()
    {
        using var game = new TestGame();
        var merrow = InHand(game, game.Alice, "Merrow Skyswimmer");
        Put(game, game.Alice, "Savannah Lions");
        game.AddMana(game.Alice, "{U}{U}{C}{C}{C}");
        var offered = new List<string>();
        Announce(game, game.Alice, "pay {3}{U}{U}", offered);
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, merrow)).Should().BeTrue();

        // {W}{U} needs the Lions to tap; {U}{U} does not.
        offered.Should().Equal("pay {3}{U}{U}", "pay {3}{W}{U}");
    }

    [Theory]
    [InlineData("{C}{C}{C}{C}{C}{C}{W}")]
    [InlineData("{C}{C}{C}{C}{C}{C}{G}")]
    public async Task GuardianOfVituGhazi_AMulticolouredCreaturePaysTheColourTheManaCannot(string mana)
    {
        using var game = new TestGame();
        var guardian = InHand(game, game.Alice, "Guardian of Vitu-Ghazi");
        var wolf = Put(game, game.Alice, "Watchwolf");
        game.AddMana(game.Alice, mana);
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, guardian)).Should().BeTrue("Watchwolf pays {G} or {W} (CR 702.51a)");

        wolf.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData("{W}{G}", false)]
    [InlineData("{W}{G}{G}", true)]
    public async Task LedevGuardian_AManaCreaturePaysOnce(string mana, bool cast)
    {
        using var game = new TestGame();
        var ledev = InHand(game, game.Alice, "Ledev Guardian");
        var elves = Put(game, game.Alice, "Llanowar Elves");
        game.AddMana(game.Alice, mana);
        if (cast) TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, ledev)).Should().Be(cast, "the Elves tap once: {3}{W} is four");

        elves.IsTapped.Should().Be(cast);
        game.Alice.ManaPool.Total.Should().Be(cast ? 0 : 2);
    }

    [Fact]
    public async Task MerrowSkyswimmer_ThreeSeats_OnlyTheCastersCreaturesPay_ABorrowedOneAmongThem()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Carol);
        var merrow = InHand(game, game.Carol, "Merrow Skyswimmer");
        var borrowed = ScenarioKit.Steal(game, game.Bob, game.Carol, "Savannah Lions");
        var own = Put(game, game.Carol, "Savannah Lions");
        var theirs = Put(game, game.Alice, "Savannah Lions");
        game.AddMana(game.Carol, "{C}{C}{C}");
        IReadOnlyList<object>? offered = null;
        game.Script(game.Carol).QueueChoice(o => offered = o);

        (await game.CastAsync(game.Carol, merrow)).Should().BeTrue();

        offered.Should().BeEquivalentTo(new object[] { borrowed, own }, "CR 109.5: creatures you control");
        (borrowed.IsTapped, own.IsTapped, theirs.IsTapped).Should().Be((true, true, false));
    }

    [Fact]
    public async Task MerrowSkyswimmer_ACreatureLeftUntappedCanStillMakeItsMana()
    {
        using var game = new TestGame();
        var merrow = InHand(game, game.Alice, "Merrow Skyswimmer");
        var one = Put(game, game.Alice, "Savannah Lions");
        var two = Put(game, game.Alice, "Savannah Lions");
        var elves = Put(game, game.Alice, "Llanowar Elves");
        game.AddMana(game.Alice, "{C}{C}{G}");
        game.Script(game.Alice).QueueChoice(o => o.Where(x => !ReferenceEquals(x, elves)).ToList());

        (await game.CastAsync(game.Alice, merrow)).Should().BeTrue();

        (one.IsTapped, two.IsTapped, elves.IsTapped).Should().Be((true, true, false));
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    // ── Through the facade, with the commands a client sends ────────────

    private static Func<PromptDto, GameCommand?> Answers(string announce, params ICard[] tap) => p =>
    {
        if (p.ChoiceOptions?.FirstOrDefault(o => o.Label == announce) is { } option)
            return new ChoiceCommand(p.ChoiceView!.Kind, [option.Id]);
        return p.Label?.StartsWith("Convoke:", StringComparison.Ordinal) == true
            ? new ChoiceCommand(p.ChoiceView!.Kind, tap.Select(c => c.InstanceId).ToList())
            : null;
    };

    private static LiveTable MerrowTable() => LiveTable.Create(
        new Seat(Hand: ["Merrow Skyswimmer"],
            Battlefield: ["Plains", "Island", "Island", "Island", "Island", "Savannah Lions", "Savannah Lions"]),
        new Seat());

    private static List<Permanent> Named(LiveTable t, string name) =>
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == name).ToList();

    [Fact]
    public async Task MerrowSkyswimmer_OverTheWire_TheHalvesAreAnnounced_ThenTheCreaturesChosen()
    {
        var t = MerrowTable();
        var merrow = t.In(t.Alice, ZoneType.Hand, "Merrow Skyswimmer");
        t.ChoiceAnswer = Answers("pay {3}{U}{U}", Named(t, "Savannah Lions").Cast<ICard>().ToArray());

        await t.RunAsync(t.InMain(() => LiveTable.Cast(merrow)), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        var announcement = t.Prompts.Single(p => p.ChoiceOptions?.Any(o => o.Label == "pay {3}{W}{U}") == true);
        announcement.ChoiceOptions!.Select(o => o.Label).Should()
            .BeEquivalentTo("pay {3}{W}{W}", "pay {3}{W}{U}", "pay {3}{U}{U}");
        announcement.ExpectedKinds.Should().Contain(nameof(CancelCastCommand), "nothing is paid yet (CR 734.1)");
        merrow.Zone.Should().Be(ZoneType.Battlefield);
        Named(t, "Savannah Lions").Should().OnlyContain(c => c.IsTapped);
        Named(t, "Island").Count(c => c.IsTapped).Should().BeGreaterThanOrEqualTo(2, "{U}{U} was announced");
    }

    [Fact]
    public async Task MerrowSkyswimmer_CancelledAtTheAnnouncement_PaysNothing()
    {
        var t = MerrowTable();
        var merrow = t.In(t.Alice, ZoneType.Hand, "Merrow Skyswimmer");
        t.ChoiceAnswer = p => p.ChoiceOptions?.Any(o => o.Label == "pay {3}{U}{U}") == true
            ? new CancelCastCommand()
            : null;

        await t.RunAsync(t.InMain(() => LiveTable.Cast(merrow)), maxTurns: 1);

        merrow.Zone.Should().Be(ZoneType.Hand);
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(c => !c.IsTapped);
    }

    // ── Phyrexian (a test creature; no card prints one) ─────────────────

    [Fact]
    public async Task Phyrexian_TheCreaturePaysThePip_WithNoLifeLost()
    {
        using var game = new TestGame();
        var spell = TestConvoker(game, game.Alice, "{W/P}");
        var lions = Put(game, game.Alice, "Savannah Lions");
        var offered = new List<string>();
        Announce(game, game.Alice, "pay {W}", offered);
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        offered.Should().BeEquivalentTo("pay {W}", "pay 2 life");
        lions.IsTapped.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Phyrexian_LifeAnnounced_IsPaidOnce_AndNothingIsTappedForThePip()
    {
        using var game = new TestGame();
        var spell = TestConvoker(game, game.Alice, "{1}{W/P}");
        var lions = Put(game, game.Alice, "Savannah Lions");
        game.AddMana(game.Alice, "{C}");
        Announce(game, game.Alice, "pay {1} and 2 life");
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        game.Alice.LifeTotal.Should().Be(18, "CR 107.4f: 2 life, once");
        lions.IsTapped.Should().BeTrue("it pays the {1}");
        game.Alice.ManaPool.Total.Should().Be(1, "the {C} was not needed");
    }

    [Fact]
    public async Task Phyrexian_OnlyLifeCanPay_NothingIsAsked_AndTheCreaturePaysGeneric()
    {
        using var game = new TestGame();
        var spell = TestConvoker(game, game.Alice, "{1}{W/P}");
        var lions = Put(game, game.Alice, "Savannah Lions");
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        game.Alice.LifeTotal.Should().Be(18);
        lions.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 601.2b then 601.2f — a pip paid with life is announced
    /// before the total, so a minimum applies to the mana left: Trinisphere
    /// makes it {3}, of which the creature pays one.</summary>
    [Theory]
    [InlineData("{C}", false)]
    [InlineData("{C}{C}", true)]
    public async Task Phyrexian_UnderTrinisphere_LifeLeavesThreeManaToPay(string mana, bool cast)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Trinisphere");
        var spell = TestConvoker(game, game.Alice, "{W/P}");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, mana);
        if (cast) TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().Be(cast);

        (game.Alice.LifeTotal, bears.IsTapped).Should().Be(cast ? (18, true) : (20, false));
    }

    [Fact]
    public async Task Phyrexian_TooLittleLife_NeedsTheCreatureOrMana()
    {
        using var game = new TestGame(alice: new(Life: 1));
        var spell = TestConvoker(game, game.Alice, "{W/P}");
        Put(game, game.Alice, "Savannah Lions");
        TapAll(game, game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue("CR 119.4: life cannot be paid, the Lions pay {W}");

        game.Alice.LifeTotal.Should().Be(1);
    }
}
