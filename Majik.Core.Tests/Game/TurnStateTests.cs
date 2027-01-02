using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

/// <summary>
/// Unit and integration tests for <see cref="TurnState"/> — per-turn counters
/// for revolt, connive X, and draw watchers.
/// </summary>
public class TurnStateTests
{
    private readonly TestGame _game = new();

    // -----------------------------------------------------------------------
    // #5774 — the turn's damage, one row for each damage event (CR 120.3)
    // -----------------------------------------------------------------------

    private static DamageDealt ToPlayer(ObjectRef source, Player player, bool combat = true) =>
        new(source, player.Id, null, 1, combat);

    [Fact]
    public void WasDealtDamageBy_AsksForThatObject_ThatRecipient_AndThatKindOfDamage()
    {
        var ts = new TurnState();
        var source = new ObjectRef(Guid.NewGuid(), 1);
        var creature = new ObjectRef(Guid.NewGuid(), 1);

        ts.RecordDamage(ToPlayer(source, _game.Bob));
        ts.RecordDamage(new(source, null, creature, 2, Combat: false));

        ts.WasDealtDamageBy(_game.Bob, source, combat: true).Should().BeTrue();
        ts.WasDealtDamageBy(_game.Bob, source, combat: false).Should().BeFalse();
        ts.WasDealtDamageBy(_game.Alice, source, combat: true).Should().BeFalse();
        ts.WasDealtDamageBy(_game.Bob, source with { Incarnation = 2 }, combat: true)
            .Should().BeFalse("CR 400.7: a new object");
        ts.WasDealtDamageBy(creature, source, combat: false).Should().BeTrue();
        ts.WasDealtDamageBy(creature, source, combat: true).Should().BeFalse();
        ts.WasDealtDamageBy(creature with { Incarnation = 2 }, source, combat: false).Should().BeFalse();
        ts.RecordDamage(new DamageDealt(default, null, creature, 1, Combat: false) { UnknownSource = true });
        ts.DamageReceivedBy(creature).Should().Be(3);
        ts.WasDealtDamageBy(creature, default).Should().BeFalse();
        ts.PlayersDealtCombatDamageThisTurn.Should().Be(1);
    }

    [Fact]
    public void AReversal_ForgetsOnlyTheDamageRecordedAfterTheActionBegan()
    {
        var ts = new TurnState();
        var before = new ObjectRef(Guid.NewGuid(), 1);
        var after = new ObjectRef(Guid.NewGuid(), 1);
        var creature = new ObjectRef(Guid.NewGuid(), 1);
        ts.RecordDamage(ToPlayer(before, _game.Bob));
        ts.RecordDamage(new(before, null, creature, 2, Combat: false));

        var reverse = ts.RememberForReversal();
        ts.RecordDamage(ToPlayer(after, _game.Alice));
        ts.RecordDamage(new(after, null, creature, 1, Combat: true));
        ts.DamageReceivedBy(creature).Should().Be(3);
        reverse();

        ts.DamageReceivedBy(creature).Should().Be(2);
        ts.WasDealtDamageBy(creature, after).Should().BeFalse();
        ts.WasDealtDamageBy(_game.Bob, before, combat: true).Should().BeTrue();
        ts.WasDealtDamageBy(_game.Alice, after, combat: true).Should().BeFalse("CR 734.1");
        ts.PlayersDealtCombatDamageThisTurn.Should().Be(1);
    }

    [Fact]
    public void ACopy_HasTheDamage_WithItsOwnPlayers()
    {
        var ts = new TurnState();
        var source = new ObjectRef(Guid.NewGuid(), 1);
        var creature = new ObjectRef(Guid.NewGuid(), 3);
        ts.RecordDamage(ToPlayer(source, _game.Bob));
        ts.RecordDamage(new(source, null, creature, 2, Combat: true));
        ts.DamageReceivedBy(creature).Should().Be(2);

        var copy = new TurnState();
        copy.CopyFrom(ts, new Dictionary<Guid, ICard>(), new Dictionary<Player, Player> { [_game.Bob] = _game.Alice });

        copy.WasDealtDamageBy(_game.Alice, source, combat: true).Should().BeTrue("Alice stands for Bob in the copy");
        copy.WasDealtDamageBy(_game.Bob, source, combat: true).Should().BeFalse();
        copy.WasDealtDamageBy(creature, source, combat: true).Should().BeTrue();
        copy.DamageReceivedBy(creature).Should().Be(2);
        ts.WasDealtDamageBy(_game.Bob, source, combat: true).Should().BeTrue("the original is untouched");
    }

