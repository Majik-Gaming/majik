using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.DefendingPlayerDamageInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"X. If [condition], Y instead." on its printed cards (project 352984886): who is counted and when
/// (CR 608.2c, 608.2h, 109.5), and what a copy of the source takes (CR 707.2).</summary>
public sealed class InsteadIfCardsInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static void Put(TestGame game, Player you, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(you, name);
    }

    private static Permanent[] Tokens(Player seat) =>
        [.. seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken)];

    // CR 109.5: only your own lands count, and only your own land triggers it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Other_players_lands_neither_trigger_it_nor_count(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Scute Swarm");
        Put(game, game.Alice, "Forest", 3);
        foreach (var other in game.Players.Skip(1)) Put(game, other, "Forest", 7);

        game.Enter(game.Players[^1], "Forest");
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal("Insect Token", Assert.Single(Tokens(game.Alice)).Name);
    }

    // CR 707.2: a grown, enchanted-looking Swarm is copied without what it was given; the same after it died.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_grown_Swarm_is_copied_as_printed(bool dies)
    {
        using var game = Seats(2);
        var swarm = (Permanent)game.Place(game.Alice, "Scute Swarm");
        Put(game, game.Alice, "Forest", 5);
        swarm.Counters.Add(CounterType.PlusOnePlusOne, 3);
        game.Services.Effects.Register(AbilityEffects.Grant(swarm, "Trample"));

        game.Enter(game.Alice, "Forest");
        if (dies) game.Leave(swarm, ZoneType.Graveyard);
        await game.ResolveAsync();

        var copy = Assert.IsAssignableFrom<Creature>(Assert.Single(Tokens(game.Alice)));
        Assert.Equal(("Scute Swarm", 1, 1), (copy.Name, copy.GetEffectivePower(), copy.GetEffectiveToughness()));
        Assert.False(CombatAbilities.HasTrample(copy));
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal(dies ? 2 : 3, Tokens(game.Alice).Length);
    }

    // CR 603.3a, 608.2h: the ability's controller counts and gets the token, though the Swarm has been taken since.
    [Fact]
    public async Task The_controller_of_the_ability_counts_after_the_Swarm_is_taken()
    {
        using var game = Seats(4);
        var swarm = (Permanent)game.Place(game.Alice, "Scute Swarm");
        Put(game, game.Alice, "Forest", 5);
        game.Enter(game.Alice, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(swarm, game.Bob));
        await game.ResolveAsync();
        Assert.Equal("Scute Swarm", Assert.Single(Tokens(game.Alice)).Name);
        Assert.Empty(Tokens(game.Bob));

        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        Assert.Equal("Insect Token", Assert.Single(Tokens(game.Bob)).Name);
        Assert.Single(Tokens(game.Alice));
    }

    [Theory]
    [InlineData(2, 4, "Insect Token")]
    [InlineData(4, 5, "Scute Swarm")]
    public async Task A_fork_with_the_ability_on_the_stack_counts_its_own_lands(int seats, int lands, string made)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Scute Swarm");
        Put(game, game.Alice, "Forest", lands);
        game.Enter(game.Alice, "Forest");
        await Announce(game, game.Alice);
        Assert.Single(game.Services.Stack.GetAll());

        var sandbox = SandboxGame.From(game.Game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Game.Services.Stack, game.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(sandbox.State.IsComplete);
        using (sandbox.UncheckedDriver.Open()) await sandbox.UncheckedDriver.PriorityRoundAsync();

        Assert.Equal(made, Assert.Single(Tokens(sandbox.Game.Players[0])).Name);
        Assert.Empty(Tokens(game.Alice));
    }

    // CR 608.2h, 109.5: creatures are counted as it resolves, yours only.
    [Theory]
    [InlineData(2, 3, 0, 4)]
    [InlineData(4, 3, 0, 4)]
    [InlineData(2, 3, 1, 3)]
    [InlineData(4, 3, 1, 3)]
    [InlineData(4, 2, 0, 3)]
    [InlineData(4, 2, -1, 4)]
    public async Task Slimy_Piper_counts_your_creatures_as_it_resolves(int seats, int others, int lost, int power)
    {
        using var game = Seats(seats);
        var piper = (Creature)game.Place(game.Alice, "Slimy Piper");
        piper.ClearSummoningSickness();
        Put(game, game.Alice, "Grizzly Bears", others);
        foreach (var other in game.Players.Skip(1)) Put(game, other, "Grizzly Bears", 5);
        await Declare(game, game.Alice, (piper, game.Players[^1]));
        await Announce(game, game.Alice);

        if (lost < 0) game.Place(game.Alice, "Grizzly Bears");
        for (var i = 0; i < lost; i++)
            game.Leave(game.Alice.Zones.Battlefield.GetCards().First(card => card.Name == "Grizzly Bears"), ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal((power, power - 1), (piper.GetEffectivePower(), piper.GetEffectiveToughness()));
        Assert.Equal(power == 4, CombatAbilities.HasIndestructible(piper));
    }

    // CR 400.7, 608.2h: "it" has left: nothing changes, and nothing faults.
    [Fact]
    public async Task A_departed_Piper_changes_nothing()
    {
        using var game = Seats(2);
        var piper = (Creature)game.Place(game.Alice, "Slimy Piper");
        piper.ClearSummoningSickness();
        await Declare(game, game.Alice, (piper, game.Bob));
        await Announce(game, game.Alice);
        game.Leave(piper, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(piper, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        Assert.Equal((2, 1), (piper.GetEffectivePower(), piper.GetEffectiveToughness()));
    }

    // The client's bot at every seat with the six cards of the slice: every turn ends without the safety net.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Bots_play_the_slices_cards_and_end_their_turns(int seats)
    {
        var seat = new TestSeat(Life: 60, Deck: [.. Enumerable.Repeat("Forest", 30)]);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        var trips = 0;
        game.Services.EventBus.Subscribe<Majik.Core.Game.LoopSafetyNetTrippedEvent>(_ => trips++);
        foreach (var player in game.Players)
        {
            foreach (var name in new[] { "Slimy Piper", "Giant Space Amoeba", "Aquus Steed", "Saltfield Recluse", "Wilderness Hypnotist",
                "Scute Swarm", "Forest", "Forest", "Island", "Island" })
                ((Permanent)game.Place(player, name)).ClearSummoningSickness();
            game.SetAgent(player, Majik.Bot.BotSeat.Create(player, "Default", seed: 7066));
        }

        for (var round = 0; round < 3; round++)
            foreach (var player in game.Players.ToArray())
            {
                if (player.HasLost || game.Players.Count(other => !other.HasLost) < 2) continue;
                game.SetTurn(player);
                await game.RunTurnAsync(player, 2 + round);
            }

        Assert.Equal(0, trips);
        var tokens = game.Players.SelectMany(Tokens).ToArray();
        Assert.Contains(tokens, token => token.Name == "Insect Token");
        Assert.Contains(tokens, token => token.Name == "Giant Space Amoeba");
    }

    // CR 104.4b, 121.2: a draw inside "instead" would be the ability's own next event, so the pair is not read as proved.
    [Theory]
    [InlineData("you gain 1 life. If you control two or more lands, draw a card instead")]
    [InlineData("draw a card. If you control two or more lands, you gain 3 life instead")]
    public void An_instead_that_draws_is_refused_on_a_draw(string words)
    {
        Assert.NotNull(TriggerProductGame.TryFrame("Whenever this creature attacks", words));
        Assert.False(TriggerProductGame.TryFrame("Whenever you draw a card", words) is { } frame
            && Majik.Core.CardText.Families.TriggerProduct.EventOf(frame.When) is { } on
            && Majik.Core.CardText.Families.TriggerProduct.InstructionOf(frame.Effect) is { } then
            && Majik.Core.CardText.Families.TriggerProduct.Allows(on, frame.When, then, frame.Effect));
    }
}
