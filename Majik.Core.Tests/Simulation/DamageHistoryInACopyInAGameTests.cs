using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5774 — "dealt damage by this creature this turn" (Steel Hellkite, Hope of
/// Ghirapur) is read from the turn's history of damage, which a simulated copy
/// of a game has, so both work in the bot's search as they do in the game.
/// Three seats throughout.
/// </summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class DamageHistoryInACopyInAGameTests : IDisposable
{
    private readonly TestGame _game = new(
        alice: new(Deck: ["Island", "Island", "Island", "Island"]),
        bob: new(Deck: ["Island", "Island", "Island"]),
        carol: new(Deck: ["Island", "Island", "Island"]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose() => _game.Dispose();

    private Permanent Put(Player player, string name) => (Permanent)_game.Place(player, name);

    private static ActivatedAbility Sweep(Permanent hellkite) =>
        hellkite.Abilities.OfType<ActivatedAbility>().Single(a => a.OnceEachTurn);

    private static ActivatedAbility Sacrifice(Permanent hope) =>
        hope.Abilities.OfType<ActivatedAbility>().Single();

    // CR 601.2c — the players Alice is offered in the copy. None is named, so nothing is activated.
    private async Task<IReadOnlyList<object>> HopeTargets(GameCopy copy, Permanent hope)
    {
        var asked = copy.Script(Alice).TargetRequestsSeen.Count();
        (await copy.ActAsync(Alice, new PriorityAction.ActivateAbility(Sacrifice(copy.Of(hope)), []))).Should().BeFalse();
        return copy.Script(Alice).TargetRequestsSeen.Skip(asked).Single().LegalCandidates;
    }

    private static CombatPlan Attack(Permanent attacker, Player defender) =>
        new([new AttackerDeclaration(attacker, defender)]);

    private static async Task SweepIn(GameCopy copy, Player alice, Permanent hellkite, int x)
    {
        copy.Script(alice).QueueX(x);
        (await copy.ActAsync(alice, new PriorityAction.ActivateAbility(Sweep(copy.Of(hellkite)), []))).Should().BeTrue();
        await copy.ResolveAsync();
    }

    [Fact]
    public void BloodthirstXReadsTheIndependentHistoryInEachFork()
    {
        var source = Put(Alice, "Grizzly Bears");
        var bearer = new Creature("Bloodthirst test creature", "1", 2, 2);
        bearer.AddAbility(BloodthirstReplacement.Marker(bearer, Alice, null));
        _game.Place(Alice, bearer, ZoneType.Library);
        DamageFunnel.Deal(Bob, 2, source);
        _game.Leave(source, ZoneType.Exile);

        using var first = new GameCopy(_game);
        using var second = new GameCopy(_game);
        using (first.Game.EnterScope()) DamageFunnel.Deal(first.Of(Carol), 3, first.Of(source));
        Enter(first.Game, first.Of(Alice), first.Of(bearer)).Should().Be(5);
        Enter(second.Game, second.Of(Alice), second.Of(bearer)).Should().Be(2);
        Enter(_game.Game, Alice, bearer).Should().Be(2);

        static int Enter(Majik.Core.Game.Game game, Player player, Permanent creature)
        {
            using var scope = game.EnterScope();
            game.Services.Zones.MoveCard(creature, ZoneType.Library, ZoneType.Battlefield, player);
            return creature.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne);
        }
    }

    // CR 510.2 — the damage is dealt inside the copy, by the copy's creature.
    [Fact]
    public async Task HellkiteThatHitsInACopy_DestroysInTheCopyOnly()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        Put(Alice, "Wastes");
        Put(Alice, "Wastes");
        var bobs = Put(Bob, "Grizzly Bears");
        var carols = Put(Carol, "Grizzly Bears");
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueAttackers(Attack(copy.Of(hellkite), copy.Of(Bob)));

        await copy.RunTurnAsync(Alice, turn: 1);
        await SweepIn(copy, Alice, hellkite, 2);

        copy.Of(Bob).LifeTotal.Should().Be(15);
        copy.Of(bobs).Zone.Should().Be(ZoneType.Graveyard, "Bob was dealt combat damage by it");
        copy.Of(carols).Zone.Should().Be(ZoneType.Battlefield);
        bobs.Zone.Should().Be(ZoneType.Battlefield, "the game copied is untouched");
        _game.Services.TurnState.PlayersDealtCombatDamageThisTurn.Should().Be(0);
    }

    [Fact]
    public async Task DamageBeforeAndAfterTheCopy_BothCountInTheCopy_OnlyTheFirstInTheGame()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        Put(Alice, "Wastes");
        Put(Alice, "Wastes");
        var bobs = Put(Bob, "Grizzly Bears");
        var carols = Put(Carol, "Grizzly Bears");
        _game.Script(Alice).QueueAttackers(Attack(hellkite, Bob));
        await _game.RunTurnAsync(Alice, turn: 1);
        using var copy = new GameCopy(_game, step: StepStateType.PostCombatMain);

        using (copy.Game.EnterScope())
            DamageFunnel.Deal(copy.Of(Carol), 5, copy.Of(hellkite), combat: true);
        await SweepIn(copy, Alice, hellkite, 2);

        copy.Of(bobs).Zone.Should().Be(ZoneType.Graveyard);
        copy.Of(carols).Zone.Should().Be(ZoneType.Graveyard);

        _game.AddMana(Alice, "2");
        _game.Script(Alice).QueueX(2);
        (await _game.ActivateAsync(Alice, Sweep(hellkite))).Should().BeTrue();
        await _game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Graveyard);
        carols.Zone.Should().Be(ZoneType.Battlefield, "Carol was hit only in the copy");
    }

    // CR 611.2b — the restriction lasts until Alice's next turn, in the copy.
    [Fact]
    public async Task HopeThatHitsInACopy_StopsThatPlayerThere_UntilItsControllersNextTurn()
    {
        var hope = Put(Alice, "Hope of Ghirapur");
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        Put(Bob, "Mountain");
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueAttackers(Attack(copy.Of(hope), copy.Of(Bob)));
        await copy.RunTurnAsync(Alice, turn: 1);

        copy.Script(Alice).QueueTargets([copy.Of(Bob)]);
        (await copy.ActAsync(Alice, new PriorityAction.ActivateAbility(Sacrifice(copy.Of(hope)), []))).Should().BeTrue();
        copy.Script(Alice).TargetRequestsSeen.Last().LegalCandidates.Should().Equal(copy.Of(Bob));
        await copy.ResolveAsync();

        copy.Of(hope).Zone.Should().Be(ZoneType.Graveyard);
        CastingRestrictions.CannotCastNoncreatureSpell(copy.Of(Bob)).Should().BeTrue();
        using (_game.Game.EnterScope())
            CastingRestrictions.CannotCastNoncreatureSpell(Bob).Should().BeFalse("the game copied is untouched");
        hope.Zone.Should().Be(ZoneType.Battlefield);

        await copy.RunTurnAsync(Bob, turn: 2);
        await copy.RunTurnAsync(Carol, turn: 3);
        CastingRestrictions.CannotCastNoncreatureSpell(copy.Of(Bob)).Should().BeTrue("Alice's next turn has not begun");
        await copy.RunTurnAsync(Alice, turn: 4);
        CastingRestrictions.CannotCastNoncreatureSpell(copy.Of(Bob)).Should().BeFalse();
    }

    // "This turn" — a turn that begins in the copy forgets the damage; the game's history stays.
    [Fact]
    public async Task ATurnBegunInTheCopy_ForgetsTheDamageThereOnly()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var hope = Put(Alice, "Hope of Ghirapur");
        Put(Alice, "Wastes");
        Put(Alice, "Wastes");
        var bobs = Put(Bob, "Grizzly Bears");
        _game.Script(Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(hellkite, Bob), new AttackerDeclaration(hope, Bob)]));
        await _game.RunTurnAsync(Alice, turn: 1);
        using var copy = new GameCopy(_game, step: StepStateType.PostCombatMain);

        await copy.RunTurnAsync(Bob, turn: 2);

        (await HopeTargets(copy, hope)).Should().BeEmpty("no player was dealt combat damage by it this turn");
        await SweepIn(copy, Alice, hellkite, 2);
        copy.Of(bobs).Zone.Should().Be(ZoneType.Battlefield);
        copy.Services.TurnState.PlayersDealtCombatDamageThisTurn.Should().Be(0);
        _game.Services.TurnState.PlayersDealtCombatDamageThisTurn.Should().Be(1, "the game's turn has not changed");
    }

    // Vivien's Stampede and Tymna count the players: one history, copied.
    [Fact]
    public async Task ACopy_CountsTheSamePlayersDealtCombatDamage()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var hope = Put(Alice, "Hope of Ghirapur");
        _game.Script(Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(hellkite, Bob), new AttackerDeclaration(hope, Carol)]));
        await _game.RunTurnAsync(Alice, turn: 1);
        _game.Services.TurnState.PlayersDealtCombatDamageThisTurn.Should().Be(2);

        using var copy = new GameCopy(_game, step: StepStateType.PostCombatMain);

        copy.Services.TurnState.PlayersDealtCombatDamageThisTurn.Should().Be(2);
    }

    // CR 400.7 — the permanent that returns is a new object, which has dealt no damage.
    [Fact]
    public async Task CreaturesThatLeaveAndReturnInTheCopy_HaveDealtNoDamageThere()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var hope = Put(Alice, "Hope of Ghirapur");
        Put(Alice, "Wastes");
        Put(Alice, "Wastes");
        var bobs = Put(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(copy.Of(hellkite), copy.Of(Bob)), new AttackerDeclaration(copy.Of(hope), copy.Of(Bob))]));
        await copy.RunTurnAsync(Alice, turn: 1);

        foreach (var creature in new[] { hellkite, hope })
        {
            await copy.MoveAsync(copy.Of(creature), ZoneType.Exile);
            await copy.MoveAsync(copy.Of(creature), ZoneType.Battlefield);
        }

        (await HopeTargets(copy, hope)).Should().BeEmpty("the new Hope has dealt nobody damage");
        await SweepIn(copy, Alice, hellkite, 2);
        copy.Of(bobs).Zone.Should().Be(ZoneType.Battlefield);
        copy.Services.TurnState.PlayersDealtCombatDamageThisTurn.Should().Be(1, "Bob was still dealt combat damage");
    }

    // Probe: the creatures are not on the battlefield when the copy is made.
    [Fact]
    public async Task CreaturesThatEnterInTheCopy_HaveTheirDamageCountedThere()
    {
        var hellkite = (Permanent)_game.Place(Alice, "Steel Hellkite", ZoneType.Hand);
        var hope = (Permanent)_game.Place(Alice, "Hope of Ghirapur", ZoneType.Hand);
        Put(Alice, "Wastes");
        Put(Alice, "Wastes");
        var bobs = Put(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        await copy.MoveAsync(copy.Of(hellkite), ZoneType.Battlefield);
        await copy.MoveAsync(copy.Of(hope), ZoneType.Battlefield);
        copy.Script(Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(copy.Of(hellkite), copy.Of(Bob)), new AttackerDeclaration(copy.Of(hope), copy.Of(Bob))]));
        await copy.RunTurnAsync(Alice, turn: 4);

        copy.Script(Alice).QueueTargets([copy.Of(Bob)]);
        (await copy.ActAsync(Alice, new PriorityAction.ActivateAbility(Sacrifice(copy.Of(hope)), []))).Should().BeTrue();
        await copy.ResolveAsync();
        await SweepIn(copy, Alice, hellkite, 2);

        copy.Of(Bob).LifeTotal.Should().Be(14);
        copy.Of(bobs).Zone.Should().Be(ZoneType.Graveyard);
    }
}
