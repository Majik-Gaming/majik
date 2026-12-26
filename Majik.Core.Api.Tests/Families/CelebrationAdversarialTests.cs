using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The entry count of Celebration where several things happen at once: permanents that change each other's types as
/// they enter together, entries under several players, the change between two combat damage steps, copies of a game made
/// while the condition is true, and the two evaluators asked the same question.</summary>
[Trait("Category", "Guard")]
public sealed class CelebrationAdversarialTests
{
    private const string PieWielder = "Gallant Pie-Wielder"; // 2/3 first strike; double strike while it holds

    private static TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Forest", 12)]);

    /// <summary>Both evaluators give the same answer, and it is <paramref name="expected"/> (CR 611.3a, 613).</summary>
    private static void ShouldRead(Core.Game.Game game, Permanent creature, bool expected, int power, int toughness, string? keyword = null)
    {
        using var scope = game.EnterScope();
        var row = LegacyBoard.Capture(game).Compute()[creature.Ref];
        (row.Power, row.Toughness).Should().Be((power, toughness), "the layer engine");
        StaticBonusProof.Stats(creature).Should().Be((power, toughness), "the live evaluator");
        if (keyword is null) return;
        row.HasKeyword(keyword).Should().Be(expected, "the layer engine");
        StaticBonusProof.Keywords(creature).Contains(keyword, StringComparer.OrdinalIgnoreCase).Should().Be(expected, "the live evaluator");
    }

