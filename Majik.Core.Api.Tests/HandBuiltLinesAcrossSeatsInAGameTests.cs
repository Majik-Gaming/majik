using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// The cards and shared parts of the hand-built lines (Majik Project item 352773025) with permanents whose owner and
/// controller differ, several copies, and several spells on the stack, at four seats.
/// </summary>
[WholeCards.OwnCardRows("Four-seat interactions between multiple discard triggers, stolen permanents, copies, and spells on the stack.")]
public sealed class HandBuiltLinesAcrossSeatsInAGameTests
{
    private const ZoneType Exile = ZoneType.Exile, Graveyard = ZoneType.Graveyard, Battlefield = ZoneType.Battlefield, Library = ZoneType.Library;
    private static readonly string[] D = ["Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"];
    private static TestGame Four() => new(new(Deck: D), new(Deck: D), new(Deck: D), dave: new(Deck: D));
    private static IActivatedAbility Ab(Card c, int i = 0) => c.Abilities.OfType<IActivatedAbility>().Where(a => a is not IManaAbility).ElementAt(i);
    private static int Hand(Player p) => p.Zones.Hand.GetCards().Count();
    private static int On(Player p, string n) => p.Zones.Battlefield.GetCards().Count(c => c.Name == n);
    private static Card Stolen(TestGame t, string n) { var c = t.Place(t.Alice, n); c.ChangeController(t.Bob); ((Permanent)c).ClearSummoningSickness(); t.SetTurn(t.Bob); return c; }

    /// <summary>CR 603.2c, 701.9a - two cards discarded by one instruction: "one or more" triggers fire once, "a card" triggers fire for each.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachDiscardTrigger_FiresOnce_ForTwoCardsDiscardedTogether(int seats)
    {
        using var t = seats == 4 ? Four() : new TestGame(new(Deck: D), new(Deck: D));
        var mako = (Creature)t.Place(t.Alice, "Marauding Mako");
        t.Place(t.Alice, "Cryptcaller Chariot");
        t.Place(t.Alice, "Hostile Investigator");
        t.Place(t.Alice, "Containment Construct");
        var a = t.Place(t.Alice, "Memnite", ZoneType.Hand);
        var b = t.Place(t.Alice, "Ornithopter", ZoneType.Hand);
        var spell = t.Place(t.Alice, "Faithless Looting", ZoneType.Hand);
        t.AddMana(t.Alice, "R");
        t.Script(t.Alice).QueueFromHand(a);
        t.Script(t.Alice).QueueFromHand(b);
        t.Script(t.Alice).QueueYesNo(true);
        t.Script(t.Alice).QueueYesNo(true);
        var fired = t.Record<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>();
        (await t.CastAsync(t.Alice, spell)).Should().BeTrue();
        await t.ResolveAsync();
        mako.Power.Should().Be(3);
        On(t.Alice, "Zombie Token").Should().Be(2);
        On(t.Alice, "Clue Token").Should().Be(1);
        (a.Zone, b.Zone).Should().Be((Exile, Exile));
        fired.Count.Should().Be(5);
    }

    /// <summary>CR 702.35a - both cards of one discard go to exile and each can be cast for its madness cost.</summary>
    [Theory]
    [InlineData("Faithless Looting", "R")]
    [InlineData("Cathartic Reunion", "1R")]
    public async Task TwoMadnessCardsDiscardedTogether_AreBothCast(string name, string mana)
    {
        using var t = Four();
        var a = t.Place(t.Alice, "Fiery Temper", ZoneType.Hand);
        var b = t.Place(t.Alice, "Fiery Temper", ZoneType.Hand);
        var spell = t.Place(t.Alice, name, ZoneType.Hand);
        t.AddMana(t.Alice, mana + "RR");
        if (name == "Cathartic Reunion") t.Script(t.Alice).QueueChoice(_ => new object[] { a, b });
        else { t.Script(t.Alice).QueueFromHand(a); t.Script(t.Alice).QueueFromHand(b); }
        // Each card's own madness ability asks as it resolves: cast it.
        t.Script(t.Alice).QueueMode(0);
        t.Script(t.Alice).QueueMode(0);
        t.Script(t.Alice).QueueYesNo(true);
        t.Script(t.Alice).QueueYesNo(true);
        t.Script(t.Alice).QueueTargets([t.Bob]);
        t.Script(t.Alice).QueueTargets([t.Carol]);
        (await t.CastAsync(t.Alice, spell)).Should().BeTrue();
        (a.Zone).Should().Be(name == "Cathartic Reunion" ? Exile : ZoneType.Hand);
        await t.ResolveAsync();
        (t.Bob.LifeTotal, t.Carol.LifeTotal).Should().Be((17, 17));
        (a.Zone, b.Zone).Should().Be((Graveyard, Graveyard));
    }

