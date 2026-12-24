using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Tokens that are copies, made by triggered abilities (CR 603.3d, 608.2h, 707.2, 707.9).</summary>
public sealed class TokenCopyTriggerInAGameTests
{
    private static TestGame Seats(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Permanent[] Tokens(Player seat) =>
        [.. seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken)];

    // CR 608.2h: the Zombie is gone as the ability resolves; the token is made from how it last was.
    [Theory]
    [InlineData(2, ZoneType.Graveyard)]
    [InlineData(4, ZoneType.Graveyard)]
    [InlineData(2, ZoneType.Exile)]
    [InlineData(2, ZoneType.Hand)]
    public async Task Necroduality_copies_a_zombie_that_left_in_response(int seats, ZoneType to)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Necroduality");
        var zombie = (Permanent)game.Enter(game.Alice, "Walking Corpse");
        zombie.Counters.Add(CounterType.PlusOnePlusOne, 2);

        game.Leave(zombie, to);
        await game.ResolveAsync();

        var token = Assert.Single(Tokens(game.Alice));
        Assert.Equal("Walking Corpse", token.Name);
        Assert.Equal(0, token.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 608.2h, 707.2: the Zombie had become a copy of another creature when it left. Its card in the graveyard is a Walking
    // Corpse again, so only the last known values give the right token.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task The_entrant_is_copied_as_it_last_was_and_not_as_its_card_is(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Necroduality");
        var zombie = (Permanent)game.Enter(game.Alice, "Walking Corpse");
        BecomeABear(game, zombie);

        game.Leave(zombie, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal("Grizzly Bears", Assert.Single(Tokens(game.Alice)).Name);
    }

    // CR 400.7: the first entry means the object that left, a Bear by then; the second means the new Walking Corpse.
    [Fact]
    public async Task Each_entry_copies_its_own_object_of_one_card()
    {
        using var game = Seats(2);
        game.Place(game.Alice, "Necroduality");
        var zombie = (Permanent)game.Enter(game.Alice, "Walking Corpse");
        BecomeABear(game, zombie);

        game.Leave(zombie, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(zombie, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(["Grizzly Bears", "Walking Corpse"], Tokens(game.Alice).Select(token => token.Name).Order());
    }

    // CR 608.2h, 707.2: the same for the source of the ability, gone or still there.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    public async Task A_source_that_became_something_else_is_copied_as_that(int seats, bool leaves)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, "Troubling Tribbles");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            BecomeABear(game, source);
            if (leaves) game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal("Grizzly Bears", Assert.Single(Tokens(game.Alice)).Name);
    }

    // CR 109.5, 111.2: the copy goes to the player who controls the stolen source, without its counters.
    [Fact]
    public async Task A_stolen_source_is_copied_for_its_controller()
    {
        using var game = Seats(4);
        var source = (Permanent)game.Place(game.Alice, "Troubling Tribbles");
        source.ChangeController(game.Bob);
        source.Counters.Add(CounterType.PlusOnePlusOne, 3);
        game.SetTurn(game.Bob);

        await game.BeginStepAsync(StepStateType.Upkeep);

        var token = Assert.Single(Tokens(game.Bob));
        Assert.Same(game.Bob, token.Owner);
        Assert.Equal(0, token.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(Tokens(game.Alice));
    }

    private static void BecomeABear(TestGame game, Permanent permanent) => Majik.Core.Effects.CopyEffects.RegisterCopy(
        permanent.ActiveEffects!, permanent, (Permanent)game.Place(game.Bob, "Grizzly Bears"));

    // CR 400.7: the card came back as a new object; the ability still means the one that entered, and the return is one
    // more entry, so each of the two entries gives one token and no more.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Necroduality_with_a_zombie_that_left_and_returned_makes_one_token_for_each_entry(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Necroduality");
        var zombie = (Permanent)game.Enter(game.Alice, "Walking Corpse");

        game.Leave(zombie, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(zombie, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(2, Tokens(game.Alice).Length);
    }

    // CR 111.1: two of the enchantment make two tokens for one Zombie, and the tokens trigger neither.
    [Fact]
    public async Task Two_Necrodualities_make_two_tokens_and_end()
    {
        using var game = Seats(2);
        game.Place(game.Alice, "Necroduality");
        game.Place(game.Alice, "Necroduality");

        game.Enter(game.Alice, "Walking Corpse");
        await game.ResolveAsync();

        Assert.Equal(2, Tokens(game.Alice).Length);
    }

    // Miirym's trigger line on a source of its own (the card waits for its ward line): CR 707.9b, 704.5j, the token of a
    // legendary Dragon is not legendary, so both stay; CR 109.5, another player's Dragon is not one "you control".
    private static Permanent Watcher(TestGame game)
    {
        var card = CardDefinition.Creature("Fixture Sentinel", "", 2, 8).WithAbility(TriggerProductGame.Frame(
            "Whenever another nontoken Dragon you control enters",
            "create a token that's a copy of it, except the token isn't legendary"));
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(card.Build(), game.Alice));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task A_copy_of_a_legendary_dragon_is_no_legend(int seats)
    {
        using var game = Seats(seats);
        Watcher(game);

        game.Enter(game.Alice, "Skithiryx, the Blight Dragon");
        await game.ResolveAsync();

        var token = Assert.Single(Tokens(game.Alice));
        Assert.Equal("Skithiryx, the Blight Dragon", token.Name);
        Assert.DoesNotContain(Majik.Core.Cards.Types.CardSupertype.Legendary, token.Supertypes);
        Assert.Equal(2, game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == "Skithiryx, the Blight Dragon"));
    }

    [Fact]
    public async Task An_opponents_dragon_is_not_copied()
    {
        using var game = Seats(4);
        Watcher(game);

        game.Enter(game.Bob, "Skithiryx, the Blight Dragon");
        await game.ResolveAsync();

        Assert.All(game.Players, seat => Assert.Empty(Tokens(seat)));
    }

    // CR 608.2h, 111.12: the source left before the ability resolved; the copy is of it as it last was.
    [Theory]
    [InlineData(2, ZoneType.Graveyard)]
    [InlineData(4, ZoneType.Exile)]
    [InlineData(4, ZoneType.Hand)]
    public async Task A_copy_of_itself_is_made_after_the_source_left(int seats, ZoneType to)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, "Troubling Tribbles");
        game.SetTurn(game.Alice);
        var looked = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            looked = true;
            game.Leave(source, to);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(looked);
        Assert.Equal("Troubling Tribbles", Assert.Single(Tokens(game.Alice)).Name);
    }

    // CR 800.4a, 800.4b: the controller left the game before the ability resolved.
    [Fact]
    public async Task A_player_who_left_the_game_gets_no_token()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Necroduality");
        game.Enter(game.Alice, "Walking Corpse");

        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();

        Assert.All(game.Players, seat => Assert.Empty(Tokens(seat)));
    }

