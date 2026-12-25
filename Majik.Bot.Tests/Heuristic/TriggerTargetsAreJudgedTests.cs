using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// #6388 — a triggered ability's target is chosen by what its instructions do to the
/// recipient (CR 603.3d), the same judgement a spell's is.
/// </summary>
public sealed class TriggerTargetsAreJudgedTests
{
    private static TestGame Table(bool threeSeats = false)
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        var game = new TestGame(new(Deck: library), new(Deck: library, Life: 200),
            threeSeats ? new(Deck: library, Life: 200) : null);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
        return game;
    }

    private static Creature Wurm(TestGame game, Player seat) => (Creature)game.Place(seat, "Craw Wurm");

    [Fact]
    public async Task APumpEntersTriggerPumpsAFriendlyCreature()
    {
        using var game = Table();
        var ours = Wurm(game, game.Alice);
        var theirs = Wurm(game, game.Bob);

        var forcemage = (Creature)await game.EnterAsync(game.Alice, "Yeva's Forcemage");
        await game.ResolveAsync();

        theirs.Power.Should().Be(6);
        (ours.Power == 8 || forcemage.Power == 4).Should().BeTrue();
    }

    [Theory]
    [InlineData("Aegis Angel", "Indestructible")]
    [InlineData("Spiderwig Boggart", "Fear")]
    public async Task AKeywordEntersTriggerGoesToAFriendlyCreature(string name, string keyword)
    {
        using var game = Table(threeSeats: true);
        var ours = Wurm(game, game.Alice);
        var theirs = Wurm(game, game.Bob);
        var third = Wurm(game, game.Carol);

        var source = (Creature)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Has(theirs, keyword).Should().BeFalse();
        Has(third, keyword).Should().BeFalse();
        (Has(ours, keyword) || Has(source, keyword)).Should().BeTrue();
    }

    [Fact]
    public async Task ACounterEntersTriggerGoesToAFriendlyCreature()
    {
        using var game = Table();
        var ours = Wurm(game, game.Alice);
        var theirs = Wurm(game, game.Bob);

        var agent = (Creature)await game.EnterAsync(game.Alice, "Backup Agent");
        await game.ResolveAsync();

        theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        (ours.Counters.Count(CounterType.PlusOnePlusOne)
            + agent.Counters.Count(CounterType.PlusOnePlusOne)).Should().Be(1);
    }

    // CR 603.3a — the trigger is Alice's though Bob owns the source, and "friendly" follows Alice.
    [Fact]
    public async Task ATriggerOfACardSomeoneElseOwnsHelpsItsControllersSide()
    {
        using var game = Table(threeSeats: true);
        var ours = Wurm(game, game.Alice);
        var owners = Wurm(game, game.Bob);
        var third = Wurm(game, game.Carol);

        await game.EnterAsync(game.Alice, (Card)game.Game.CreateCard(game.Bob, "Aegis Angel"));
        await game.ResolveAsync();

        Has(ours, "Indestructible").Should().BeTrue();
        Has(owners, "Indestructible").Should().BeFalse();
        Has(third, "Indestructible").Should().BeFalse();
    }

    [Fact]
    public async Task ARequiredBoostWithOnlyOpponentsIsStillGiven()
    {
        using var game = Table(threeSeats: true);
        var theirs = Wurm(game, game.Bob);
        var third = Wurm(game, game.Carol);

        await game.EnterAsync(game.Alice, "Aegis Angel");
        await game.ResolveAsync();

        (Has(theirs, "Indestructible") || Has(third, "Indestructible")).Should().BeTrue();
    }

    [Fact]
    public async Task AnOptionalBoostWithOnlyOpponentsIsDeclined()
    {
        using var game = Table(threeSeats: true);
        var theirs = Wurm(game, game.Bob);
        var third = Wurm(game, game.Carol);

        // "Up to two other target creatures": the Quartermaster is not one.
        await game.EnterAsync(game.Alice, "Angelic Quartermaster");
        await game.ResolveAsync();

        theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        third.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Fact]
    public async Task ATwoKeywordTriggerGoesToAFriendlyCreature()
    {
        using var game = Table();
        var theirs = Wurm(game, game.Bob);
        var squad = (Creature)game.Place(game.Alice, "Wild Pack Squad");
        var gained = false;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>(
            _ => gained |= Has(squad, "Vigilance"));

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        gained.Should().BeTrue();
        Has(theirs, "Vigilance").Should().BeFalse();
    }

    [Fact]
    public async Task AHarmfulDiesTriggerShrinksAnOpposingCreature()
    {
        using var game = Table(threeSeats: true);
        var ours = Wurm(game, game.Alice);
        var theirs = Wurm(game, game.Bob);
        // Bob's card under Alice's control (CR 603.3a).
        var goblin = game.Place(game.Bob, "Festering Goblin");
        goblin.ChangeController(game.Alice);

        game.Leave(goblin, ZoneType.Graveyard);
        await game.ResolveAsync();

        ours.Power.Should().Be(6);
        theirs.Power.Should().Be(5);
    }

    [Fact]
    public async Task AnOptionalShrinkIsAimedAtAnOpposingCreature()
    {
        using var game = Table();
        var theirs = Wurm(game, game.Bob);
        var force = (Creature)game.Place(game.Alice, "Ant-Man's Air Force");
        var smallest = theirs.Power;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>(
            _ => smallest = Math.Min(smallest, theirs.Power));

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        smallest.Should().Be(5);
        force.Power.Should().Be(2);
    }

    [Fact]
    public async Task AMinusCounterDiesTriggerShrinksAnOpposingCreature()
    {
        using var game = Table();
        var ours = Wurm(game, game.Alice);
        var theirs = Wurm(game, game.Bob);

        game.Leave(game.Place(game.Alice, "Bile-Vial Boggart"), ZoneType.Graveyard);
        await game.ResolveAsync();

        ours.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        theirs.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
    }

    // "Another target creature you control gains melee" and "another target attacking creature
    // gets a double strike counter": read as good, like any other keyword worth having.
    [Theory]
    [InlineData("Fang of the Pack")]
    [InlineData("Avenging Huntbonder")]
    public void AKeywordGrantOrCounterIsBeneficial(string name)
    {
        using var game = Table();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var request = card.Abilities.OfType<Majik.Core.Abilities.TriggeredAbility>()
            .SelectMany(a => a.TargetRequests).Single();

        Majik.Core.Players.Agents.TargetEffect.OfRequest(game.Context(game.Alice), game.Alice, request)
            .Polarity.Should().Be(Majik.Core.Players.Agents.TargetPolarity.Beneficial);
    }

    [Fact]
    public async Task AnOptionalShrinkWithOnlyFriendsIsDeclined()
    {
        using var game = Table();
        var ours = Wurm(game, game.Alice);
        var force = (Creature)game.Place(game.Alice, "Ant-Man's Air Force");
        var smallest = (ours.Power, force.Power);
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>(
            _ => smallest = (Math.Min(smallest.Item1, ours.Power), Math.Min(smallest.Item2, force.Power)));

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        smallest.Should().Be((6, 2));
    }

    private static bool Has(Creature creature, string keyword) =>
        Majik.Core.Combat.CombatAbilities.HasKeyword(creature, keyword);
}
