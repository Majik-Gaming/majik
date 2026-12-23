using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// The corners of a cast for a flashback cost (CR 702.34a): when and with which targets it is offered, costs that take
/// permanents, X, taxes and reductions, a flashback an effect gives beside the printed one, and where the card goes.
/// Every cast is one the engine offers, paid from lands.
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("When a flashback is offered, its targets, taxes, X and payment, which no line game shows.")]
public sealed class FlashbackCornersInAGameTests(ITestOutputHelper output)
{
    private static IReadOnlyList<PriorityAction.CastSpell> Offers(TestGame game, Player self, ICard card) =>
        [.. OfferedPriorityActions.For(game.Context(self), game.Services.Effects).OfType<PriorityAction.CastSpell>()
            .Where(cast => ReferenceEquals(cast.Card, card))];

    private static void Lands(TestGame game, Player player, params (string Name, int Count)[] lands)
    {
        foreach (var (name, count) in lands)
            for (var i = 0; i < count; i++) game.Place(player, name);
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    // CR 702.34a, 307.1, 304.1 — flashback changes where and for what the card is cast, not when.
    [Theory]
    [InlineData("Firebolt", false)]
    [InlineData("Geistflame", true)]
    public void ItIsOfferedAtTheCardsOwnTiming(string name, bool anyTime)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Graveyard);
        Lands(game, game.Alice, ("Mountain", 5));
        game.SetTurn(game.Alice);
        Offers(game, game.Alice, card).Should().ContainSingle();

