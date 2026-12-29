using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

/// <summary>
/// Tests for CR 701.50 — Connive keyword action.
/// </summary>
public class ConniveActionTests
{
    private readonly TestGame _game = new();

    [Fact]
    public void Apply_DrawsAndDiscards_AddsCounterForNonLand()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));
        var bolt = new Card("Lightning Bolt", "{R}");
        bolt.SetOwner(alice);
        _game.Place(alice, bolt, ZoneType.Library);

        ConniveAction.ApplyNAsync(bear, bear.Ref, 1, ResolutionContext.Legacy).Sync();

        // Bear should have 1 +1/+1 counter (bolt was nonland).
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        alice.Zones.Library.GetCards().Should().NotContain(bolt);
        alice.Zones.Graveyard.GetCards().Should().Contain(bolt);
    }

    [Fact]
    public void Apply_DiscardsLand_NoCounter()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));
        var land = new Land("Forest");
        land.SetOwner(alice);
        _game.Place(alice, land, ZoneType.Library);

        ConniveAction.ApplyNAsync(bear, bear.Ref, 1, ResolutionContext.Legacy).Sync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Fact]
    public void ApplyN_RepeatsN_Times()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));
        var c1 = new Card("C1", ""); c1.SetOwner(alice);
        var c2 = new Card("C2", ""); c2.SetOwner(alice);
        var c3 = new Card("C3", ""); c3.SetOwner(alice);
        _game.Place(alice, c1, ZoneType.Library);
        _game.Place(alice, c2, ZoneType.Library);
        _game.Place(alice, c3, ZoneType.Library);

        ConniveAction.ApplyNAsync(bear, bear.Ref, 3, ResolutionContext.Legacy).Sync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
    }

    [Fact]
    public void Apply_EmptyLibrary_NoDraw_NoOpGraceful()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));
        // Library is empty. Hand is empty. ConniveAction should no-op safely.
        Action act = () => ConniveAction.ApplyNAsync(bear, bear.Ref, 1, ResolutionContext.Legacy).Sync();
        act.Should().NotThrow();
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Fact]
    public void Apply_NullTarget_Throws()
    {
        Action act = () => ConniveAction.ApplyNAsync(null!, default, 1, ResolutionContext.Legacy).Sync();
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Apply_NoController_NoOp()
    {
        var bear = new Creature("Bear", "1G", 2, 2);
        // Controller is null — should return without throwing.
        Action act = () => ConniveAction.ApplyNAsync(bear, bear.Ref, 1, ResolutionContext.Legacy).Sync();
        act.Should().NotThrow();
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Fact]
    public void ApplyN_ZeroOrNegative_IsNoOp()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));
        var bolt = new Card("Lightning Bolt", "{R}");
        bolt.SetOwner(alice);
        _game.Place(alice, bolt, ZoneType.Library);

        ConniveAction.ApplyNAsync(bear, bear.Ref, 0, ResolutionContext.Legacy).Sync();
        ConniveAction.ApplyNAsync(bear, bear.Ref, -1, ResolutionContext.Legacy).Sync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        alice.Zones.Library.GetCards().Should().Contain(bolt);
    }

    // -----------------------------------------------------------------------
    // Agent-driven discard pick (CR 701.50a — "that player discards a card";
    // the discarding player chooses which). Pays down the v1 "agent-driven
    // connive discard pick" residual.
    // -----------------------------------------------------------------------

    [Fact]
    public void Apply_AgentChoosesWhichCardToDiscard()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));

        // Two cards already in hand: a Land (Forest) and a nonland (Bolt). The
        // connive draw will be a third card on top of the library.
        var forest = new Land("Forest"); forest.SetOwner(alice);
        _game.Place(alice, forest, ZoneType.Hand);
        var bolt = new Card("Lightning Bolt", "{R}"); bolt.SetOwner(alice);
        _game.Place(alice, bolt, ZoneType.Hand);

        var drawn = new Card("Drawn Spell", "{1}"); drawn.SetOwner(alice);
        _game.Place(alice, drawn, ZoneType.Library);

        // Agent deliberately discards the LAND (forest) — not the just-drawn
        // card the deterministic v1 policy would have picked. A land discard
        // yields NO +1/+1 counter (CR 701.50a).
        var agent = new ScriptedAgent();
        agent.QueueFromHand(hand => hand.OfType<Land>().Cast<ICard>().First());
        AgentRegistry.Set(alice, agent);

        ConniveAction.ApplyNAsync(bear, bear.Ref, 1, ResolutionContext.Legacy).Sync();

        alice.Zones.Graveyard.GetCards().Should().Contain(forest,
            "the agent chose to discard the Forest");
        alice.Zones.Graveyard.GetCards().Should().NotContain(drawn,
            "the agent did NOT discard the just-drawn card");
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0,
            "a LAND was discarded → no +1/+1 counter (CR 701.50a)");
    }

    [Fact]
    public void ApplyN_DrawsAllThenDiscards_AgentSeesEveryDrawnCard()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));
        var held = new Card("Held Spell", "{1}");
        _game.Place(alice, held, ZoneType.Hand);

        // Connive 2: draws 2 cards (a land + a nonland), THEN discards 2.
        // Per CR 701.50d the draws happen first as a batch, so the agent sees
        // BOTH drawn cards in hand before any discard.
        var land = new Land("Forest"); land.SetOwner(alice);
        _game.Place(alice, land, ZoneType.Library);
        var spell = new Card("Spell", "{1}"); spell.SetOwner(alice);
        _game.Place(alice, spell, ZoneType.Library);

        var asked = false;
        var agent = new ScriptedAgent();
        agent.QueueFromHand(hand =>
        {
            asked = true;
            hand.Should().BeEquivalentTo(new ICard[] { held, land, spell });
            alice.Zones.Graveyard.GetCards().Should().BeEmpty("both draws precede the discards (CR 701.50d)");
            return land;
        });
        agent.QueueFromHand(spell);
        AgentRegistry.Set(alice, agent);

        ConniveAction.ApplyNAsync(bear, bear.Ref, 2, ResolutionContext.Legacy).Sync();

        asked.Should().BeTrue("the player chooses two of three cards");
        alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(held);
        alice.Zones.Graveyard.GetCards().Should().BeEquivalentTo(new ICard[] { land, spell });
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1,
            "exactly one of the two discarded cards was a nonland → one +1/+1 counter");
    }

    [Fact]
    public void ApplyN_DiscardsAShortHandWithoutAsking()
    {
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));
        var spell = new Card("Spell", "{1}");
        _game.Place(alice, spell, ZoneType.Library);
        var agent = new ScriptedAgent();
        agent.QueueFromHand(_ => throw new InvalidOperationException("Every card must be discarded."));
        AgentRegistry.Set(alice, agent);

        ConniveAction.ApplyNAsync(bear, bear.Ref, 2, ResolutionContext.Legacy).Sync();

        alice.Zones.Hand.GetCards().Should().BeEmpty();
        alice.Zones.Graveyard.GetCards().Should().ContainSingle().Which.Should().BeSameAs(spell);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }
}