    [Fact]
    public void ANewTurn_ForgetsTheDamage()
    {
        var ts = new TurnState();
        var source = new ObjectRef(Guid.NewGuid(), 1);
        var creature = new ObjectRef(Guid.NewGuid(), 1);
        ts.RecordDamage(ToPlayer(source, _game.Bob));
        ts.RecordDamage(new(source, null, creature, 2, Combat: true));
        ts.DamageReceivedBy(creature).Should().Be(2);

        ts.Reset();

        ts.DamageReceivedBy(creature).Should().Be(0);
        ts.WasDealtDamageBy(_game.Bob, source, combat: true).Should().BeFalse();
        ts.PlayersDealtCombatDamageThisTurn.Should().Be(0);
    }

    // -----------------------------------------------------------------------
    // #3593 — the turn's casts, in order (CR 601.2i), which storm counts
    // -----------------------------------------------------------------------

    private static readonly HashSet<ManaColor> Red = [ManaColor.Red];

    private static ObjectRef Spell() => new(Guid.NewGuid(), 1);

    [Fact]
    public void SpellsCastBefore_CountsEveryPlayersEarlierCasts()
    {
        var ts = new TurnState();
        var (first, second, third) = (Spell(), Spell(), Spell());
        ts.RecordSpellCast(_game.Bob, Red, spell: first);
        ts.RecordSpellCast(_game.Alice, Red, spell: second);
        ts.RecordSpellCast(_game.Bob, Red, spell: third);

        ts.SpellsCastBefore(first).Should().Be(0);
        ts.SpellsCastBefore(third).Should().Be(2);
        ts.SpellsCastThisTurnByAnyone.Should().Be(3);
    }

    [Fact]
    public void AReversal_ForgetsOnlyTheCastsRecordedAfterTheActionBegan()
    {
        var ts = new TurnState();
        ts.RecordSpellCast(_game.Bob, Red, spell: Spell());

        var reverse = ts.RememberForReversal();
        ts.RecordSpellCast(_game.Alice, Red, isNoncreatureSpell: true, spell: Spell());
        reverse();

        ts.SpellsCast.Should().ContainSingle().Which.Caster.Should().Be(_game.Bob.Id, "CR 734.1");
        ts.SpellsCastByPlayer(_game.Alice).Should().Be(0);
        ts.NoncreatureSpellsCastByPlayer(_game.Alice).Should().Be(0);
        ts.OpponentCastSpellOfColor(_game.Bob, [ManaColor.Red]).Should().BeFalse();
        ts.SpellsCastByPlayer(_game.Bob).Should().Be(1);
    }

    [Fact]
    public void ACopy_HasTheCasts_WithItsOwnPlayers()
    {
        var ts = new TurnState();
        var spell = Spell();
        ts.RecordSpellCast(_game.Bob, Red, spell: Spell());
        ts.RecordSpellCast(_game.Bob, Red, spell: spell);

        var copy = new TurnState();
        copy.CopyFrom(ts, new Dictionary<Guid, ICard>(), new Dictionary<Player, Player> { [_game.Bob] = _game.Alice });
        copy.RecordSpellCast(_game.Alice, Red, spell: Spell());

        copy.SpellsCastByPlayer(_game.Alice).Should().Be(3, "Alice stands for Bob in the copy");
        copy.SpellsCastByPlayer(_game.Bob).Should().Be(0);
        copy.SpellsCastBefore(spell).Should().Be(1);
        ts.SpellsCast.Should().HaveCount(2, "the original is untouched");
    }

    [Fact]
    public void ANewTurn_ForgetsTheCasts()
    {
        var ts = new TurnState();
        ts.RecordSpellCast(_game.Bob, Red, spell: Spell());

        ts.Reset();

        ts.SpellsCast.Should().BeEmpty();
        ts.SpellsCastByPlayer(_game.Bob).Should().Be(0);
    }

    /// <summary>A turn of 100 casts adds little to a copy of the game: the bot
    /// copies it for every search iteration.</summary>
    [Fact]
    public void AHundredCasts_AddUnderATenthToACopyOfTheGame()
    {
        foreach (var seat in _game.Players)
            for (var i = 0; i < 60; i++)
                _game.Place(seat, "Mountain", ZoneType.Library);
        var none = new TurnState();
        var many = new TurnState();
        for (var i = 0; i < 100; i++) many.RecordSpellCast(_game.Bob, Red, spell: Spell());

        var (copy, copyWithCasts) = AllocationMeasurement.MeasurePairedBytes(
            () => GameStateCloner.Clone(_game.Players, liveTurnState: none),
            () => GameStateCloner.Clone(_game.Players, liveTurnState: many));
        var baseline = copy.ForGrowthBaseline("A copy of a game with no casts.");
        copyWithCasts.AtMost(baseline * 11 / 10 - 1, $"A copy with a hundred casts against {baseline:N0} bytes without.");
    }

