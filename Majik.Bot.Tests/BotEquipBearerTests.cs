using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

public sealed class BotEquipBearerTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, "Umezawa's Jitte")]
    [InlineData(true, "Umezawa's Jitte")]
    [InlineData(false, "Shadowspear")]
    [InlineData(true, "Shadowspear")]
    [InlineData(false, "Cori-Steel Cutter")]
    [InlineData(true, "Cori-Steel Cutter")]
    public async Task ACreatureThatAttackedKeepsItsEquipmentAcrossSixTurns(bool desktop, string name)
    {
        using var game = Table(desktop);
        var attacker = Put(game, "Hill Giant");
        var home = Put(game, "Grizzly Bears");
        var equipment = Put(game, name);
        equipment.AttachTo(attacker);
        attacker.ClearSummoningSickness();
        home.ClearSummoningSickness();
        var paid = game.Record<AbilityActivatedEvent>();
        var bearers = new List<Permanent?>();

        for (var turn = 2; turn <= 12; turn += 2)
        {
            game.SetTurn(game.Alice, turn: turn);
            if (attacker.IsTapped) attacker.Untap();
            game.Alice.EmptyManaPool();
            game.AddMana(game.Alice, "{6}{R}{R}");
            await game.ResolveAsync();
            bearers.Add(equipment.AttachedTo);

            game.SetTurn(game.Alice, StepStateType.DeclareAttackers, turn);
            using (game.Game.EnterScope())
            {
                var combat = LiveAttack.Declare(game.Alice, game.Bob, attacker);
                attacker.Tap();
                LiveAttack.Announce(combat);
                LiveAttack.End(game.Alice);
            }
            Assert.False(home.IsTapped);
            game.SetTurn(game.Alice, StepStateType.PostCombatMain, turn);
            await game.ResolveAsync();
            bearers.Add(equipment.AttachedTo);
        }

        var equips = paid.Count(e => IsEquipOf(e, equipment));
        output.WriteLine($"{name} desktop={desktop}: {equips} paid equips in six turns");
        Assert.Equal(0, equips);
        Assert.All(bearers, bearer => Assert.Same(attacker, bearer));
    }

    [Theory]
    [InlineData("token")]
    [InlineData("vehicle")]
    [InlineData("land")]
    [InlineData("defined")]
    [InlineData("copy")]
    [InlineData("set")]
    [InlineData("counters")]
    public async Task ACreatureWithLiveSizeKeepsTheEquipment(string shape)
    {
        using var game = Table(desktop: true);
        var smaller = Put(game, "Hill Giant");
        var bearer = SizedBearer(game, shape);
        Assert.True(bearer.GetEffectivePower() + bearer.GetEffectiveToughness()
            > smaller.GetEffectivePower() + smaller.GetEffectiveToughness());
        var equipment = Put(game, "Cori-Steel Cutter");
        equipment.AttachTo(bearer);
        var paid = game.Record<AbilityActivatedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{6}{R}{R}");
        await game.ResolveAsync();

        Assert.Same(bearer, equipment.AttachedTo);
        Assert.DoesNotContain(paid, e => ReferenceEquals(e.Ability.Source, equipment));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ACombativeBearerWinsOverTheLargerDefenderOrLockedCreature(bool desktop, bool locked)
    {
        using var game = Table(desktop);
        var fighter = Put(game, "Hill Giant");
        var large = Put(game, locked ? "Craw Wurm" : "Wall of Stone");
        if (locked) Put(game, "Pacifism").AttachTo(large);
        var equipment = Put(game, "Cori-Steel Cutter");
        equipment.AttachTo(large);
        var paid = game.Record<AbilityActivatedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{6}{R}{R}");
        await game.ResolveAsync();

        Assert.Same(fighter, equipment.AttachedTo);
        Assert.Single(paid, e => IsEquipOf(e, equipment));
    }

    private static bool IsEquipOf(AbilityActivatedEvent entry, Permanent equipment) =>
        ReferenceEquals(entry.Ability.Source, equipment) && entry.Ability is ActivatedAbility ability
        && ability.AsPrinted() is EquipActivatedAbility;

    private static TestGame Table(bool desktop)
    {
        var game = new TestGame(alice: new TestSeat(Deck: Enumerable.Repeat("Mountain", 12).ToArray()));
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Default", 1) : new HeuristicBotAgent());
        return game;
    }

    private static Permanent Put(TestGame game, string name) => (Permanent)game.Place(game.Alice, name);

    private static Permanent SizedBearer(TestGame game, string shape)
    {
        switch (shape)
        {
            case "token":
                return TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(5, 5), game.Alice, game.Services.Zones);
            case "vehicle":
                var vehicle = Put(game, "Consulate Dreadnought");
                game.Services.Effects.Register(TypeEffects.AddType(vehicle, CardType.Creature));
                game.Services.Effects.Register(PtEffects.AnimatedBasePt(vehicle, 7, 11));
                return vehicle;
            case "land":
                var land = Put(game, "Mountain");
                TypeEffects.RegisterLandAnimation(game.Services.Effects, land, null, 5, 5, grantsHaste: false);
                return land;
            case "defined":
                for (var i = 0; i < 5; i++) game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
                return Put(game, "Lord of Extinction");
            case "copy":
                var copy = Put(game, "Grizzly Bears");
                CopyEffects.RegisterCopy(game.Services.Effects, copy, Put(game, "Craw Wurm"));
                return copy;
            case "set":
                var sized = Put(game, "Grizzly Bears");
                game.Services.Effects.Register(PtEffects.AnimatedBasePt(sized, 5, 5));
                return sized;
            case "counters":
                var grown = Put(game, "Grizzly Bears");
                grown.Counters.Add(CounterType.PlusOnePlusOne, 3);
                return grown;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown size fixture.");
        }
    }
}
