using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"target creature defending player controls gets -3/-0 until end of turn, then create a token that's a copy of
/// this creature." on an attack (project 352984886): one target, then the copy (CR 608.2b, 608.2c, 608.2h, 707.2,
/// 508.4, 508.5).</summary>
public sealed class AttackShrinkAndCopyInAGameTests
{
    private const string Head = "Whenever this creature attacks";

    private const string Words = "target creature defending player controls gets -3/-0 until end of turn, "
        + "then create a token that's a copy of this creature";

    private const string Name = "Fixture Germ";

    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 20)]);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }

    private static Permanent Source(TestGame game) => (Permanent)game.Place(game.Alice,
        (Card)DefinitionBuild.Build(CardDefinition.Creature(Name, "", 3, 3)
            .WithAbility(TriggerProductGame.Frame(Head, Words)).Build(), game.Alice), ZoneType.Battlefield);

    private static Permanent[] Tokens(TestGame game) =>
        [.. game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>()).Where(card => card.IsToken)];

    // Looks at the board in the declare attackers step, after the ability resolved and before the turn ends.
    private static async Task Attack(TestGame game, Permanent attacker, object defender, Action? withAbilityWaiting,
        Action after)
    {
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker,
            defender)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            withAbilityWaiting?.Invoke();
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            after();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task The_target_shrinks_and_a_copy_is_made_that_does_not_attack(int seats)
    {
        using var game = Seats(seats);
        var source = Source(game);
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bear]);
        var looked = false;

        await Attack(game, source, game.Bob, null, () =>
        {
            looked = true;
            Assert.Equal((-1, 2), (bear.GetEffectivePower(), bear.GetEffectiveToughness()));
            var token = Assert.Single(Tokens(game));
            Assert.Same(game.Alice, token.Controller);
            Assert.Equal(Name, token.Name);
            Assert.False(Majik.Core.Combat.CombatStatus.IsAttacking(token));
        });

        Assert.True(looked);
    }

    // CR 608.2b: the one target illegal, nothing happens.
    [Fact]
    public async Task An_illegal_target_means_no_token()
    {
        using var game = Seats(2);
        var source = Source(game);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bear]);

        await Attack(game, source, game.Bob,
            () => game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Graveyard),
            () => Assert.Empty(Tokens(game)));
    }

    // CR 608.2h, 707.2.
    [Fact]
    public async Task A_departed_source_is_copied_as_it_last_was()
    {
        using var game = Seats(2);
        var source = Source(game);
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bear]);

        await Attack(game, source, game.Bob,
            () => game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile),
            () =>
            {
                Assert.Equal(-1, bear.GetEffectivePower());
                Assert.Equal(Name, Assert.Single(Tokens(game)).Name);
            });
    }

    // CR 508.5: an attacked planeswalker's controller is the defending player.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task The_controller_of_an_attacked_planeswalker_is_the_defending_player(int seats)
    {
        using var game = Seats(seats);
        var source = Source(game);
        var walker = (Permanent)game.Place(game.Bob, "Jace Beleren");
        walker.Counters.Add(Majik.Core.Counters.CounterType.Loyalty, 5);
        var theirs = (Creature)game.Place(game.Bob, "Grizzly Bears");
        foreach (var other in game.Players.Skip(2)) game.Place(other, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([theirs]);

        await Attack(game, source, walker, null, () =>
        {
            Assert.Equal(-1, theirs.GetEffectivePower());
            Assert.Single(Tokens(game));
        });
    }

    // CR 603.3c: no creature to target, the ability is removed and no token is made.
    [Fact]
    public async Task With_no_creature_to_target_nothing_happens()
    {
        using var game = Seats(2);
        var source = Source(game);

        await Attack(game, source, game.Bob, null, () => { });

        Assert.Empty(Tokens(game));
    }
}