    // Its static ability starts as it enters, as a printed one does (CR 611.3a).
    private static Permanent Landmaker(TestGame game)
    {
        var card = new Enchantment("Fixture Landmaker", "{4}");
        new CardBuildContext(game.Alice, null, game.Services).ContinuousEffectWhileOnBattlefield(card, static source =>
            new DefinedStaticEffect(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Land]))), Layer.Type, source));
        return card;
    }

    // CR 603.6a, 613.1d: the entrants are judged on the board they make together, in either order of the instruction.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEntrantAnotherEntrantMakesALandIsNotCounted(bool landmakerFirst)
    {
        using var game = new TestGame();
        var landmaker = game.Place(game.Alice, Landmaker(game), ZoneType.Hand);
        var memnite = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        ICard[] cards = landmakerFirst ? [landmaker, memnite] : [memnite, landmaker];
        using var scope = game.Game.EnterScope();

        game.Services.Zones.MoveCardsTo([.. cards.Select(c => new ZoneMove(c, ZoneType.Battlefield, game.Alice))]);

        CurrentCharacteristics.HasType(memnite, CardType.Land).Should().BeTrue();
        game.Services.TurnState.NonlandEntriesOf(game.Alice).Should().Be(1, "only the enchantment entered as a nonland permanent");
    }

    // CR 110.2, 603.6a: one event, each entry for the player it entered under, on another player's turn.
    [Fact]
    public void OneEventCountsForEachPlayerItsPermanentsEnteredUnder()
    {
        using var game = new TestGame(new(), new(), new());
        game.SetTurn(game.Bob, turn: 2);
        var seats = new[] { game.Alice, game.Bob, game.Carol };
        var mice = seats.Select(p => (Permanent)game.Place(p, "Armory Mice")).ToArray();
        Player[] under = [game.Alice, game.Alice, game.Bob, game.Carol, game.Carol, game.Carol];
        var moves = under.Select(p => new ZoneMove(game.Place(game.Bob, "Memnite", ZoneType.Library), ZoneType.Battlefield, p)).ToArray();
        using var scope = game.Game.EnterScope();

        game.Services.Zones.MoveCardsTo(moves);

        seats.Select(game.Services.TurnState.NonlandEntriesOf).Should().Equal(2, 1, 3);
        ShouldRead(game.Game, mice[0], true, 3, 3);
        ShouldRead(game.Game, mice[1], false, 3, 1);
        ShouldRead(game.Game, mice[2], true, 3, 3);
    }

    // CR 110.2, 611.3a: "your" is the creature's controller now; the count is what each player had.
    [Fact]
    public void ACreatureThatChangesControlAsksItsNewControllersCount()
    {
        using var game = new TestGame();
        var guest = (Permanent)game.Place(game.Alice, "Grand Ball Guest");
        game.Enter(game.Alice, "Memnite");
        game.Enter(game.Alice, "Memnite");
        ShouldRead(game.Game, guest, true, 3, 3, "Trample");

        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(guest, game.Bob));
        ShouldRead(game.Game, guest, false, 2, 2, "Trample");

        game.Enter(game.Bob, "Memnite");
        game.Enter(game.Bob, "Memnite");
        ShouldRead(game.Game, guest, true, 3, 3, "Trample");
    }

    // CR 510.4, 702.4b: it dealt first-strike damage; tokens made before the second step give it double strike, so it
    // deals damage again. Without them it does not.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EntriesBetweenTheTwoDamageStepsGiveASecondHit(bool tokens)
    {
        using var game = new TestGame(Seat(), Seat());
        var wielder = (Permanent)game.Place(game.Alice, PieWielder);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Plains");
        var alarm = game.Place(game.Alice, "Raise the Alarm", ZoneType.Hand);
        // A creature without first strike gives the turn a second damage step in both cases.
        var other = (Permanent)game.Place(game.Alice, "Memnite");
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(wielder, game.Bob), new AttackerDeclaration(other, game.Bob)]));
        if (tokens)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ => new PriorityAction.CastSpell(alarm, []));
        var hits = new List<bool>();
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (ReferenceEquals(hit.Source, wielder)) hits.Add(hit.IsFirstStrike);
        });

        await game.RunTurnAsync(game.Alice, turn: 2);

        hits.Should().Equal(tokens ? [true, false] : [true]);
        game.Bob.LifeTotal.Should().Be(tokens ? 20 - 2 - 2 - 1 : 20 - 2 - 1);
    }

    // CR 611.3a, 704.5g: the bonus ends in combat as the creature comes under a player without the entries, and its damage is lethal.
    [Fact]
    public async Task TheBonusThatEndsInCombatLeavesLethalDamage()
    {
        using var game = new TestGame(Seat(), Seat());
        var mice = (Permanent)game.Place(game.Alice, "Armory Mice");
        var blocker = (Permanent)game.Place(game.Bob, "Fencing Ace"); // 1/1 double strike
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(mice, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, mice)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Enter(game.Alice, "Memnite");
            game.Enter(game.Alice, "Memnite");
            return PriorityAction.Pass;
        });
        var survivedTheFirstHit = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            survivedTheFirstHit = mice.Zone == ZoneType.Battlefield && StaticBonusProof.Stats(mice) == (3, 3);
            game.Services.Effects.Register(ControlEffects.Gain(mice, game.Bob));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice, turn: 2);

        survivedTheFirstHit.Should().BeTrue("one damage on a 3/3");
        mice.Zone.Should().Be(ZoneType.Graveyard, "one damage on a 3/1 is lethal");
    }

    // A copy of the game made while the condition is true has it, and each game's count and turn reset are its own.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForkMadeWhileItHoldsKeepsItAndResetsAlone(bool resetTheFork)
    {
        using var game = new TestGame(new(), new(), new(), dave: new());
        var dave = game.Players[3];
        var wielder = (Permanent)game.Place(dave, PieWielder);
        game.Enter(dave, "Memnite");
        game.Enter(dave, "Memnite");
        ShouldRead(game.Game, wielder, true, 2, 3, "Double strike");
        using var scope = game.Game.EnterScope();

        var fork = Core.Simulation.GameStateCloner.Clone(game.Players);
        var other = fork.Players[0].Game!;
        var copy = (Permanent)fork.CardMap[wielder.InstanceId];
        ShouldRead(other, copy, true, 2, 3, "Double strike");
        var ended = resetTheFork ? other : game.Game;
        using (ended.EnterScope()) ended.Services.TurnState.Reset();

        ShouldRead(other, copy, !resetTheFork, 2, 3, "Double strike");
        ShouldRead(game.Game, wielder, resetTheFork, 2, 3, "Double strike");
    }

    // CR 734.1: a reversal takes back a granted keyword as well as the count, in both evaluators.
    [Fact]
    public void AReversalTakesTheGrantedKeywordBack()
    {
        using var game = new TestGame();
        var guide = (Permanent)game.Place(game.Alice, "Tuinvale Guide");
        game.Enter(game.Alice, "Memnite");
        using var scope = game.Game.EnterScope();
        var back = game.Services.TurnState.RememberForReversal();
        game.Enter(game.Alice, "Memnite");
        ShouldRead(game.Game, guide, true, 3, 3, "Lifelink");

        back();

        ShouldRead(game.Game, guide, false, 2, 3, "Lifelink");
    }
}
