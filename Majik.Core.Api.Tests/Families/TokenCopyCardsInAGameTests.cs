using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every line of the cards whose copy line a triggered row made whole (project 352984886), at two and four
/// seats. Necroduality's entry is played by <see cref="TokenCopyTriggerInAGameTests"/>.</summary>
public sealed class TokenCopyCardsInAGameTests
{
    private static TestGame Seats(int seats)
    {
        // Cards to draw: a turn run through would otherwise end the game on an empty library.
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 20)]);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }

    private static Permanent[] Tokens(Player seat) =>
        [.. seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken)];

    private static async Task Attack(TestGame game, Permanent attacker, Player defender)
    {
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, defender)]));
        await game.RunTurnAsync(game.Alice);
    }

    // CR 702.19 (trample), 510.2: the hit over a blocker makes a token of the attacker, with trample.
    [Theory]
    [InlineData("Giant Adephage", 2)]
    [InlineData("Giant Adephage", 4)]
    [InlineData("Spawnwrithe", 2)]
    [InlineData("Spawnwrithe", 4)]
    public async Task A_trampling_copier_copies_itself_on_a_hit_through_a_blocker(string name, int seats)
    {
        using var game = Seats(seats);
        var card = (Permanent)game.Place(game.Alice, name);
        var blocker = (Permanent)game.Place(game.Bob, "Birds of Paradise");
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, card)]));

        await Attack(game, card, game.Bob);

        Assert.True(game.Bob.LifeTotal < 20);
        var token = Assert.Single(Tokens(game.Alice));
        Assert.Equal(name, token.Name);
        Assert.Contains(token.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>(), keyword => keyword.Keyword == "Trample");
    }

    // "This creature can't block" holds for the original and the copy; the upkeep copies it (CR 509.1b, 707.2).
    [ExpectsContainedFault] // the engine's refusal of the Tribbles block
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Troubling_Tribbles_copy_themselves_and_cannot_block(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Troubling Tribbles");
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        var token = Assert.Single(Tokens(game.Alice));
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(3, Tokens(game.Alice).Length);

        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(token, attacker)]));
        await game.RunTurnAsync(game.Bob);

        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, token.Zone);
    }

    // CR 601.2c, 115.1, 704.5j: "another target nonland permanent you control": not itself, not another player's; a copy
    // of a legend leaves one.
    [Theory]
    [InlineData(2, "Grizzly Bears", 1)]
    [InlineData(4, "Grizzly Bears", 1)]
    [InlineData(4, "Isamaru, Hound of Konda", 0)]
    public async Task Extravagant_Replication_copies_another_permanent_of_yours(int seats, string name, int tokens)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Extravagant Replication");
        game.Place(game.Bob, "Grizzly Bears");
        var mine = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([mine]);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(1 + tokens, game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == name));
        Assert.Empty(Tokens(game.Bob));
    }

    [Fact]
    public async Task Extravagant_Replication_alone_makes_nothing()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Extravagant Replication");
        game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.All(game.Players, seat => Assert.Empty(Tokens(seat)));
    }
}