    /// <summary>CR 603.2 - each copy punishes the caster of each spell, with both spells still on the stack.</summary>
    [Theory]
    [InlineData("Eidolon of the Great Revel", 2)]
    [InlineData("Roiling Vortex", 5)]
    public async Task TwoStolenCopies_PunishEachOfTwoSpellsOnTheStack(string name, int each)
    {
        using var t = Four();
        Stolen(t, name);
        Stolen(t, name);
        var x = t.Place(t.Alice, "Memnite", ZoneType.Hand);
        var y = t.Place(t.Bob, "Memnite", ZoneType.Hand);
        var pact = t.Place(t.Carol, "Slaughter Pact", ZoneType.Hand);
        var pact2 = t.Place(t.Alice, "Slaughter Pact", ZoneType.Hand);
        var v = t.Place(t.Players[3], "Hill Giant");
        var w = t.Place(t.Players[3], "Hill Giant");
        (await t.CastAsync(t.Carol, pact, v)).Should().BeTrue();
        (await t.CastAsync(t.Alice, pact2, w)).Should().BeTrue();
        await t.ResolveAsync();
        t.Players.Select(p => p.LifeTotal).Should().Equal(20 - 2 * each, 20, 20 - 2 * each, 20);
    }

    /// <summary>Two triggers for each spell: the second finds its spell gone and does nothing (CR 608.2b).</summary>
    [Fact]
    public async Task TwoStolenChalices_CounterBothSpells_AlsoTheirControllersOwn()
    {
        using var t = Four();
        var c = Stolen(t, "Chalice of the Void");
        var d = Stolen(t, "Chalice of the Void");
        ((Permanent)c).Counters.Add(CounterType.Charge, 1);
        ((Permanent)d).Counters.Add(CounterType.Charge, 1);
        var b1 = t.Place(t.Alice, "Lightning Bolt", ZoneType.Hand);
        var b2 = t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand);
        t.AddMana(t.Alice, "R");
        t.AddMana(t.Bob, "R");
        (await t.CastAsync(t.Alice, b1, t.Carol)).Should().BeTrue();
        (await t.CastAsync(t.Bob, b2, t.Carol)).Should().BeTrue();
        await t.ResolveAsync();
        t.Carol.LifeTotal.Should().Be(20);
        b1.Zone.Should().Be(Graveyard);
        b2.Zone.Should().Be(Graveyard);
    }

    /// <summary>CR 702.34a.</summary>
    [Fact]
    public async Task Chalice_CountersAFlashbackSpell_WhichIsExiled()
    {
        using var t = Four();
        var c = Stolen(t, "Chalice of the Void");
        ((Permanent)c).Counters.Add(CounterType.Charge, 1);
        var l = t.Place(t.Alice, "Faithless Looting", Graveyard);
        t.AddMana(t.Alice, "2R");
        t.SetTurn(t.Alice);
        var fb = await t.ActAsync(t.Alice, new PriorityAction.CastSpell(l, [], AlternativeCost: new Majik.Core.Costs.FlashbackAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("2R"))));
        fb.Should().BeTrue();
        await t.ResolveAsync();
        l.Zone.Should().Be(Exile);
        Hand(t.Alice).Should().Be(0);
    }

    [Fact]
    public async Task StolenStoneBrain_IsExiledToItsOwner_AndSearchesOneOpponent()
    {
        using var t = Four();
        var c = Stolen(t, "The Stone Brain");
        t.AddMana(t.Bob, "2");
        var h = t.Place(t.Carol, "Memnite", ZoneType.Hand);
        var g = t.Place(t.Carol, "Memnite", Graveyard);
        var other = t.Place(t.Alice, "Memnite", ZoneType.Hand);
        t.Script(t.Bob).QueueCardName("Memnite");
        (await t.ActivateAsync(t.Bob, Ab(c), t.Carol)).Should().BeTrue();
        c.Zone.Should().Be(Exile);
        t.Alice.Zones.Exile.GetCards().Should().Contain(c);
        await t.ResolveAsync();
        (h.Zone, g.Zone, other.Zone, Hand(t.Carol)).Should().Be((Exile, Exile, ZoneType.Hand, 1));
    }

    [Fact]
    public async Task OfTwoRelics_OnlyTheActivatedOneIsExiled_InOneMove()
    {
        using var t = Four();
        var a = t.Place(t.Alice, "Relic of Progenitus");
        var b = t.Place(t.Alice, "Relic of Progenitus");
        t.AddMana(t.Alice, "1");
        var g = t.Players.Select(p => t.Place(p, "Memnite", Graveyard)).ToList();
        var moved = t.Record<CardMovedEvent>();
        (await t.ActivateAsync(t.Alice, Ab(b, 1))).Should().BeTrue();
        (a.Zone, b.Zone).Should().Be((Battlefield, Exile));
        moved.Count(m => m.Card == b && m.ToZone == Exile).Should().Be(1);
        await t.ResolveAsync();
        g.Should().OnlyContain(x => x.Zone == Exile);
        Hand(t.Alice).Should().Be(1);
    }

    [Fact]
    public async Task ARelicsOwner_WhoDoesNotControlIt_CannotPayWithIt()
    {
        using var t = Four();
        var c = Stolen(t, "Relic of Progenitus");
        t.AddMana(t.Alice, "1");
        (await t.ActivateAsync(t.Alice, Ab(c, 1))).Should().BeFalse();
        c.Zone.Should().Be(Battlefield);
        var cost = new Majik.Core.Costs.ExileSelfCost((Permanent)c);
        cost.CanPay(t.Alice).Should().BeFalse();
        cost.CanPay(t.Bob).Should().BeTrue();
    }

    [Fact]
    public async Task Palm_ChoosingAStolenEidolon_PreventsItsNextDamage_AndHitsItsController()
    {
        using var t = Four();
        var e = Stolen(t, "Eidolon of the Great Revel");
        var p = t.Place(t.Alice, "Deflecting Palm", ZoneType.Hand);
        t.AddMana(t.Alice, "RW");
        IReadOnlyList<ICard>? seen = null;
        t.Script(t.Alice).QueueFromPile(c => { seen = c; return c.Single(x => x.Name == e.Name); });
        (await t.CastAsync(t.Alice, p)).Should().BeTrue();
        await t.ResolveAsync();
        // trigger resolves first: 18; then another spell by Alice is punished and prevented
        t.Alice.LifeTotal.Should().Be(18);
        var bolt = t.Place(t.Alice, "Lightning Bolt", ZoneType.Hand);
        t.AddMana(t.Alice, "R");
        (await t.CastAsync(t.Alice, bolt, t.Carol)).Should().BeTrue();
        await t.ResolveAsync();
        (t.Alice.LifeTotal, t.Bob.LifeTotal, t.Carol.LifeTotal).Should().Be((18, 18, 17));
        seen!.Should().Contain(p, "the resolving spell is still a source on the stack (CR 608.2n, 609.7a)");
    }

    /// <summary>CR 400.7 - a new object, not the chosen source.</summary>
    [Fact]
    public async Task Palm_DoesNotFollowACreatureThatLeftAndCameBack()
    {
        using var t = Four();
        var g = (Creature)t.Place(t.Bob, "Hill Giant");
        var p = t.Place(t.Alice, "Deflecting Palm", ZoneType.Hand);
        t.AddMana(t.Alice, "RW");
        t.Script(t.Alice).QueueFromPile(c => c.Single(x => x == g));
        (await t.CastAsync(t.Alice, p)).Should().BeTrue();
        await t.ResolveAsync();
        t.Leave(g, Exile);
        t.MoveOntoBattlefield(t.Bob, g);
        using (t.Game.EnterScope()) Majik.Core.Primitives.Fx.DealDamageFrom(g, t.Alice, 3);
        t.Alice.LifeTotal.Should().Be(17, "a creature that left and came back is a new object (CR 400.7)");
    }

    [Fact]
    public async Task StolenExpeditionMap_SearchesItsControllersLibrary()
    {
        using var t = Four();
        var c = Stolen(t, "Expedition Map");
        t.AddMana(t.Bob, "2");
        (await t.ActivateAsync(t.Bob, Ab(c))).Should().BeTrue();
        c.Zone.Should().Be(Graveyard);
        await t.ResolveAsync();
        (Hand(t.Bob), Hand(t.Alice)).Should().Be((1, 0));
    }

    [Fact]
    public async Task StolenEyeOfUgin_SearchesAndReducesForItsController()
    {
        using var t = Four();
        var c = Stolen(t, "Eye of Ugin");
        var u = t.Place(t.Bob, "Eldrazi Mimic", Library);
        t.AddMana(t.Bob, "7");
        (await t.ActivateAsync(t.Bob, Ab(c))).Should().BeTrue();
        await t.ResolveAsync();
        u.Zone.Should().Be(ZoneType.Hand);
        (await t.CastAsync(t.Bob, u)).Should().BeTrue();
        // {2} less
        var w = t.Place(t.Alice, "Eldrazi Mimic", ZoneType.Hand);
        t.SetTurn(t.Alice);
        (await t.CastAsync(t.Alice, w)).Should().BeFalse();
    }

    /// <summary>CR 113.7a, 701.21a.</summary>
    [Fact]
    public async Task StolenSneakAttack_GoneInResponse_StillPutsBothCreaturesIn_AndSacrificesOnlyTheirControllersOwn()
    {
        using var t = Four();
        var c = Stolen(t, "Sneak Attack");
        t.AddMana(t.Bob, "RR");
        var a = t.Place(t.Bob, "Hill Giant", ZoneType.Hand);
        var b = t.Place(t.Bob, "Hill Giant", ZoneType.Hand);
        t.Script(t.Bob).QueueYesNo(true);
        t.Script(t.Bob).QueueYesNo(true);
        t.Script(t.Bob).QueueFromHand(h => h.FirstOrDefault());
        t.Script(t.Bob).QueueFromHand(h => h.FirstOrDefault());
        (await t.ActivateAsync(t.Bob, Ab(c))).Should().BeTrue();
        (await t.ActivateAsync(t.Bob, Ab(c))).Should().BeTrue();
        t.Leave(c, Graveyard);
        await t.ResolveAsync();
        (a.Zone, b.Zone).Should().Be((Battlefield, Battlefield));
        ((Permanent)a).IsEffectivelyCreature().Should().BeTrue();
        a.Controller.Should().BeSameAs(t.Bob);
        a.ChangeController(t.Carol);
        // cannot be sacrificed by Bob
        await t.BeginStepAsync(StepStateType.End);
        await t.ResolveAsync();
        (a.Zone, b.Zone).Should().Be((Battlefield, Graveyard));
    }

    [Fact]
    public async Task TwoStolenBeanstalks_EachDrawForTheirController()
    {
        using var t = Four();
        Stolen(t, "Up the Beanstalk");
        Stolen(t, "Up the Beanstalk");
        var a = t.Place(t.Bob, "Craw Wurm", ZoneType.Hand);
        t.AddMana(t.Bob, "4GG");
        var o = t.Place(t.Alice, "Slaughter Pact", ZoneType.Hand);
        (await t.CastAsync(t.Bob, a)).Should().BeTrue();
        await t.ResolveAsync();
        (Hand(t.Bob), Hand(t.Alice)).Should().Be((2, 1));
    }

    [Fact]
    public async Task StolenRelic_TakesACardFromTheTargetPlayersGraveyardOnly()
    {
        using var t = Four();
        var c = Stolen(t, "Relic of Progenitus");
        var g = t.Players.Select(p => t.Place(p, "Memnite", Graveyard)).ToList();
        (await t.ActivateAsync(t.Bob, Ab(c), t.Carol)).Should().BeTrue();
        await t.ResolveAsync();
        g.Select(x => x.Zone).Should().Equal(Graveyard, Graveyard, Exile, Graveyard);
    }

    /// <summary>CR 609.7a. Only its next damage, and only to the player who cast Palm.</summary>
    [Fact]
    public async Task Palm_FollowsAChosenSpell_ToThePermanentItBecomes()
    {
        using var t = Four();
        var g = t.Place(t.Bob, "Hill Giant", ZoneType.Hand);
        t.SetTurn(t.Bob);
        t.AddMana(t.Bob, "3R");
        var p = t.Place(t.Alice, "Deflecting Palm", ZoneType.Hand);
        t.AddMana(t.Alice, "RW");
        t.Script(t.Alice).QueueFromPile(c => c.Single(x => x == g));
        (await t.CastAsync(t.Bob, g)).Should().BeTrue();
        (await t.CastAsync(t.Alice, p)).Should().BeTrue();
        await t.ResolveAsync();
        g.Zone.Should().Be(Battlefield);
        using (t.Game.EnterScope()) Majik.Core.Primitives.Fx.DealDamageFrom(g, t.Carol, 3);
        using (t.Game.EnterScope()) Majik.Core.Primitives.Fx.DealDamageFrom(g, t.Alice, 3);
        using (t.Game.EnterScope()) Majik.Core.Primitives.Fx.DealDamageFrom(g, t.Alice, 3);
        t.Players.Select(x => x.LifeTotal).Should().Equal(17, 17, 17, 20);
    }

    /// <summary>CR 609.7a, 113.7a.</summary>
    [Fact]
    public async Task Palm_ChoosesTheSourceOfAnAbilityOnTheStack_ThatWasSacrificed()
    {
        using var t = Four();
        var r = Stolen(t, "Mogg Fanatic");
        var p = t.Place(t.Alice, "Deflecting Palm", ZoneType.Hand);
        t.AddMana(t.Alice, "RW");
        t.Script(t.Alice).QueueFromPile(c => c.Single(x => x == r));
        (await t.ActivateAsync(t.Bob, Ab(r), t.Alice)).Should().BeTrue();
        r.Zone.Should().Be(Graveyard);
        (await t.CastAsync(t.Alice, p)).Should().BeTrue();
        await t.ResolveAsync();
        t.Players.Select(x => x.LifeTotal).Should().Equal(20, 19, 20, 20);
    }

    /// <summary>CR 609.7a. A face-up object in the command zone is a legal choice, even if it can't deal damage.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Palm_OffersFaceUpObjectsInTheCommandZoneAlongsideTheDamageSpell(int seats)
    {
        using var t = seats == 4 ? Four() : new TestGame(new(Deck: D), new(Deck: D));
        var commander = t.Place(t.Bob, "Isamaru, Hound of Konda", ZoneType.Command);
        var bolt = t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand);
        var palm = t.Place(t.Alice, "Deflecting Palm", ZoneType.Hand);
        t.SetTurn(t.Bob);
        t.AddMana(t.Bob, "R");
        t.AddMana(t.Alice, "RW");
        IReadOnlyList<ICard>? offered = null;
        t.Script(t.Alice).QueueFromPile(cards => { offered = cards; return bolt; });

        (await t.CastAsync(t.Bob, bolt, t.Alice)).Should().BeTrue();
        (await t.CastAsync(t.Alice, palm)).Should().BeTrue();
        await t.ResolveAsync();

        offered.Should().Contain(commander);
        (t.Alice.LifeTotal, t.Bob.LifeTotal).Should().Be((20, 17));
    }
}