    // -----------------------------------------------------------------------
    // Pure unit tests — TurnState in isolation
    // -----------------------------------------------------------------------

    [Fact]
    public void RecordCreatureDied_IncrementsGlobalAndPerControllerCounters()
    {
        var ts = new TurnState();
        var alice = _game.Alice;

        ts.RecordCreatureDied(alice);

        ts.CreaturesDiedThisTurn.Should().Be(1);
        ts.CreaturesDiedByController(alice).Should().Be(1);
    }

    [Fact]
    public void RecordPermanentLeftBattlefield_IncrementsGlobalAndPerControllerCounters()
    {
        var ts = new TurnState();
        var bob = _game.Bob;

        ts.RecordPermanentLeftBattlefield(bob);

        ts.PermanentsLeftBattlefieldThisTurn.Should().Be(1);
        ts.PermanentsLeftByController(bob).Should().Be(1);
    }

    [Fact]
    public void RecordAttackersDeclared_FeedsBothTurnAndCombatTallies()
    {
        var ts = new TurnState();

        ts.RecordAttackersDeclared(3);

        ts.AttackersDeclaredThisTurn.Should().Be(3);
        ts.AttackersDeclaredThisCombat.Should().Be(3);
    }

    [Fact]
    public void RecordAttackersDeclared_IgnoresZeroOrNegativeCounts()
    {
        var ts = new TurnState();

        ts.RecordAttackersDeclared(0);
        ts.RecordAttackersDeclared(-2);

        ts.AttackersDeclaredThisTurn.Should().Be(0);
        ts.AttackersDeclaredThisCombat.Should().Be(0);
    }

    [Fact]
    public void BeginCombat_ResetsPerCombatTally_ButNotTurnCumulative()
    {
        // CR 508.1 — "number of attacking creatures" effects (Raffine, Scheming
        // Seer) read the CURRENT combat's attacker count, not the turn sum. On
        // an extra-combat turn (Aggravated Assault etc.) the second combat must
        // not inherit the first combat's attacker count.
        var ts = new TurnState();

        // First combat: 2 attackers.
        ts.BeginCombat();
        ts.RecordAttackersDeclared(2);
        ts.AttackersDeclaredThisCombat.Should().Be(2);
        ts.AttackersDeclaredThisTurn.Should().Be(2);

        // Extra combat (CR 506.4): 1 attacker. Per-combat tally resets to this
        // combat's count; the turn-cumulative tally keeps summing.
        ts.BeginCombat();
        ts.AttackersDeclaredThisCombat.Should().Be(0, "per-combat tally resets at each combat begin");
        ts.RecordAttackersDeclared(1);

        ts.AttackersDeclaredThisCombat.Should().Be(1,
            "X = attackers in the CURRENT combat (CR 508.1), not the turn sum");
        ts.AttackersDeclaredThisTurn.Should().Be(3,
            "turn-cumulative tally still sums both combats");
    }

    [Fact]
    public void RevoltActive_FalseUntilAPermanentLeaves()
    {
        var ts = new TurnState();
        var alice = _game.Alice;

        ts.RevoltActive(alice).Should().BeFalse();

        ts.RecordPermanentLeftBattlefield(alice);

        ts.RevoltActive(alice).Should().BeTrue();
    }

    [Fact]
    public void RecordCardDrawn_IncrementsPerPlayerCount()
    {
        var ts = new TurnState();
        var alice = _game.Alice;
        var bob = _game.Bob;

        ts.RecordCardDrawn(alice);
        ts.RecordCardDrawn(alice);
        ts.RecordCardDrawn(bob);

        ts.CardsDrawnByPlayer(alice).Should().Be(2);
        ts.CardsDrawnByPlayer(bob).Should().Be(1);
    }

    [Fact]
    public void Reset_ClearsAllCounters()
    {
        var ts = new TurnState();
        var alice = _game.Alice;

        ts.RecordCreatureDied(alice);
        ts.RecordPermanentLeftBattlefield(alice);
        ts.RecordCardDrawn(alice);

        ts.Reset();

        ts.CreaturesDiedThisTurn.Should().Be(0);
        ts.PermanentsLeftBattlefieldThisTurn.Should().Be(0);
        ts.CreaturesDiedByController(alice).Should().Be(0);
        ts.PermanentsLeftByController(alice).Should().Be(0);
        ts.CardsDrawnByPlayer(alice).Should().Be(0);
        ts.RevoltActive(alice).Should().BeFalse();
    }

