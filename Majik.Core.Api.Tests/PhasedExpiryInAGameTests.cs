using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.26b,d-f. What an effect does to an object while the object is phased out: another effect ends
/// meanwhile, a copy of the game is made, or a paused source stands in an order of dependencies.</summary>
public sealed class PhasedExpiryInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheOlderControlEffectIsLeftWhenALaterOneExpiresWhileTheCreatureIsAway(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var effects = game.Services.Effects;
        effects.Register(ControlEffects.Gain(bear, game.Alice));
        effects.Register(ControlEffects.GainUntilEndOfTurn(bear, game.Players[^1]));
        Assert.Same(game.Players[^1], bear.Controller);

        bear.SetPhasedStatus(new(game.Players[^1].Id));
        effects.Prune();
        Assert.Same(game.Players[^1], bear.Controller);
        effects.ExpireEndOfTurn();
        Assert.Same(game.Alice, bear.Controller);

        bear.SetPhasedStatus(null);
        Assert.Same(game.Alice, bear.Controller);
        Assert.Same(bear, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheOlderCopyHasItsAbilitiesAgainWhenALaterOneExpiresWhileTheObjectIsAway(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var angel = (Permanent)game.Place(game.Bob, "Serra Angel");
        var effects = game.Services.Effects;
        CopyEffects.RegisterCopy(effects, bear, elves);
        CopyEffects.RegisterCopy(effects, bear, angel, expiresAtEndOfTurn: true);
        Assert.Equal(4, bear.Power);
        Assert.Empty(EffectiveManaAbilities.For(bear, effects));

        bear.SetPhasedStatus(new(game.Alice.Id));
        effects.ExpireEndOfTurn();
        bear.SetPhasedStatus(null);

        Assert.Equal(1, bear.Power);
        Assert.Single(EffectiveManaAbilities.For(bear, effects));
        Assert.False(bear.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACopyOfTheGameKeepsTheAbilitiesOfAPhasedOutCopy(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        CopyEffects.RegisterCopy(game.Services.Effects, bear, elves);
        bear.SetPhasedStatus(new(game.Alice.Id));

        var fork = SandboxGame.From(game.Players, new GameRandom(70),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var copied = Assert.IsAssignableFrom<Creature>(fork.Game.TryGetRetained(bear.Ref));
        copied.SetPhasedStatus(null);

        Assert.Equal(1, copied.Power);
        Assert.Single(EffectiveManaAbilities.For(copied, fork.Game.Services.Effects));
        Assert.True(bear.IsPhasedOut);
    }

    // CR 613.7, 613.8. One of two effects whose order matters pauses and comes back.
    [Theory]
    [InlineData(2, "Blood Moon", "Urborg, Tomb of Yawgmoth")]
    [InlineData(4, "Blood Moon", "Urborg, Tomb of Yawgmoth")]
    [InlineData(2, "Magus of the Moon", "Dress Down")]
    [InlineData(4, "Magus of the Moon", "Dress Down")]
    [InlineData(2, "Glorious Anthem", "Dress Down")]
    public void AnOrderOfDependenciesIsTheSameAfterEachSourceWasAway(int seats, string first, string second)
    {
        using var size = TestGame.AtLeastSeats(seats);
        string alone(string? name, string? other)
        {
            using var game = new TestGame();
            foreach (var each in new[] { name, other }) if (each is not null) game.Place(game.Alice, each);
            Lands(game);
            return Board(game, []);
        }

        foreach (var order in new[] { (first, second), (second, first) })
        {
            using var game = new TestGame();
            var a = (Permanent)game.Place(game.Alice, order.Item1);
            var b = (Permanent)game.Place(game.Alice, order.Item2);
            Lands(game);
            Permanent[] sources = [a, b];
            var before = Board(game, []);
            foreach (var away in sources)
            {
                var other = away == a ? b : a;
                away.SetPhasedStatus(new(game.Alice.Id));
                game.Services.Effects.Prune();
                Assert.Equal(alone(other.Name, null), Board(game, []));
                away.SetPhasedStatus(null);
                Assert.Equal(before, Board(game, []));
            }
            a.SetPhasedStatus(new(game.Alice.Id));
            b.SetPhasedStatus(new(game.Alice.Id));
            Assert.Equal(alone(null, null), Board(game, []));
            b.SetPhasedStatus(null);
            a.SetPhasedStatus(null);
            Assert.Equal(before, Board(game, []));
        }

        static void Lands(TestGame game)
        {
            game.Place(game.Bob, "Mutavault");
            game.Place(game.Bob, "Island");
            game.Place(game.Bob, "Serra Angel");
            game.Place(game.Alice, "Llanowar Elves");
        }

        static string Board(TestGame game, IReadOnlyCollection<Permanent> without) => string.Join('\n', game.Players
            .SelectMany(p => p.Zones.Battlefield.CardsView).OfType<Permanent>().Except(without)
            .Where(p => p.Name is "Mutavault" or "Island" or "Serra Angel" or "Llanowar Elves").Select(p =>
            {
                var read = game.Services.Effects.Compute(p);
                return $"{p.Name}: {string.Join(',', read.Types.Order())} {string.Join(',', read.Subtypes.Select(s => s.ToString()).Order())} "
                    + $"{string.Join(',', read.Keywords.Select(k => k.ToString()).Order())} {(p as Creature)?.Power} lost {p.HasLostItsOwnAbilities} "
                    + $"mana {EffectiveManaAbilities.For(p, game.Services.Effects).Count}";
            }).Order(StringComparer.Ordinal));
    }

    // CR 113.7a, 608.2h. An ability on the stack reads its source as it is, or as it phased out.
    [Theory]
    [InlineData(2, "away", 3)]
    [InlineData(4, "away", 3)]
    [InlineData(2, "back", 2)]
    [InlineData(4, "back", 2)]
    [InlineData(2, "gone", 3)]
    [InlineData(4, "gone", 3)]
    public async Task AnAbilityOnTheStackReadsItsPhasedSource(int seats, string then, int damage)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var anthem = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        var goblin = (Creature)game.Place(game.Alice, "Spikeshot Goblin");
        goblin.ClearSummoningSickness();
        goblin.Counters.Add(Core.Counters.CounterType.PlusOnePlusOne);
        Assert.Equal(3, goblin.Power);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        var ability = Assert.Single(goblin.Abilities.OfType<IActivatedAbility>(), a => a is not IManaAbility);
        Assert.True(await game.ActivateAsync(game.Alice, ability, game.Bob));

        goblin.SetPhasedStatus(new(game.Alice.Id));
        anthem.SetPhasedStatus(new(game.Alice.Id));
        if (then == "back") goblin.SetPhasedStatus(null);
        if (then == "gone") game.Leave(goblin, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(20 - damage, game.Bob.LifeTotal);
    }

    // CR 702.26b. An object that is away is not offered to a copy and a land that is away is not counted.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACloneSeesNeitherTheAbsentCreatureNorTheAbsentLand(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var absent = (Permanent)game.Place(game.Bob, "Serra Angel");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Permanent[] lands = [.. new[] { "Island", "Plains", "Forest" }.Select(name => (Permanent)game.Place(game.Alice, name))];
        absent.SetPhasedStatus(new(game.Bob.Id));
        lands[0].SetPhasedStatus(new(game.Alice.Id));
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            Assert.DoesNotContain(absent, cards);
            return bear;
        });

        var clone = (Creature)await game.EnterAsync(game.Alice, "Colossal Clone Master");

        Assert.Equal("Grizzly Bears", game.Services.Effects.Compute(clone).Name);
        Assert.Equal((2, 2), (clone.Power, clone.Toughness));
        lands[0].SetPhasedStatus(null);
        Assert.Equal((3, 3), (clone.Power, clone.Toughness));
    }
}