        game.SetTurn(game.Bob);
        Offers(game, game.Alice, card).Should().HaveCount(anyTime ? 1 : 0);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        Offers(game, game.Alice, card).Should().HaveCount(anyTime ? 1 : 0);
    }

    // CR 601.2a, 601.2c — the card is on the stack when its targets are chosen: it is no card in the graveyard.
    [Theory]
    [InlineData("Dryad's Revival", "Forest")]
    [InlineData("Mystic Retrieval", "Mountain")]
    public async Task ASpellCastFromTheGraveyard_IsNoTargetForItself(string name, string land)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Graveyard);
        Lands(game, game.Alice, (land, 6));
        game.SetTurn(game.Alice);
        Offers(game, game.Alice, card).Should().BeEmpty("nothing else is in the graveyard");

        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([bolt]);
        (await game.ActAsync(game.Alice, Offers(game, game.Alice, card).Single())).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates.Should().Equal(bolt);
        await game.ResolveAsync();
        (bolt.Zone, card.Zone).Should().Be((ZoneType.Hand, ZoneType.Exile));
    }

    // CR 601.2c, 601.2h — the target is chosen before the creatures are sacrificed.
    [Fact]
    public async Task DreadReturn_CannotReturnACreatureItsOwnCostSacrifices()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Dread Return", ZoneType.Graveyard);
        var bears = Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToList();
        game.SetTurn(game.Alice);
        Offers(game, game.Alice, card).Should().BeEmpty("no creature card is in the graveyard yet");

        var wurm = game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        game.Place(game.Bob, "Serra Angel", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([wurm]);
        IReadOnlyList<object>? asked = null;
        game.Script(game.Alice).QueueChoice(options => { asked = options; return [bears[4], bears[1], bears[3]]; });
        (await game.ActAsync(game.Alice, Offers(game, game.Alice, card).Single())).Should().BeTrue();

        game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates.Should().Equal(wurm);
        asked.Should().BeEquivalentTo(bears, "any three of the five may be named");
        bears.Where(b => b.Zone == ZoneType.Graveyard).Should().BeEquivalentTo([bears[4], bears[1], bears[3]]);
        await game.ResolveAsync();
        (wurm.Zone, card.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Exile));
    }

    // CR 305.7, 608.2b — with Blood Moon out, Dryad Arbor is a Mountain and still a creature: the target and the cost.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LavaDart_WhoseTargetIsTheMountainItSacrifices_DoesNotResolve_AndIsExiled(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var card = game.Place(game.Alice, "Lava Dart", ZoneType.Graveyard);
        var arbor = game.Place(game.Alice, "Dryad Arbor");
        Offers(game, game.Alice, card).Should().BeEmpty("there is no Mountain");
        game.Enter(game.Bob, "Blood Moon");
        game.Script(game.Alice).QueueTargets([arbor]);

        (await game.ActAsync(game.Alice, Offers(game, game.Alice, card).Single())).Should().BeTrue();
        arbor.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        game.Players.Should().OnlyContain(p => p.LifeTotal == 20);
    }

    // CR 601.2f-h — a tax is added to a flashback cost with no mana, and a creature may make the mana it is then
    // sacrificed with (mana abilities are activated before costs are paid, CR 601.2g).
    [Fact]
    public async Task ATaxedDreadReturn_IsPaidByACreatureThatIsThenSacrificed()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Dread Return", ZoneType.Graveyard);
        var wurm = game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        Offers(game, game.Alice, card).Should().BeEmpty("nothing pays {1}");

        var elves = Ready(game, game.Alice, "Llanowar Elves");
        game.Leave(game.Alice.Zones.Battlefield.GetCards().First(c => c.Name == "Grizzly Bears"), ZoneType.Exile);
        game.Script(game.Alice).QueueTargets([wurm]);
        (await game.ActAsync(game.Alice, Offers(game, game.Alice, card).Single())).Should().BeTrue();
        elves.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        (wurm.Zone, card.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Exile));
    }

    // CR 107.3a, 601.2f — X is announced for the flashback cost, and a tax leaves less for it.
    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 3)]
    public async Task DevilsPlay_XIsWhatTheFlashbackCostLeaves(bool taxed, int most)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = game.Place(game.Alice, "Devil's Play", ZoneType.Graveyard);
        Lands(game, game.Alice, ("Mountain", 7));
        if (taxed) game.Place(game.Bob, "Thalia, Guardian of Thraben");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Alice).QueueX(most + 1);
        var offered = Offers(game, game.Alice, card).Single();
        (await game.ActAsync(game.Alice, offered)).Should().BeFalse("seven lands do not pay for one more");
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(game.Alice).DiscardQueuedAnswers();

        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Alice).QueueX(most);
        (await game.ActAsync(game.Alice, Offers(game, game.Alice, card).Single())).Should().BeTrue();
        await game.ResolveAsync();

        game.Carol.LifeTotal.Should().Be(20 - most);
        card.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(p => p.IsTapped);
    }

    // CR 118.9d, 601.2f — a reduction of the spell reduces the generic mana of its flashback cost.
    [Fact]
    public async Task AReductionAppliesToTheFlashbackCost()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Think Twice", ZoneType.Graveyard);
        Lands(game, game.Alice, ("Island", 2));
        Lands(game, game.Alice, ("Swamp", 0));
        Offers(game, game.Alice, card).Should().BeEmpty();
        game.Place(game.Alice, "Goblin Electromancer");
        game.Place(game.Alice, "Island", ZoneType.Library);

        (await game.ActAsync(game.Alice, Offers(game, game.Alice, card).Single())).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Hand.Count.Should().Be(1);
    }

    // CR 118.9, 601.2b — a flashback given to the card has the mana cost for its price and none of the printed parts.
    [Fact]
    public async Task AGivenFlashback_IsOfferedBesideThePrintedOne_AndTakesNoSacrifice()
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, "Dread Return", ZoneType.Graveyard);
        var wurm = game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears");
        Lands(game, game.Alice, ("Swamp", 4));
        game.SetTurn(game.Alice);
        card.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        var offers = Offers(game, game.Alice, card);
        offers.Select(o => o.AlternativeCost!.AlternativeManaCost).Should()
            .BeEquivalentTo([ManaCost.Zero, ManaCost.Parse("{2}{B}{B}")]);

        game.Script(game.Alice).QueueTargets([wurm]);
        (await game.ActAsync(game.Alice, offers.Single(o => !o.AlternativeCost!.AlternativeManaCost.IsZero))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Grizzly Bears").Should().Be(3);
        (wurm.Zone, card.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Exile));
    }

    // CR 702.34a — "exile this card instead of putting it anywhere else any time it would leave the stack": the hand too.
    [Fact]
    public async Task AFlashbackSpellReturnedToHandFromTheStack_IsExiled()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Geistflame", ZoneType.Graveyard);
        var remand = game.Place(game.Bob, "Remand", ZoneType.Hand);
        game.Place(game.Bob, "Island", ZoneType.Library);
        Lands(game, game.Alice, ("Mountain", 4));
        Lands(game, game.Bob, ("Island", 2));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.ActAsync(game.Alice, Offers(game, game.Alice, card).Single())).Should().BeTrue();
        (await game.CastAsync(game.Bob, remand, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        game.Bob.LifeTotal.Should().Be(20);
        game.Alice.Zones.Hand.Count.Should().Be(0);
    }

    // One spell cast twice in a turn, from the hand and then from the graveyard, at two and at four seats.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastFromTheHandAndThenFlashedBack_EachResolutionActsAfresh(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var (you, foe) = (game.Alice, game.Players[^1]);
        Lands(game, you, ("Island", 14), ("Mountain", 6));
        foreach (var player in game.Players)
            for (var i = 0; i < 12; i++) game.Place(player, "Forest", ZoneType.Library);
        game.SetTurn(you);

        async Task Cast(ICard card, params object[] targets)
        {
            if (targets.Length > 0) game.Script(you).QueueTargets(targets);
            (await game.ActAsync(you, Offers(game, you, card).Single())).Should().BeTrue();
            await game.ResolveAsync();
        }

        // CR 509.1b — each cast makes its own creature unblockable, for everyone.
        var attackers = new[] { Ready(game, you, "Grizzly Bears"), Ready(game, you, "Hill Giant") };
        var wall = (Permanent)game.Place(foe, "Wall of Stone");
        var dodge = game.Place(you, "Artful Dodge", ZoneType.Hand);
        await Cast(dodge, attackers[0]);
        Blocks(wall, attackers[0]).Should().BeFalse();
        Blocks(wall, attackers[1]).Should().BeTrue();
        await Cast(dodge, attackers[1]);
        Blocks(wall, attackers[1]).Should().BeFalse();
        dodge.Zone.Should().Be(ZoneType.Exile);
        Offers(game, you, dodge).Should().BeEmpty();

        // CR 601.2c — "up to two" may be one, or none.
        var ownBlocker = (Permanent)game.Place(you, "Wall of Stone");
        var theirAttacker = (Permanent)game.Place(foe, "Craw Wurm");
        var third = (Permanent)game.Place(foe, "Grizzly Bears");
        var unhurt = Ready(game, you, "Craw Wurm");
        var post = game.Place(you, "Abandon the Post", ZoneType.Hand);
        await Cast(post, third);
        Blocks(third, unhurt).Should().BeFalse();
        Blocks(wall, unhurt).Should().BeTrue();
        await Cast(post, wall);
        Blocks(wall, unhurt).Should().BeFalse();
        Blocks(ownBlocker, theirAttacker).Should().BeTrue();
        post.Zone.Should().Be(ZoneType.Exile);

        // CR 701.17a — every player mills, all of a short library.
        foreach (var card in game.Players[1].Zones.Library.GetCards().Skip(7).ToList()) game.Players[1].Zones.Library.RemoveCard(card);
        var chill = game.Place(you, "Chill of Foreboding", ZoneType.Hand);
        await Cast(chill);
        game.Players.Select(p => p.Zones.Library.Count).Should().Equal(game.Players.Select((_, i) => i == 1 ? 2 : 7));
        await Cast(chill);
        game.Players.Select(p => p.Zones.Library.Count).Should().Equal(game.Players.Select((_, i) => i == 1 ? 0 : 2));
        game.Players.Should().OnlyContain(p => !p.HasLost, "an empty library loses only at a draw (CR 104.3c)");
        chill.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 701.25a — a surveil looks at no more cards than there are, and the flashed-back card is not among the graveyard's.
    [Fact]
    public async Task OtherworldlyGaze_FlashedBack_SurveilsAShortLibraryOfItsCasterOnly()
    {
        using var game = new TestGame();
        var gaze = game.Place(game.Alice, "Otherworldly Gaze", ZoneType.Graveyard);
        var top = new[] { "Forest", "Swamp" }.Select(n => game.Place(game.Alice, n, ZoneType.Library)).ToList();
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Forest", ZoneType.Library);
        Lands(game, game.Alice, ("Island", 2));
        game.SetTurn(game.Bob);
        game.Script(game.Alice).QueueSurveilDecision(new Majik.Core.Keywords.SurveilAction.SurveilDecision([top[0], top[1]], []));

        (await game.ActAsync(game.Alice, Offers(game, game.Alice, gaze).Single())).Should().BeTrue("it is an instant (CR 304.1)");
        await game.ResolveAsync();

        game.Alice.Zones.Library.Count.Should().Be(0);
        game.Alice.Zones.Graveyard.GetCards().Should().BeEquivalentTo(top);
        game.Bob.Zones.Library.Count.Should().Be(3);
        gaze.Zone.Should().Be(ZoneType.Exile);
    }

    private static bool Blocks(Permanent blocker, Permanent attacker) =>
        Majik.Core.Combat.BlockLegality.CanBlock((Creature)blocker, (Creature)attacker, out _);

    [Fact]
    public void TheOfferNamesTheWholeFlashbackCost()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears");
        Lands(game, game.Alice, ("Swamp", 2), ("Mountain", 1));
        game.Place(game.Alice, "Dread Return", ZoneType.Graveyard);
        game.Place(game.Alice, "Crippling Fatigue", ZoneType.Graveyard);
        game.Place(game.Alice, "Lava Dart", ZoneType.Graveyard);
        game.SetTurn(game.Alice);

        PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).CastOptions!
            .Select(option => option.Label).Should().BeEquivalentTo(
                "Flashback — Sacrifice three creatures", "Flashback — {1}{B}, Pay 3 life", "Flashback — Sacrifice a Mountain");
    }

    // The payment searches stay bounded when a cost takes creatures of a wide board that also makes the mana.
    [Theory]
    [InlineData("Dread Return")]
    [InlineData("Battle Screech")]
    public async Task OnAWideBoard_ThePaymentSearchIsBounded(string name)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Graveyard);
        var wurm = game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Sphere of Resistance");
        for (var i = 0; i < 40; i++) Ready(game, game.Alice, i % 2 == 0 ? "Savannah Lions" : "Grizzly Bears");
        for (var i = 0; i < 6; i++) Ready(game, game.Alice, "Llanowar Elves");
        for (var i = 0; i < 4; i++) Ready(game, game.Alice, "Birds of Paradise");
        for (var i = 0; i < 3; i++) Ready(game, game.Alice, "Avacyn's Pilgrim");
        Lands(game, game.Alice, ("Forest", 1), ("Plains", 1));
        game.SetTurn(game.Alice);
        if (name == "Dread Return") game.Script(game.Alice).QueueTargets([wurm]);

        ManaPaymentResolver.ResetSearchStates();
        var offer = Offers(game, game.Alice, card).Single();
        output.WriteLine($"{name}: offer {ManaPaymentResolver.SearchStatesTotal} states");
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(40_000);
        ManaPaymentResolver.ResetSearchStates();
        (await game.ActAsync(game.Alice, offer)).Should().BeTrue();
        output.WriteLine($"{name}: cast {ManaPaymentResolver.SearchStatesTotal} states");
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(40_000);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
    }
}
