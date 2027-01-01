using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 102.2, 109.5: either opponent wakes a sleeping enchantment, and its controller never does.</summary>
[Trait("NotAGuard", "plays the sleeping enchantments and the land-play watchers at three seats")]
public sealed class SleepingEnchantmentThreeSeatTests
{
    private const OpponentWordings Opponent = OpponentWordings.AnOpponent;

    // A new three-seat game for each seat that acts; the first seat controls the enchantment.
    private static async Task ForEachSeat(Func<TestGame, Player, bool, Task> act, int? lowLifeSeat = null)
    {
        for (var seat = 0; seat < 3; seat++)
        {
            var low = lowLifeSeat is null ? -1 : seat;
            TestSeat Seat(int index) => new(Life: index == low ? 8 : null);
            using var game = new TestGame(Seat(0), Seat(1), Seat(2));
            await act(game, game.Players[seat], seat != 0);
        }
    }

    private static async Task Cast(TestGame game, Player caster, string name, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, spell.ManaCost);
        (await game.CastAsync(caster, spell, targets)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task PlayLand(TestGame game, Player player, string name)
    {
        game.SetTurn(player);
        var land = game.Place(player, name, ZoneType.Hand);
        (await game.ActAsync(player, new PriorityAction.PlayLand(land))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static void Woke(Permanent source, bool woke) =>
        CurrentCharacteristics.Types(source).Should().Equal(woke ? CardType.Creature : CardType.Enchantment);

    [Theory]
    [ThreeSeatCase("Hidden Ancients", 1, Opponent, "Glorious Anthem")]
    [ThreeSeatCase("Hidden Gibbons", 1, Opponent, "Fog")]
    [ThreeSeatCase("Hidden Guerrillas", 1, Opponent, "Sol Ring")]
    [ThreeSeatCase("Hidden Spider", 1, Opponent, "Storm Crow")]
    [ThreeSeatCase("Opal Acrolith", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Opal Archangel", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Opal Caryatid", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Opal Champion", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Opal Gargoyle", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Opal Guardian", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Opal Titan", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Veil of Birds", 1, Opponent, "Fog")]
    [ThreeSeatCase("Veiled Apparition", 1, Opponent, "Fog")]
    [ThreeSeatCase("Veiled Sentry", 1, Opponent, "Grizzly Bears")]
    [ThreeSeatCase("Veiled Serpent", 1, Opponent, "Fog")]
    public Task EitherOpponentsSpellWakesIt(string name, string spell) => ForEachSeat(async (game, actor, opponent) =>
    {
        var source = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(actor);
        await Cast(game, actor, spell);
        Woke(source, opponent);
    });

    // CR 506.2, 802.2: the given rule asks the player in the proposed attack, not any opponent.
    [Theory]
    [ThreeSeatCase("Veiled Serpent", 1, OpponentWordings.DefendingPlayer)]
    public async Task TheSerpentAttacksOnlyTheOpponentWithAnIsland(string name)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Fog");
        game.SetTurn(game.Alice, turn: 2);
        var effects = game.Services.Effects;
        AttackRequest Request() => new(game.Alice,
            CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, effects), game.Players, effects,
            game.Services.AttackRestrictions);
        Request().DefendersFor(source).Should().BeEmpty();

        game.Place(game.Carol, "Island");

        Request().DefendersFor(source).Should().Equal(game.Carol);
        Request().Check(new CombatPlan([new(source, game.Carol)])).Should().BeNull();
        Request().Check(new CombatPlan([new(source, game.Bob)])).Should().NotBeNull();
    }

    [Theory]
    [ThreeSeatCase("Hidden Herd", 1, Opponent, "City of Traitors")]
    [ThreeSeatCase("Hidden Stag", 1, Opponent, "Forest")]
    public Task EitherOpponentsLandWakesIt(string name, string land) => ForEachSeat(async (game, actor, opponent) =>
    {
        var source = (Permanent)game.Place(game.Alice, name);
        await PlayLand(game, actor, land);
        Woke(source, opponent);
    });

    [Theory]
    [ThreeSeatCase("Dirtcowl Wurm", 1, Opponent)]
    public Task EitherOpponentsLandGrowsTheWurm(string name) => ForEachSeat(async (game, actor, opponent) =>
    {
        var source = (Permanent)game.Place(game.Alice, name);
        await PlayLand(game, actor, "Forest");
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(opponent ? 1 : 0);
    });

    [Theory]
    [ThreeSeatCase("Burgeoning", 1, Opponent)]
    public Task EitherOpponentsLandLetsYouPutOne(string name) => ForEachSeat(async (game, actor, opponent) =>
    {
        game.Place(game.Alice, name);
        var held = game.Place(game.Alice, "Island", ZoneType.Hand);
        if (opponent)
        {
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueFromHand(held);
        }

        await PlayLand(game, actor, "Forest");
        held.Zone.Should().Be(opponent ? ZoneType.Battlefield : ZoneType.Hand);
    });

    [Theory]
    [ThreeSeatCase("Hidden Predators", 1, Opponent)]
    public Task EitherOpponentsBigCreatureWakesIt(string name) => ForEachSeat(async (game, actor, opponent) =>
    {
        var source = (Permanent)game.Place(game.Alice, name);
        await game.EnterAsync(actor, "Craw Wurm");
        await game.ResolveAsync();
        Woke(source, opponent);
    });

    [Theory]
    [ThreeSeatCase("Lurking Jackals", 1, Opponent)]
    public Task EitherOpponentsLowLifeWakesIt(string name) => ForEachSeat(async (game, _, opponent) =>
    {
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        Woke(source, opponent);
    }, lowLifeSeat: 0);

    [Theory]
    [ThreeSeatCase("Lurking Skirge", 1, Opponent)]
    public Task ACreatureOfEitherOpponentDyingWakesIt(string name) => ForEachSeat(async (game, actor, opponent) =>
    {
        var source = (Permanent)game.Place(game.Alice, name);
        var dying = game.Place(actor, "Grizzly Bears");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, "Murder", dying);
        Woke(source, opponent);
    });
}