    [Fact]
    public void RecordCreatureDied_NullController_OnlyIncrementsGlobalCounter()
    {
        var ts = new TurnState();
        var alice = _game.Alice;

        ts.RecordCreatureDied(null);

        ts.CreaturesDiedThisTurn.Should().Be(1);
        ts.CreaturesDiedByController(alice).Should().Be(0);
    }

    [Fact]
    public void MultipleCreatureDeaths_AccumulateCorrectly()
    {
        var ts = new TurnState();
        var alice = _game.Alice;
        var bob = _game.Bob;

        ts.RecordCreatureDied(alice);
        ts.RecordCreatureDied(alice);
        ts.RecordCreatureDied(bob);

        ts.CreaturesDiedThisTurn.Should().Be(3);
        ts.CreaturesDiedByController(alice).Should().Be(2);
        ts.CreaturesDiedByController(bob).Should().Be(1);
    }

    // -----------------------------------------------------------------------
    // Integration tests — TurnDriver wires the counters
    // -----------------------------------------------------------------------

    /// <summary>The turn tally of the game's own driver.</summary>
    private sealed record LiveTurn(TurnState TurnState);

    /// <summary>The game with libraries to draw from.</summary>
    private (LiveTurn driver, Player alice, Player bob) SeedGame()
    {
        var alice = _game.Alice;
        var bob = _game.Bob;

        // Seed minimal libraries so the turn can run through draw step.
        foreach (var p in _game.Players)
        {
            for (var i = 0; i < 5; i++)
            {
                _game.Place(p, "Mountain", ZoneType.Library);
            }
        }

        _game.SetAgent(alice, new DeterministicBotAgent());
        _game.SetAgent(bob, new DeterministicBotAgent());

        return (new LiveTurn(_game.Context(alice).TurnState!), alice, bob);
    }

    [Fact]
    public void CreatureDying_IncrementsTurnStateCount()
    {
        var (driver, alice, _) = SeedGame();

        // Place a bear on Alice's battlefield.
        var bear = _game.Place(alice, new Majik.Core.Cards.Creature("Bear", "1G", 2, 2));

        // The bear dies: the zone service announces battlefield → graveyard.
        _game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Graveyard);

        driver.TurnState.CreaturesDiedThisTurn.Should().Be(1);
        driver.TurnState.CreaturesDiedByController(alice).Should().Be(1);
        driver.TurnState.PermanentsLeftBattlefieldThisTurn.Should().Be(1);
        driver.TurnState.PermanentsLeftByController(alice).Should().Be(1);
    }

    [Fact]
    public void NonCreaturePermanentLeaving_DoesNotIncrementCreatureCounter()
    {
        var (driver, alice, _) = SeedGame();

        var artifact = _game.Place(alice, new Majik.Core.Cards.Artifact("Sword", "2"));

        _game.Services.Zones.MoveCard(artifact, ZoneType.Battlefield, ZoneType.Graveyard);

        driver.TurnState.CreaturesDiedThisTurn.Should().Be(0, "artifacts are not creatures");
        driver.TurnState.PermanentsLeftBattlefieldThisTurn.Should().Be(1);
        driver.TurnState.PermanentsLeftByController(alice).Should().Be(1);
    }

    [Fact]
    public async Task TurnState_ResetsAtTurnBegin()
    {
        var (driver, alice, bob) = SeedGame();

        // Simulate some events from a "previous turn".
        var bear = _game.Place(alice, new Majik.Core.Cards.Creature("Bear", "1G", 2, 2));
        _game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Graveyard);

        driver.TurnState.CreaturesDiedThisTurn.Should().Be(1);

        // Now start a fresh turn — TurnDriver.RunTurnAsync calls TurnState.Reset()
        // before processing any steps.
        await _game.RunTurnAsync(bob, turn: 2);

        driver.TurnState.CreaturesDiedThisTurn.Should().Be(0,
            "TurnState.Reset() is called at the start of each RunTurnAsync");
        driver.TurnState.PermanentsLeftBattlefieldThisTurn.Should().Be(0);
        driver.TurnState.RevoltActive(alice).Should().BeFalse();
    }

    [Fact]
    public void CardDrawn_IncrementsTurnStateDrawCounter()
    {
        var (driver, alice, _) = SeedGame();

        // Simulate a card-draw event.
        var card = new Majik.Core.Cards.Creature("Bear", "1G", 2, 2) { Owner = alice };
        _game.Services.EventBus.Publish(new CardDrawnEvent(card, alice, 1));

        driver.TurnState.CardsDrawnByPlayer(alice).Should().Be(1);
    }
}
