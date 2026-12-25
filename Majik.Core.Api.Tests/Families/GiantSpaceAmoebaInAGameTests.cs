using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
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

/// <summary>Giant Space Amoeba's attack ability on the printed card (project 352984886): whose creatures are offered
/// (CR 508.5, 802.2a), what an illegal target stops (CR 608.2b) and what the token copies (CR 707.2).</summary>
public sealed class GiantSpaceAmoebaInAGameTests
{
    private const string Amoeba = "Giant Space Amoeba";

    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ["Island", "Island", "Island", "Island"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static Permanent Ready(TestGame game, Player player)
    {
        var amoeba = (Permanent)game.Place(player, Amoeba);
        amoeba.ClearSummoningSickness();
        return amoeba;
    }

    private static Creature Victim(TestGame game, Player player) => game.Place(player, new Creature("Victim", "", 5, 5));

    private static Permanent[] Tokens(TestGame game) =>
        [.. game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>()).Where(card => card.IsToken)];

    private static void TakeTheFirst(TestGame game, Player player) =>
        game.Script(player).OtherTargets = request => [request.LegalCandidates[0]];

    [Fact]
    public async Task Each_attacker_offers_its_own_defenders_creatures_at_four_seats()
    {
        using var game = Seats(4);
        var (first, second) = (Ready(game, game.Alice), Ready(game, game.Alice));
        var victims = game.Players.Select(seat => Victim(game, seat)).ToArray();
        TakeTheFirst(game, game.Alice);

        await Attack(game, game.Alice, (first, game.Carol), (second, game.Players[3]));

        Assert.Equal([5, 5, 2, 2], victims.Select(victim => victim.GetEffectivePower()));
        Assert.All(game.Script(game.Alice).TargetRequestsSeen, request => Assert.Single(request.LegalCandidates));
        var tokens = Tokens(game);
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal((Amoeba, game.Alice, false), (token.Name, token.Controller, token.IsTapped));
            Assert.True(CombatAbilities.HasFlying(token));
            Assert.False(CombatStatus.IsAttacking(token));
        });
    }

    // CR 508.5: a battle's protector is the defending player, not its controller.
    [Fact]
    public async Task The_protector_of_an_attacked_battle_is_the_defending_player()
    {
        using var game = Seats(4);
        var amoeba = Ready(game, game.Alice);
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        var battle = (Permanent)await game.EnterAsync(game.Bob, "Invasion of Gobakhan");
        var (bobs, carols) = (Victim(game, game.Bob), Victim(game, game.Carol));
        TakeTheFirst(game, game.Alice);

        await Attack(game, game.Alice, (amoeba, battle));

        Assert.Equal((5, 2), (bobs.GetEffectivePower(), carols.GetEffectivePower()));
        Assert.Single(Tokens(game));
    }

    // CR 508.5, 113.7a, 608.2h: the attacker out of combat or off the battlefield, before or after the target is chosen.
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task The_defending_player_stays_once_the_attacker_is_gone(int seats, bool leaves, bool afterTheTarget)
    {
        using var game = Seats(seats);
        var amoeba = Ready(game, game.Alice);
        var defender = game.Players[^1];
        foreach (var other in game.Players.Where(seat => seat != defender)) Victim(game, other);
        var victim = Victim(game, defender);
        TakeTheFirst(game, game.Alice);
        await Declare(game, game.Alice, (amoeba, defender));
        if (afterTheTarget) await Announce(game, game.Alice);

        if (leaves) game.Leave(amoeba, ZoneType.Graveyard);
        else using (game.Game.EnterScope()) LiveAttack.End(game.Alice);
        if (!afterTheTarget) await Announce(game, game.Alice);
        await game.ResolveAsync();

        Assert.Equal([victim], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Equal(2, victim.GetEffectivePower());
        Assert.Equal(Amoeba, Assert.Single(Tokens(game)).Name);
    }

    // CR 608.2b: the only target illegal, no instruction is followed: no change and no token.
    [Theory]
    [InlineData("control")]
    [InlineData("not a creature")]
    [InlineData("hexproof")]
    [InlineData("left and returned")]
    [InlineData("concedes")]
    public async Task An_illegal_target_stops_the_token_too(string change)
    {
        using var game = Seats(4);
        var amoeba = Ready(game, game.Alice);
        var victim = Victim(game, game.Bob);
        TakeTheFirst(game, game.Alice);
        await Declare(game, game.Alice, (amoeba, game.Bob));
        await Announce(game, game.Alice);

        using var scope = game.Game.EnterScope();
        switch (change)
        {
            case "control": game.Services.Effects.Register(ControlEffects.Gain(victim, game.Carol)); break;
            case "not a creature": game.Services.Effects.Register(TypeEffects.NotACreature(victim)); break;
            case "hexproof": game.Services.Effects.Register(AbilityEffects.Grant(victim, "Hexproof")); break;
            case "concedes": _ = game.Game.ConcedeWhenNextChecked(game.Bob); break;
            default:
                game.Leave(victim, ZoneType.Exile);
                game.Services.Zones.MoveCard(victim, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
                break;
        }
        await game.ResolveAsync();

        Assert.Empty(Tokens(game));
        Assert.Empty(game.Services.Stack.GetAll());
        if (change != "concedes") Assert.Equal(5, victim.GetEffectivePower());
    }

    // CR 707.2: counters and other effects are not copied; the source's own size is.
    [Fact]
    public async Task The_token_has_the_copiable_values_only()
    {
        using var game = Seats(2);
        var amoeba = Ready(game, game.Alice);
        amoeba.Counters.Add(CounterType.PlusOnePlusOne, 2);
        game.Services.Effects.Register(AbilityEffects.Grant(amoeba, "Trample"));
        Victim(game, game.Bob);
        TakeTheFirst(game, game.Alice);

        await Attack(game, game.Alice, (amoeba, game.Bob));

        var token = Assert.IsAssignableFrom<Creature>(Assert.Single(Tokens(game)));
        Assert.Equal((3, 3), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.False(CombatAbilities.HasTrample(token));
        Assert.True(CombatAbilities.HasFlying(token));
    }

    // CR 109.5: a taken Amoeba asks and serves the player who attacks with it.
    [Fact]
    public async Task A_taken_Amoeba_serves_its_new_controller()
    {
        using var game = Seats(4);
        var amoeba = Ready(game, game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(amoeba, game.Bob));
        amoeba.ClearSummoningSickness();
        var victim = Victim(game, game.Carol);
        TakeTheFirst(game, game.Bob);

        await Attack(game, game.Bob, (amoeba, game.Carol));

        Assert.Equal(2, victim.GetEffectivePower());
        Assert.Same(game.Bob, Assert.Single(Tokens(game)).Controller);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task A_fork_with_the_ability_on_the_stack_resolves_by_itself(int seats)
    {
        using var game = Seats(seats);
        var amoeba = Ready(game, game.Alice);
        var victim = Victim(game, game.Players[^1]);
        TakeTheFirst(game, game.Alice);
        await Declare(game, game.Alice, (amoeba, game.Players[^1]));
        await Announce(game, game.Alice);

        var sandbox = SandboxGame.From(game.Game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Game.Services.Stack, game.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(sandbox.State.IsComplete);
        using (sandbox.UncheckedDriver.Open()) await sandbox.UncheckedDriver.PriorityRoundAsync();

        Assert.Equal(2, ((Permanent)sandbox.Game.TryGet(victim.Ref)!).GetEffectivePower());
        Assert.Equal(1, sandbox.Game.Players[0].Zones.Battlefield.GetCards().OfType<Permanent>().Count(card => card.IsToken));
        Assert.Equal(5, victim.GetEffectivePower());
        Assert.Empty(Tokens(game));
    }
}
