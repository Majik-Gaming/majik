using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// Project 352462426 — the events of a permanent's own, on real cards at two and four seats: several defenders, double
/// strike, a source that changed control or left, targets that are gone, and a step of another player's turn. The product's
/// games (<c>TriggerProductInAGameTests</c>) play each event once; these are the cases around it.
/// </summary>
public sealed class OwnEventRulesTests : IDisposable
{
    private static readonly string[] Library = Enumerable.Repeat("Wastes", 12).ToArray();

    private TestGame _game = null!;
    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;

    public void Dispose() => _game?.Dispose();

    private void Seat(int seats, int aliceLife = 20) => _game = seats == 2
        ? new TestGame(alice: new(aliceLife, Library), bob: new(Deck: Library))
        : new TestGame(alice: new(aliceLife, Library), bob: new(Deck: Library), carol: new(Deck: Library), dave: new(Deck: Library));

    private Permanent Put(Player player, string name)
    {
        var permanent = (Permanent)_game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private Task Attack(params (Permanent Attacker, object Defender)[] attacks)
    {
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueAttackers(new CombatPlan([.. attacks.Select(a => new AttackerDeclaration(a.Attacker, a.Defender))]));
        return _game.RunTurnAsync(Alice);
    }

    private int[] Lives() => [.. _game.Players.Select(seat => seat.LifeTotal)];
    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();
    private static int Treasures(Player player) => player.Zones.Battlefield.GetCards().Count(card => card.Name == "Treasure Token");

    // CR 510.2, 603.2c: each creature sees its own damage, whichever player it hit. One card is the turn's draw.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachCreatureThatHitsAPlayerDrawsForItself(int seats)
    {
        Seat(seats);
        await Attack((Put(Alice, "Stealer of Secrets"), Bob), (Put(Alice, "Scroll Thief"), _game.Players[^1]));

        Hand(Alice).Should().Be(3);
        _game.Players.Skip(1).Should().OnlyContain(seat => Hand(seat) == 0);
    }

    // CR 508.3a: "each opponent" is every opponent, attacked or not, once for each attacker.
    [Fact]
    public async Task TwoAttackersAtTwoPlayersReachEveryOpponentTwice()
    {
        Seat(4);
        await Attack((Put(Alice, "Infectious Horror"), Bob), (Put(Alice, "Vicious Conquistador"), _game.Carol));

        Lives().Should().Equal(20, 20 - 2 - 1 - 2, 20 - 2 - 1 - 1, 20 - 2 - 1);
    }

    // CR 510.4, 702.4b: a double striker deals combat damage twice, so its ability triggers twice.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADoubleStrikerTriggersInBothDamageSteps(int seats)
    {
        Seat(seats);
        await Attack((Put(Alice, "Gimli of the Glittering Caves"), Bob));

        Treasures(Alice).Should().Be(2);
        Bob.LifeTotal.Should().Be(18);
    }

    // CR 510.1c, 603.2g: damage to a blocker, damage that is prevented and damage to a planeswalker are not that event.
    [Theory]
    [InlineData("blocked")]
    [InlineData("prevented")]
    [InlineData("planeswalker")]
    public async Task NoCombatDamageToAPlayerNoTrigger(string how)
    {
        Seat(4);
        var thief = Put(Alice, "Stealer of Secrets");
        object defender = Bob;
        if (how == "blocked")
            _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(Put(Bob, "Memnite"), thief)]));
        if (how == "planeswalker")
            defender = _game.Place(Bob, (Card)Majik.Core.Definitions.DefinitionBuild.Build(
                Majik.Core.Definitions.CardDefinition.Planeswalker("Fixture Walker", "{3}{U}", 5).Build(), Bob));
        if (how == "prevented")
        {
            var fog = _game.Place(Bob, "Fog", ZoneType.Hand);
            Put(Bob, "Forest");
            _game.Script(Bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.CastSpell(fog, []));
        }

        await Attack((thief, defender));

        thief.IsTapped.Should().BeTrue("it attacked");
        Hand(Alice).Should().Be(1, "only the turn's draw");
        Bob.LifeTotal.Should().Be(20);
        if (how == "prevented") Bob.Zones.Graveyard.GetCards().Should().Contain(card => card.Name == "Fog");
        if (how == "planeswalker") ((Permanent)defender).Counters.Count(CounterType.Loyalty).Should().Be(3);
    }

    // CR 603.2: the step of another player's turn is not "your" step.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStepTriggersOnItsControllersTurnOnly(int seats)
    {
        Seat(seats);
        Put(Alice, "Moroii");
        Put(Alice, "Luke Cage, Hero for Hire");
        Put(Alice, "Dogged Pursuit");

        foreach (var seat in _game.Players.Skip(1)) await _game.RunTurnAsync(seat);
        Lives().Should().OnlyContain(life => life == 20);
        Treasures(Alice).Should().Be(0);

        await _game.RunTurnAsync(Alice, 6);
        Lives().Should().Equal([20, .. Enumerable.Repeat(19, seats - 1)], "one lost at upkeep, one gained at the end step");
        Treasures(Alice).Should().Be(1);
    }

    // CR 603.2, 109.5: "your upkeep" follows control.
    [Fact]
    public async Task AStolenSourceTriggersInItsNewControllersStep()
    {
        Seat(4);
        var djinn = Put(Alice, "Benthic Djinn");
        djinn.ChangeController(Bob);

        await _game.RunTurnAsync(Alice);
        Lives().Should().Equal(20, 20, 20, 20);
        await _game.RunTurnAsync(Bob, 3);
        Lives().Should().Equal(20, 18, 20, 20);
    }

    // CR 704.5a: losing the last life at the upkeep loses the game; the draw before it still happens.
    [Fact]
    public async Task TheLastLifeLostToTheArenaLosesTheGame()
    {
        Seat(2, aliceLife: 1);
        Put(Alice, "Phyrexian Arena");
        _game.SetTurn(Alice);

        await _game.BeginStepAsync(StepStateType.Upkeep);

        Alice.LifeTotal.Should().Be(0);
        Alice.HasLost.Should().BeTrue();
    }

    // CR 603.10a: a source that dies is judged as it last was: the player who controlled it is "you", who is asked and draws.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheLastControllerOfASourceThatDiedIsAsked(bool draws)
    {
        Seat(4);
        var oculus = Put(Alice, "Oculus");
        oculus.ChangeController(Bob);
        _game.Script(Bob).QueueYesNo(draws);

        _game.Leave(oculus, ZoneType.Graveyard);
        await _game.ResolveAsync();

        _game.Script(Bob).YesNoAsked.Should().ContainSingle();
        _game.Script(Alice).YesNoAsked.Should().BeEmpty();
        Hand(Bob).Should().Be(draws ? 1 : 0);
        Hand(Alice).Should().Be(0);
        Alice.Zones.Graveyard.GetCards().Should().Contain(oculus);
    }

    // CR 700.4: exile is not death.
    [Fact]
    public async Task ASourceThatIsExiledDidNotDie()
    {
        Seat(2);
        _game.Leave(Put(Alice, "Tattered Mummy"), ZoneType.Exile);
        await _game.ResolveAsync();
        Lives().Should().Equal(20, 20);
    }

    // CR 603.10a: all that die at once see it. With every creature dead the target is missing and the ability is
    // removed whole, its life too (CR 603.3d).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CreaturesThatDieTogetherEachTrigger(int seats)
    {
        Seat(seats);
        Put(Alice, "Blistergrub");
        Put(Alice, "Blistergrub").IsToken = true;
        Put(Alice, "Vengeant Vampire");
        Put(Bob, "Grizzly Bears");
        var wrath = _game.Place(Alice, "Day of Judgment", ZoneType.Hand);
        _game.AddMana(Alice, "WWWW");

        (await _game.CastAsync(Alice, wrath)).Should().BeTrue();
        await _game.ResolveAsync();

        Lives().Should().Equal([20, .. Enumerable.Repeat(16, seats - 1)]);
    }

    // CR 608.2b: with its one target gone the ability does nothing, the life included.
    [Theory]
    [InlineData(true, 20)]
    [InlineData(false, 24)]
    public async Task AJoinedInstructionWithNoLegalTargetDoesNothing(bool targetLeaves, int life)
    {
        Seat(4);
        var bears = Put(Bob, "Grizzly Bears");
        var vampire = Put(Alice, "Vengeant Vampire");
        _game.Script(Alice).QueueTargets([bears]);
        _game.Script(Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (targetLeaves) _game.Leave(bears, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        _game.Leave(vampire, ZoneType.Graveyard);
        await _game.ResolveAsync();

        bears.Zone.Should().Be(targetLeaves ? ZoneType.Exile : ZoneType.Graveyard);
        Alice.LifeTotal.Should().Be(life);
    }

    // CR 115.1b, 603.3d: a target that is not optional is chosen even when it is the player's own.
    [Theory]
    [InlineData("Angel of Despair", "Angel of Despair")]
    [InlineData("Manic Vandal", "Sol Ring")]
    [InlineData("Goblin Settler", "Forest")]
    public async Task AMandatoryTargetMayBeOnesOwn(string card, string only)
    {
        Seat(4);
        if (card != only) Put(Alice, only);
        _game.Script(Alice).OtherTargets = request =>
        {
            request.MinTargets.Should().Be(1);
            request.LegalCandidates.Should().ContainSingle();
            return [.. request.LegalCandidates];
        };

        _game.Enter(Alice, card);
        await _game.ResolveAsync();

        Alice.Zones.Graveyard.GetCards().Should().ContainSingle().Which.Name.Should().Be(only);
    }

    // CR 115.6: "up to one" may be none, and the permanent stays.
    [Theory]
    [InlineData("Chomping Changeling")]
    [InlineData("Myconid Spore Tender")]
    [InlineData("Rock Soldiers")]
    public async Task UpToOneTargetMayBeNone(string card)
    {
        Seat(4);
        var ring = Put(Bob, "Sol Ring");
        _game.Script(Alice).QueueTargets([]);

        _game.Enter(Alice, card);
        await _game.ResolveAsync();

        _game.Script(Alice).TargetRequestsSeen.Should().ContainSingle().Which.MinTargets.Should().Be(0);
        ring.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.5: the target of "you may destroy" is chosen first and the player is asked as the ability resolves.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task YouMayDestroyIsAskedAsItResolves(bool yes)
    {
        Seat(4);
        var bears = Put(Bob, "Grizzly Bears");
        _game.Script(Alice).QueueTargets([bears]);
        _game.Script(Alice).QueueYesNo(yes);

        _game.Enter(Alice, "Serpent Assassin");
        await _game.ResolveAsync();

        bears.Zone.Should().Be(yes ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 400.7, 608.2c: an attacker that left before the ability resolves gets no counter, there or as it returns.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAttackersCounterGoesOnlyOnTheAttacker(bool leaves)
    {
        Seat(4);
        var officer = Put(Alice, "Operations Officer");
        _game.Script(Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (leaves)
            {
                _game.Leave(officer, ZoneType.Exile);
                _game.Services.Zones.MoveCard(officer, ZoneType.Exile, ZoneType.Battlefield, Alice);
            }
            return PriorityAction.Pass;
        });

        await Attack((officer, _game.Carol));

        ((Permanent)Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Operations Officer"))
            .Counters.Count(CounterType.PlusOnePlusOne).Should().Be(leaves ? 0 : 1);
        _game.Carol.LifeTotal.Should().Be(leaves ? 20 : 17);
        Alice.LifeTotal.Should().Be(leaves ? 20 : 23, "lifelink counts the counter");
    }

    // CR 707.2, 707.5: a copy enters with the copied ability, which sees that entry.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyTriggersOnItsOwnEntry(int seats)
    {
        Seat(seats);
        _game.Script(Alice).QueueFromPile(Put(Bob, "Siege Rhino"));

        var clone = (Permanent)await _game.EnterAsync(Alice, "Clone");
        await _game.ResolveAsync();

        _game.Services.Effects.Compute(clone).Name.Should().Be("Siege Rhino");
        Lives().Should().Equal([23, .. Enumerable.Repeat(17, seats - 1)]);
    }

    // CR 702.122a, 702.19b: the counter a crewed Vehicle puts on itself as it attacks tramples over with it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACrewedVehiclesAttackCounterCountsForItsTrample(int seats)
    {
        Seat(seats);
        var express = Put(Alice, "Untethered Express");
        var crew = Put(Alice, "Memnite");
        var bears = Put(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(express, Bob)]));
        _game.Script(Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateAbility(
            express.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single(), [crew]));
        _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(bears, express)]));
        _game.Script(Alice).QueueCombatDamage(2, 3);

        await _game.RunTurnAsync(Alice);

        crew.IsTapped.Should().BeTrue();
        Bob.LifeTotal.Should().Be(17, "five power, two of it for the blocker");
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 700.4: a permanent dies from the battlefield whatever its types are, so a Vehicle nobody crewed does.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AVehicleThatIsNoCreatureDies(int seats)
    {
        Seat(seats);
        var warship = Put(Alice, "Fire Nation Warship");
        warship.IsEffectivelyCreature().Should().BeFalse();

        _game.Leave(warship, ZoneType.Graveyard);
        await _game.ResolveAsync();

        Alice.Zones.Battlefield.GetCards().Should().ContainSingle().Which.Name.Should().Be("Clue Token");
    }
}
