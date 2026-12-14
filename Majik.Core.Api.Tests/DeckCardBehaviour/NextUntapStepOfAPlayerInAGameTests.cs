using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Records = Majik.Core.Api.Tests.DeckValidation;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5863 — "[types] you / target player controls don't untap during … next untap
/// step" changes the rules rather than any object, so it covers what that player
/// controls of those types in that step, including what arrived after it began
/// and not what they no longer control (CR 502.3, 611.2c). Three seats,
/// Alice → Bob → Carol.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class NextUntapStepOfAPlayerInAGameTests : IDisposable
{
    private readonly TestGame _game = new(
        alice: new(Deck: [.. Enumerable.Repeat("Island", 20)]),
        bob: new(Deck: [.. Enumerable.Repeat("Island", 20)]),
        carol: new(Deck: [.. Enumerable.Repeat("Island", 20)]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose() => _game.Dispose();

    // ---- "lands you control … your next untap step" ----

    [Fact]
    [Records.Validates("Bontu's Last Reckoning", 1)]
    public async Task Rule611_2c_BontusHoldsTheLandsItsCasterControlsAtThatStep()
    {
        var swamp = Land(Alice, "Swamp");
        var leaving = Land(Alice, "Mountain");
        var borrowed = Land(Carol, "Forest");
        var bobs = Land(Bob, "Plains");
        var ingot = Permanent(Alice, "Darksteel Ingot");
        var mine = Permanent(Alice, "Grizzly Bears");
        var theirs = Permanent(Carol, "Grizzly Bears");
        var fromHand = _game.Place(Alice, "Island", ZoneType.Hand);
        _game.SetTurn(Alice);

        await CastAsync(Alice, "Bontu's Last Reckoning", "1BB");

        mine.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Zone.Should().Be(ZoneType.Graveyard, "\"destroy all creatures\" reaches every seat");
        (await _game.ActAsync(Alice, new PriorityAction.PlayLand(fromHand))).Should().BeTrue();
        GiveControl(borrowed, Alice);
        GiveControl(leaving, Bob);
        var played = (Permanent)fromHand;
        Tap(swamp, played, borrowed, leaving, bobs, ingot);

        await TurnAsync(Bob, 2);
        leaving.IsTapped.Should().BeFalse("Alice lost control of it: it untaps in Bob's untap step");
        bobs.IsTapped.Should().BeFalse("the restriction is on Alice's lands");
        await TurnAsync(Carol, 3);
        await TurnAsync(Alice, 4);
        swamp.IsTapped.Should().BeTrue("Alice's next untap step");
        played.IsTapped.Should().BeTrue("it arrived after the spell resolved");
        borrowed.IsTapped.Should().BeTrue("she gained it after the spell resolved");
        ingot.IsTapped.Should().BeFalse("it is not a land");
        await TurnAsync(Alice, 7);
        swamp.IsTapped.Should().BeFalse();
        played.IsTapped.Should().BeFalse();
        borrowed.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule500_7_AnotherPlayersExtraUntapStepDoesNotEndIt()
    {
        var swamp = Land(Alice, "Swamp");
        _game.SetTurn(Alice);
        await CastAsync(Alice, "Bontu's Last Reckoning", "1BB");
        Tap(swamp);
        var steps = _game.Record<StepStartedEvent>();
        using (_game.Game.EnterScope()) _game.Services.ExtraTurns.EnqueueExtraTurn(Bob);

        await _game.PlayOnAsync(Alice, turn: 1, lastTurn: 2);

        steps.Should().Contain(s => s.StepType == StepStateType.Untap && ReferenceEquals(s.Player, Bob));
        await TurnAsync(Alice, 5);
        swamp.IsTapped.Should().BeTrue("this is Alice's first untap step since");
        await TurnAsync(Alice, 8);
        swamp.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule500_7_ItsCastersExtraUntapStepIsTheNextOne()
    {
        var swamp = Land(Alice, "Swamp");
        _game.SetTurn(Alice);
        await CastAsync(Alice, "Bontu's Last Reckoning", "1BB");
        Tap(swamp);
        var steps = _game.Record<StepStartedEvent>();
        using (_game.Game.EnterScope()) _game.Services.ExtraTurns.EnqueueExtraTurn(Alice);

        await _game.PlayOnAsync(Alice, turn: 1, lastTurn: 2);

        steps.Should().Contain(s => s.StepType == StepStateType.Untap && ReferenceEquals(s.Player, Alice));
        swamp.IsTapped.Should().BeTrue("the extra turn's untap step was the next one");
        await TurnAsync(Alice, 5);
        swamp.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule109_5_ACopyHoldsItsOwnControllersLandsToo()
    {
        var swamp = Land(Alice, "Swamp");
        var island = Land(Bob, "Island");
        var forest = Land(Carol, "Forest");
        var reckoning = _game.Place(Alice, "Bontu's Last Reckoning", ZoneType.Hand);
        var reverberate = _game.Place(Bob, "Reverberate", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "1BB");
        (await _game.CastAsync(Alice, reckoning)).Should().BeTrue();
        _game.AddMana(Bob, "RR");
        (await _game.CastAsync(Bob, reverberate, _game.Game.Services.Stack.Top!)).Should().BeTrue();
        await _game.ResolveAsync();
        Tap(swamp, island, forest);

        await TurnAsync(Bob, 2);
        island.IsTapped.Should().BeTrue("\"you\" on Bob's copy is Bob");
        await TurnAsync(Carol, 3);
        forest.IsTapped.Should().BeFalse();
        await TurnAsync(Alice, 4);
        swamp.IsTapped.Should().BeTrue("the original names Alice");
        await TurnAsync(Bob, 5);
        island.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Rhonas's Last Stand", 1)]
    public async Task Rule611_2c_RhonassMakesItsSnakeAndHoldsItsCastersLands()
    {
        var forest = Land(Alice, "Forest");
        var bobs = Land(Bob, "Island");
        _game.SetTurn(Alice);

        await CastAsync(Alice, "Rhonas's Last Stand", "GG");

        var snake = Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().ContainSingle().Subject;
        snake.IsToken.Should().BeTrue();
        (snake.GetEffectivePower(), snake.GetEffectiveToughness()).Should().Be((5, 4));
        snake.HasSubtype(CardSubtype.Snake).Should().BeTrue();
        snake.GetEffectiveColors().Should().Equal(ManaColor.Green);
        var late = Land(Alice, "Island");
        Tap(forest, late, snake, bobs);
        await TurnAsync(Bob, 2);
        bobs.IsTapped.Should().BeFalse();
        await TurnAsync(Alice, 4);
        forest.IsTapped.Should().BeTrue();
        late.IsTapped.Should().BeTrue();
        snake.IsTapped.Should().BeFalse("it is not a land");
        await TurnAsync(Alice, 7);
        forest.IsTapped.Should().BeFalse();
        late.IsTapped.Should().BeFalse();
    }

    // ---- "… target player controls … that player's next untap step" ----

    [Fact]
    [Records.Validates("Misstep", 1)]
    public async Task Rule611_2c_MisstepHoldsTheCreaturesThatPlayerControlsAtThatStep()
    {
        var bears = Permanent(Bob, "Grizzly Bears");
        var leaving = Permanent(Bob, "Hill Giant");
        var land = Land(Bob, "Island");
        var carols = Permanent(Carol, "Grizzly Bears");
        var borrowed = Permanent(Alice, "Hill Giant");
        _game.SetTurn(Alice);

        await CastAsync(Alice, "Misstep", "1U", Bob);

        bears.IsTapped.Should().BeFalse("it taps nothing");
        var late = Permanent(Bob, "Grizzly Bears");
        GiveControl(leaving, Carol);
        GiveControl(borrowed, Bob);
        Tap(bears, leaving, land, carols, borrowed, late);

        await TurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue("Bob's next untap step");
        late.IsTapped.Should().BeTrue("it arrived after the spell resolved");
        borrowed.IsTapped.Should().BeTrue("Bob gained it after the spell resolved");
        land.IsTapped.Should().BeFalse("it is not a creature");
        await TurnAsync(Carol, 3);
        leaving.IsTapped.Should().BeFalse("Bob lost control of it: it untaps in Carol's untap step");
        carols.IsTapped.Should().BeFalse();
        await TurnAsync(Bob, 5);
        bears.IsTapped.Should().BeFalse();
        late.IsTapped.Should().BeFalse();
        borrowed.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Mana Vapors", 1)]
    public async Task Rule611_2c_ManaVaporsHoldsTheLandsThatPlayerControlsAtThatStep()
    {
        var island = Land(Bob, "Island");
        var bears = Permanent(Bob, "Grizzly Bears");
        var mine = Land(Alice, "Swamp");
        var fromHand = _game.Place(Bob, "Mountain", ZoneType.Hand);
        _game.SetTurn(Alice);

        await CastAsync(Alice, "Mana Vapors", "1U", Bob);

        Tap(island, bears, mine);
        _game.Script(Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PlayLand(fromHand));
        var late = (Permanent)fromHand;
        await TurnAsync(Bob, 2);
        island.IsTapped.Should().BeTrue("Bob's next untap step");
        bears.IsTapped.Should().BeFalse("it is not a land");
        late.Zone.Should().Be(ZoneType.Battlefield);
        mine.IsTapped.Should().BeTrue("Alice has had no untap step");
        await TurnAsync(Alice, 4);
        mine.IsTapped.Should().BeFalse("the restriction names Bob");
        await TurnAsync(Bob, 5);
        island.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Exhaustion", 1)]
    public async Task Rule102_2_ExhaustionHoldsTheChosenOpponentsCreaturesAndLands()
    {
        var bears = Permanent(Carol, "Grizzly Bears");
        var forest = Land(Carol, "Forest");
        var ingot = Permanent(Carol, "Darksteel Ingot");
        var bobs = Permanent(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);

        await CastAsync(Alice, "Exhaustion", "2U", Carol);

        _game.Script(Alice).TargetRequestsSeen.Single().LegalCandidates
            .Should().BeEquivalentTo([Bob, Carol], "\"target opponent\"");
        var late = Land(Carol, "Island");
        Tap(bears, forest, ingot, bobs, late);
        await TurnAsync(Bob, 2);
        bobs.IsTapped.Should().BeFalse();
        await TurnAsync(Carol, 3);
        bears.IsTapped.Should().BeTrue();
        forest.IsTapped.Should().BeTrue();
        late.IsTapped.Should().BeTrue();
        ingot.IsTapped.Should().BeFalse("an artifact that is neither");
        await TurnAsync(Carol, 6);
        bears.IsTapped.Should().BeFalse();
        forest.IsTapped.Should().BeFalse();
        late.IsTapped.Should().BeFalse();
    }

    // ---- what it covers is judged at the step (CR 611.2c, 613.1d) ----

    [Fact]
    public async Task Rule613_1d_APermanentThatIsACreatureOnlyBeforeThatStepIsNotHeld()
    {
        var vault = Land(Bob, "Mutavault");
        var island = Land(Bob, "Island");
        _game.SetTurn(Alice);
        await CastAsync(Alice, "Misstep", "1U", Bob);
        _game.Script(Bob).QueueManaFrom(island);
        (await _game.ActivateAsync(Bob, vault.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>()
            .Single(a => a is not Majik.Core.Abilities.IManaAbility))).Should().BeTrue();
        await _game.ResolveAsync();
        vault.IsEffectivelyCreature().Should().BeTrue();
        Tap(vault);

        await _game.PlayOnAsync(Alice, turn: 1, lastTurn: 1);
        await TurnAsync(Bob, 2);

        vault.IsTapped.Should().BeFalse("at Bob's untap step it is only a land");
    }

    [Fact]
    public async Task Rule613_1d_APermanentThatBecomesACreatureLaterIsHeld()
    {
        var island = Land(Bob, "Island");
        _game.SetTurn(Alice);
        await CastAsync(Alice, "Misstep", "1U", Bob);
        Tap(island);
        // It becomes a 2/2 creature, and stays one.
        using (_game.Game.EnterScope())
            TypeEffects.RegisterLandAnimation(_game.Services.Effects, island, CardSubtype.Elemental, 2, 2, grantsHaste: false);

        await TurnAsync(Bob, 2);

        island.IsTapped.Should().BeTrue("it is a creature at that step");
        await TurnAsync(Bob, 5);
        island.IsTapped.Should().BeFalse();
    }

    // ---- made in that player's own upkeep (CR 502.3, 502.4) ----

    [Fact]
    public async Task Rule502_4_OneMadeInThatPlayersUpkeepWaitsForTheirNextUntapStep()
    {
        var bears = Permanent(Alice, "Grizzly Bears");
        _game.SetTurn(Alice);
        await TurnAsync(Bob, 2);
        await TurnAsync(Carol, 3);
        // No card of this shape can be cast in its caster's upkeep, so a spell
        // that does the same is put on the stack there.
        _game.Script(Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Tap(bears);
            _game.PushSpell(Alice, _game.Place(Alice, new Sorcery("Upkeep restriction", "{0}"), ZoneType.Hand),
                new Effect("creatures you control don't untap",
                    () => UntapStepRestrictions.SkipNextUntapStepOf(Alice, CardType.Creature)));
            return PriorityAction.Pass;
        });

        await TurnAsync(Alice, 4);

        _game.Game.Services.Stack.IsEmpty.Should().BeTrue("it resolved in the upkeep");
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Alice, 7);
        bears.IsTapped.Should().BeTrue("turn 7's untap step is the next one after that upkeep");
        await TurnAsync(Alice, 10);
        bears.IsTapped.Should().BeFalse();
    }

    // ---- a player leaves (CR 800.4a) ----

    [Fact]
    public async Task Rule800_4a_ItOutlastsItsCasterLeavingTheGame()
    {
        var bears = Permanent(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        await CastAsync(Alice, "Misstep", "1U", Bob);
        Tap(bears);
        var departure = _game.Game.ConcedeWhenNextChecked(Alice);
        await _game.ResolveAsync();
        await departure;

        await TurnAsync(Bob, 2);

        bears.IsTapped.Should().BeTrue("the spell's effect does not leave with its caster");
        await TurnAsync(Bob, 4);
        bears.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule800_4a_WhatTheNamedPlayerControlledIsNotHeldOnceTheyLeave()
    {
        var bears = Permanent(Alice, "Grizzly Bears");
        _game.SetTurn(Alice);
        GiveControl(bears, Bob);
        await CastAsync(Alice, "Misstep", "1U", Bob);
        Tap(bears);
        var departure = _game.Game.ConcedeWhenNextChecked(Bob);
        await _game.ResolveAsync();
        await departure;

        bears.Controller.Should().Be(Alice);
        await TurnAsync(Alice, 4);

        bears.IsTapped.Should().BeFalse("it named Bob's untap step, and Alice controls the creature");
    }

    // ---- helpers ----

    private Permanent Permanent(Player player, string name) => (Permanent)_game.Place(player, name);

    private Permanent Land(Player player, string name) => Permanent(player, name);

    private Task TurnAsync(Player player, int turn) => _game.RunTurnAsync(player, turn);

    private void Tap(params Permanent[] permanents)
    {
        using var scope = _game.Game.EnterScope();
        foreach (var permanent in permanents) Fx.Tap(permanent, permanent.Controller);
    }

    private void GiveControl(Permanent permanent, Player to)
    {
        using var scope = _game.Game.EnterScope();
        _game.Services.Effects.Register(ControlEffects.Gain(permanent, to));
    }

    /// <summary><paramref name="player"/> casts <paramref name="name"/> and it resolves.</summary>
    private async Task CastAsync(Player player, string name, string mana, params object[] targets)
    {
        var card = _game.Place(player, name, ZoneType.Hand);
        _game.AddMana(player, mana);
        (await _game.CastAsync(player, card, targets)).Should().BeTrue($"{name} is cast");
        await _game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }
}
