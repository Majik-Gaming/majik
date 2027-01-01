using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>What the printed words of these cards say beyond their line games, at two and four seats: Flametongue
/// Yearling, Restrain, Rith's Charm, Phoenix of Ash and Sentinel's Eyes.</summary>
public sealed class CharacteristicModesAndEscapeRulesInAGameTests
{
    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static Permanent Body(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static Permanent OnBattlefield(Player player, string name) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Single(body => body.Name == name);

    private static void Move(TestGame game, Card card, ZoneType to)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, card.Zone, to);
    }

    // ── Flametongue Yearling ────────────────────────────────────────────

    /// <summary>CR 603.3d: the target is not optional.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AloneTheYearlingNamesItself(int seats)
    {
        using var game = Table(seats);
        var yearling = game.Place(game.Alice, "Flametongue Yearling", ZoneType.Hand);
        game.AddMana(game.Alice, "{R}{R}");
        IReadOnlyList<object> offered = [];
        game.Script(game.Alice).QueueTargetChoice(request => [(offered = request.LegalCandidates).Single()]);

        (await game.CastAsync(game.Alice, yearling)).Should().BeTrue();
        await game.ResolveAsync();

        offered.Should().Equal(yearling);
        yearling.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 702.33c, 614.1c: each time it is kicked is one counter, and the damage is the power it has then.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KickedTwiceItKillsAFourToughnessCreatureOfTheLastSeat(int seats)
    {
        using var game = Table(seats);
        var yearling = (Permanent)game.Place(game.Alice, "Flametongue Yearling", ZoneType.Hand);
        var baloth = Body(game, game.Players[^1], "Rumbling Baloth");
        game.AddMana(game.Alice, "{R}{R}{4}");
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargets([baloth]);

        (await game.CastAsync(game.Alice, yearling)).Should().BeTrue();
        await game.ResolveAsync();

        yearling.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        yearling.GetEffectivePower().Should().Be(4);
        baloth.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 608.2h: the power as the ability resolves, and the last one it had when it has left.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ThePowerIsReadAsTheTriggerResolves(int seats, bool leaves)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var yearling = (Permanent)game.Place(you, "Flametongue Yearling", ZoneType.Hand);
        var wurm = Body(game, game.Bob, "Craw Wurm");
        var answer = (Card)game.Place(you, leaves ? "Murder" : "Giant Growth", ZoneType.Hand);
        game.AddMana(you, leaves ? "{R}{R}{4}{1}{B}{B}" : "{R}{R}{G}");
        game.Script(you).QueueX(leaves ? 2 : 0);
        game.Script(you).QueueTargets([wurm]);
        game.Script(you).QueuePriority(PriorityAction.Pass);
        game.Script(you).QueuePriority(new PriorityAction.CastSpell(answer, []));
        game.Script(you).QueueTargets([yearling]);

        (await game.CastAsync(you, yearling)).Should().BeTrue();
        await game.ResolveAsync();

        answer.Zone.Should().Be(ZoneType.Graveyard, "it was cast in response to the trigger");
        yearling.Zone.Should().Be(leaves ? ZoneType.Graveyard : ZoneType.Battlefield);
        wurm.Zone.Should().Be(ZoneType.Graveyard, "four or five damage, not the two it has otherwise");
    }

    /// <summary>CR 702.33: without a cast there is no kicker.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PutOntoTheBattlefieldItHasNoCounter(int seats)
    {
        using var game = Table(seats);
        var wall = Body(game, game.Bob, "Wall of Stone");
        game.Script(game.Alice).QueueTargets([wall]);

        var yearling = (Permanent)game.Enter(game.Alice, "Flametongue Yearling");
        await game.ResolveAsync();

        yearling.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        wall.MarkedDamage.Should().Be(2);
    }

    /// <summary>CR 707.10: a copy of the kicked spell is kicked. CR 707.2: a token copy of the permanent isn't.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheSpellIsKickedAndACopyOfThePermanentIsNot(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var wall = Body(game, game.Bob, "Wall of Stone");
        var yearling = (Permanent)game.Place(you, "Flametongue Yearling", ZoneType.Hand);
        game.AddMana(you, "{R}{R}{4}");
        game.Script(you).QueueX(2);
        (await game.CastAsync(you, yearling)).Should().BeTrue();
        using (game.Game.EnterScope())
            Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, you);
        // The copy's trigger and then the original's each ask for a target. Four and four damage: one wall each.
        var second = Body(game, game.Bob, "Wall of Stone");
        game.Script(you).QueueTargets([wall]);
        game.Script(you).QueueTargets([second]);
        await game.ResolveAsync();

        var both = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(body => body.Name == "Flametongue Yearling").ToList();
        both.Should().HaveCount(2);
        both.Should().OnlyContain(body => body.Counters.Count(CounterType.PlusOnePlusOne) == 2);
        (wall.MarkedDamage, second.MarkedDamage).Should().Be((4, 4));

        var counterpart = game.Place(you, "Cackling Counterpart", ZoneType.Hand);
        game.AddMana(you, "{1}{U}{U}");
        game.Script(you).QueueTargets([yearling]);
        game.Script(you).QueueTargets([wall]);
        (await game.CastAsync(you, counterpart)).Should().BeTrue($"{string.Join("; ", game.Script(you).ActionsReversed)}");
        await game.ResolveAsync();

        var token = you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Single(body => body.Name == "Flametongue Yearling" && !both.Contains(body));
        token.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // ── Restrain ────────────────────────────────────────────────────────

    private static (Permanent Wurm, Permanent Bears) Attack(TestGame game)
    {
        var wurm = Body(game, game.Bob, "Craw Wurm");
        var bears = Body(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        LiveAttack.Declare(game.Bob, game.Alice, wurm, bears);
        return (wurm, bears);
    }

    private static int Dealt(TestGame game, Permanent source, object to, bool combat)
    {
        using var scope = game.Game.EnterScope();
        return PrintedModeOutcome.Dealt(game, source, to, combat);
    }

    /// <summary>CR 601.2c: no attacking creature, no Restrain.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RestrainNeedsAnAttacker(int seats)
    {
        using var game = Table(seats);
        Body(game, game.Bob, "Craw Wurm");
        var restrain = game.Place(game.Alice, "Restrain", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{W}");

        (await game.CastAsync(game.Alice, restrain)).Should().BeFalse();

        restrain.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>CR 615.1: all combat damage of that creature this turn, to anybody, and no other damage.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RestrainStopsThatCreaturesCombatDamageForTheWholeTurn(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var blocker = Body(game, you, "Wall of Stone");
        var walker = Body(game, you, "Jace Beleren");
        var (wurm, bears) = Attack(game);
        var restrain = game.Place(you, "Restrain", ZoneType.Hand);
        game.AddMana(you, "{2}{W}");
        var hand = you.Zones.Hand.Count;
        (await game.CastAsync(you, restrain, wurm)).Should().BeTrue();
        wurm.Tap();
        wurm.Untap();
        await game.ResolveAsync();

        you.Zones.Hand.Count.Should().Be(hand, "Restrain left the hand and one card was drawn");
        foreach (var to in new object[] { you, game.Bob, blocker, walker })
        {
            Dealt(game, wurm, to, combat: true).Should().Be(0);
            Dealt(game, wurm, to, combat: false).Should().Be(3);
            Dealt(game, bears, to, combat: true).Should().Be(3);
        }

        using (game.Game.EnterScope())
        {
            LiveAttack.End(game.Bob);
            LiveAttack.Declare(game.Bob, you, wurm);
        }

        Dealt(game, wurm, you, combat: true).Should().Be(0, "the second combat of the turn");
    }

    /// <summary>CR 506.4, 608.2b: the target is no attacking creature any more, so nothing at all happens.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task RestrainDoesNothingWhenItsCreatureStoppedAttacking(int seats, bool left)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var (wurm, _) = Attack(game);
        var restrain = game.Place(you, "Restrain", ZoneType.Hand);
        game.AddMana(you, "{2}{W}");
        (await game.CastAsync(you, restrain, wurm)).Should().BeTrue();
        var (hand, library) = (you.Zones.Hand.Count, you.Zones.Library.Count);
        if (left) Move(game, wurm, ZoneType.Exile);
        else
            using (game.Game.EnterScope()) LiveAttack.End(game.Bob);
        await game.ResolveAsync();

        (you.Zones.Hand.Count, you.Zones.Library.Count).Should().Be((hand, library), "no card is drawn");
        restrain.Zone.Should().Be(ZoneType.Graveyard);
        if (!left) Dealt(game, wurm, you, combat: true).Should().Be(3);
    }

    // ── Rith's Charm ────────────────────────────────────────────────────

    private static async Task<ICard> CharmAgainst(TestGame game, Func<IReadOnlyList<ICard>, ICard> source)
    {
        var you = game.Alice;
        var charm = game.Place(you, "Rith's Charm", ZoneType.Hand);
        game.AddMana(you, "{R}{G}{W}");
        game.Script(you).QueueMode(2);
        game.Script(you).QueueFromPile(source);
        (await game.CastAsync(you, charm)).Should().BeTrue();
        return charm;
    }

    /// <summary>CR 609.7a: a permanent spell is still the chosen source as the permanent it becomes.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellNamedByRithsCharmStaysNamedAsThePermanentItBecomes(int seats)
    {
        using var game = Table(seats);
        var (you, foe) = (game.Alice, game.Bob);
        var pyromancer = (Permanent)game.Place(foe, "Prodigal Pyromancer", ZoneType.Hand);
        var other = Body(game, foe, "Hill Giant");
        game.SetTurn(foe);
        game.AddMana(foe, "{2}{R}");
        (await game.CastAsync(foe, pyromancer)).Should().BeTrue();

        await CharmAgainst(game, offered => offered.Single(card => ReferenceEquals(card, pyromancer)));
        await game.ResolveAsync();

        pyromancer.Zone.Should().Be(ZoneType.Battlefield);
        foreach (var combat in new[] { false, true })
        foreach (var to in game.Players)
        {
            Dealt(game, pyromancer, to, combat).Should().Be(0);
            Dealt(game, other, to, combat).Should().Be(3);
        }
    }

    /// <summary>CR 609.7a: the source is chosen as the mode resolves and isn't a target, so it may have arrived after the
    /// cast, and one that can't be targeted is offered too.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RithsCharmAsksForItsSourceOnlyAsItResolves(int seats)
    {
        using var game = Table(seats);
        var bogle = Body(game, game.Bob, "Slippery Bogle");
        Permanent? late = null;
        IReadOnlyList<ICard>? offered = null;
        await CharmAgainst(game, cards => (offered = cards).Single(card => ReferenceEquals(card, late)));
        offered.Should().BeNull("nothing is chosen while it is cast");
        late = Body(game, game.Bob, "Hill Giant");

        await game.ResolveAsync();

        offered.Should().Contain(bogle);
        Dealt(game, late, game.Alice, combat: false).Should().Be(0);
        Dealt(game, bogle, game.Alice, combat: false).Should().Be(3);
    }

    /// <summary>CR 609.7a: an object an ability on the stack refers to may be named although it has left.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RithsCharmNamesASacrificedSourceOfAnAbility(int seats)
    {
        using var game = Table(seats);
        var (you, foe) = (game.Alice, game.Bob);
        var fanatic = Body(game, foe, "Mogg Fanatic");
        (await game.ActivateAsync(foe, fanatic.Abilities.OfType<IActivatedAbility>().Single(), you)).Should().BeTrue();
        fanatic.Zone.Should().Be(ZoneType.Graveyard);

        await CharmAgainst(game, offered => offered.Single(card => ReferenceEquals(card, fanatic)));
        await game.ResolveAsync();

        you.LifeTotal.Should().Be(20);
    }

    /// <summary>CR 614.16: a doubler of tokens beside the Saprolings.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RithsCharmsSaprolingsAreDoubled(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.Place(you, "Parallel Lives");
        var charm = game.Place(you, "Rith's Charm", ZoneType.Hand);
        game.AddMana(you, "{R}{G}{W}");
        game.Script(you).QueueMode(1);

        (await game.CastAsync(you, charm)).Should().BeTrue();
        await game.ResolveAsync();

        you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(body => body.IsToken).Should().HaveCount(6)
            .And.OnlyContain(body => body.GetEffectivePower() == 1 && body.GetEffectiveToughness() == 1);
    }

    // ── Phoenix of Ash and Sentinel's Eyes ──────────────────────────────

    private static PriorityAction.CastSpell Escape(Card card, string cost, int others) =>
        new(card, [], AlternativeCost: new EscapeAlternativeCost(ManaCost.Parse(cost), others, card));

    private static List<Card> Others(TestGame game, Player you, int count) =>
        Enumerable.Range(0, count).Select(_ => (Card)game.Place(you, "Opt", ZoneType.Graveyard)).ToList();

    private static bool Offered(TestGame game, Card card) =>
        KeywordLines.Offer(game, game.Alice).CastOptions!.Any(option => option.CardInstanceId == card.InstanceId);

    /// <summary>CR 702.138a: escape changes where and for what, not when.</summary>
    [Theory]
    [InlineData("Phoenix of Ash", "{2}{R}{R}", 2)]
    [InlineData("Phoenix of Ash", "{2}{R}{R}", 4)]
    [InlineData("Sentinel's Eyes", "{W}", 2)]
    [InlineData("Sentinel's Eyes", "{W}", 4)]
    public void AnEscapeIsOfferedOnlyWhenTheCardCouldBeCastFromTheHand(string name, string cost, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Body(game, you, "Grizzly Bears");
        var card = (Card)game.Place(you, name, ZoneType.Graveyard);
        Others(game, you, 3);
        game.AddMana(you, cost);
        game.SetTurn(game.Bob);

        Offered(game, card).Should().BeFalse("it is another player's turn");

        game.SetTurn(you);
        Offered(game, card).Should().BeTrue();
    }

    /// <summary>CR 702.138a, 601.2b: "other" cards: the card itself doesn't count, so with one too few it isn't offered
    /// and can't be cast.</summary>
    [Theory]
    [InlineData("Phoenix of Ash", "{2}{R}{R}", 3, 2)]
    [InlineData("Phoenix of Ash", "{2}{R}{R}", 3, 4)]
    [InlineData("Sentinel's Eyes", "{W}", 2, 2)]
    [InlineData("Sentinel's Eyes", "{W}", 2, 4)]
    public async Task ACardDoesNotPayForItsOwnEscape(string name, string cost, int others, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var bears = Body(game, you, "Grizzly Bears");
        var card = (Card)game.Place(you, name, ZoneType.Graveyard);
        var rest = Others(game, you, others - 1);
        game.AddMana(you, cost);
        game.SetTurn(you);

        Offered(game, card).Should().BeFalse();
        game.Script(you).QueueTargets([bears]);
        (await game.ActAsync(you, Escape(card, cost, others))).Should().BeFalse();

        rest.Append(card).Should().OnlyContain(held => held.Zone == ZoneType.Graveyard);
    }

    /// <summary>CR 702.138c: the counter is for the permanent that escaped, and neither for one put onto the
    /// battlefield nor for a copy of the escaped one. Its pump adds up and ends with the turn (CR 514.2).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyThePhoenixThatEscapedHasACounterAndItsPumpEndsWithTheTurn(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var put = (Permanent)game.Enter(you, "Phoenix of Ash");
        put.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        Move(game, put, ZoneType.Exile);
        var phoenix = (Permanent)game.Place(you, "Phoenix of Ash", ZoneType.Graveyard);
        var others = Others(game, you, 3);
        game.AddMana(you, "{2}{R}{R}");
        (await game.ActAsync(you, Escape(phoenix, "{2}{R}{R}", 3))).Should().BeTrue();
        others.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
        await game.ResolveAsync();
        phoenix.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        var counterpart = game.Place(you, "Cackling Counterpart", ZoneType.Hand);
        game.AddMana(you, "{1}{U}{U}");
        (await game.CastAsync(you, counterpart, phoenix)).Should().BeTrue();
        await game.ResolveAsync();
        you.Zones.Battlefield.CardsView.OfType<Permanent>().Single(body => body.IsToken)
            .Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);

        var pump = phoenix.Abilities.OfType<IActivatedAbility>().Single();
        for (var i = 0; i < 2; i++)
        {
            game.AddMana(you, "{2}{R}");
            (await game.ActivateAsync(you, pump)).Should().BeTrue();
            await game.ResolveAsync();
        }

        (phoenix.GetEffectivePower(), phoenix.GetEffectiveToughness()).Should().Be((7, 3));
        await game.RunTurnAsync(you);
        phoenix.GetEffectivePower().Should().Be(3);
    }

    /// <summary>CR 303.4a, 400.7, 608.3b: the Aura whose creature is gone goes to the graveyard and can escape again.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SentinelsEyesWithoutItsCreatureCanEscapeAgain(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var theirs = Body(game, game.Bob, "Grizzly Bears");
        var mine = Body(game, you, "Hill Giant");
        var eyes = (Permanent)game.Place(you, "Sentinel's Eyes", ZoneType.Graveyard);
        Others(game, you, 2);
        game.AddMana(you, "{W}");
        game.Script(you).QueueTargets([theirs]);
        (await game.ActAsync(you, Escape(eyes, "{W}", 2))).Should().BeTrue();
        Move(game, theirs, ZoneType.Exile);
        await game.ResolveAsync();
        eyes.Zone.Should().Be(ZoneType.Graveyard);

        Others(game, you, 2);
        game.AddMana(you, "{W}");
        game.Script(you).QueueTargets([mine]);
        (await game.ActAsync(you, Escape(eyes, "{W}", 2))).Should().BeTrue();
        await game.ResolveAsync();

        eyes.AttachedTo.Should().BeSameAs(mine);
        (mine.GetEffectivePower(), mine.HasEffectiveKeyword("Vigilance")).Should().Be((4, true));
    }

    /// <summary>CR 303.4a, 702.5a: it enchants a creature only.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SentinelsEyesHasNothingToEnchantWithoutACreature(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.Place(game.Bob, "Forest");
        var eyes = game.Place(you, "Sentinel's Eyes", ZoneType.Hand);
        game.AddMana(you, "{W}");

        (await game.CastAsync(you, eyes)).Should().BeFalse();

        eyes.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>CR 303.4c: the Aura stays on another player's creature, and on one whose controller changes.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SentinelsEyesStaysOnACreatureThatIsTaken(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var theirs = Body(game, game.Bob, "Grizzly Bears");
        var eyes = (Permanent)game.Place(you, "Sentinel's Eyes", ZoneType.Hand);
        game.AddMana(you, "{W}");
        (await game.CastAsync(you, eyes, theirs)).Should().BeTrue();
        await game.ResolveAsync();
        (theirs.GetEffectivePower(), theirs.HasEffectiveKeyword("Vigilance")).Should().Be((3, true));

        var treason = game.Place(you, "Act of Treason", ZoneType.Hand);
        game.AddMana(you, "{2}{R}");
        (await game.CastAsync(you, treason, theirs)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Controller.Should().BeSameAs(you);
        eyes.AttachedTo.Should().BeSameAs(theirs);
        eyes.Controller.Should().BeSameAs(you);
        theirs.GetEffectivePower().Should().Be(3);
    }
}