    // CR 111.4, 707.2: bots at both seats with every card this shape completes. The turns end, nothing faults, and each
    // entry is copied once by each Necroduality: no token is an event of the ability again (CR 104.4b).
    [Fact]
    public async Task Bots_play_with_the_copiers_and_do_not_loop()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 30)]);
        using var game = new TestGame(seat, seat);
        foreach (var name in new[] { "Necroduality", "Necroduality", "Extravagant Replication", "Giant Adephage",
            "Spawnwrithe", "Troubling Tribbles", "Swamp", "Swamp", "Swamp" })
            game.Place(game.Alice, name);
        game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);
        foreach (var player in game.Players)
            game.SetAgent(player, BotSeat.Create(player, "Default", seed: 352));
        game.SetTurn(game.Alice);

        await game.RunTurnAsync(game.Alice);
        // The bot's Zombie entered once and each Necroduality, a copy of one among them, copied it once.
        var copiers = game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == "Necroduality");
        Assert.Equal(copiers, Tokens(game.Alice).Count(token => token.Name == "Walking Corpse"));

        await game.RunTurnAsync(game.Bob);
        await game.RunTurnAsync(game.Alice);

        var made = Tokens(game.Alice);
        Assert.Contains(made, token => token.Name == "Troubling Tribbles");
        Assert.InRange(made.Length, 1, 60);
    }

    // The client's bot with copiers beside creatures that exile and return or bounce a permanent as they enter: every turn
    // ends without the safety net, and the table grows only by the copies the turns allow (CR 104.4b).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Bots_end_their_turns_with_copiers_and_blinkers(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 30)]);
        using var game = seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
        var trips = 0;
        game.Services.EventBus.Subscribe<Majik.Core.Game.LoopSafetyNetTrippedEvent>(_ => trips++);
        foreach (var name in new[] { "Necroduality", "Extravagant Replication", "Felidar Guardian", "Swamp", "Swamp", "Plains",
            "Plains", "Island", "Island" })
            game.Place(game.Alice, name);
        foreach (var name in new[] { "Flock Impostor", "Restoration Angel", "Flickerwisp", "Walking Corpse" })
            game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", seed: 101));

        for (var round = 0; round < 3; round++)
            foreach (var player in game.Players.Where(player => !player.HasLost).ToArray())
            {
                if (game.Players.Count(other => !other.HasLost) < 2) break;
                game.SetTurn(player);
                await game.RunTurnAsync(player, 2 + round);
            }

        Assert.Equal(0, trips);
        Assert.InRange(Tokens(game.Alice).Length, 1, 40);
    }

    // The wordings the product does not read: a tapped copy and a copy that gains an ability (slice 4).
    [Theory]
    [InlineData("create a tapped token that's a copy of target token you control")]
    [InlineData("create a token that's a copy of target token you control. It gains haste")]
    public void Wordings_outside_the_shape_are_not_read(string words) =>
        Assert.Null(TriggerProductGame.TryFrame("Whenever this creature attacks", words));
}
