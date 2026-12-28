using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The order of several standing rules about one gain (CR 616.1), and what takes a rule away.</summary>
public sealed class LifeGainOrdersInAGameTests
{
    private static readonly (LifeGainChange Change, int Number)[] Rewrites =
    [
        (LifeGainChange.Multiply, 2), (LifeGainChange.Multiply, 3), (LifeGainChange.Add, 1), (LifeGainChange.Add, 2),
        (LifeGainChange.GainNone, 0), (LifeGainChange.LoseInstead, 0),
    ];

    // CR 616.1e-f: the results are worked out here by applying one rule after another in every order.
    [Fact]
    public void EverySetOfRulesGivesTheResultsOfItsOrdersAndAsksOnlyWhenTheyDiffer()
    {
        var random = new Majik.Core.Random.GameRandom(7380);
        for (var round = 0; round < 60; round++)
        {
            using var game = new TestGame();
            var player = game.Alice;
            var rules = Enumerable.Range(0, random.Next(1, 5)).Select(_ => Rewrites[random.Next(Rewrites.Length)]).ToList();
            foreach (var (change, number) in rules)
                game.Place(player, (Card)DefinitionBuild.Build(CardDefinition.Enchantment($"Life rule {change} {number}", "{0}")
                    .WithAbility(new LifeGainReplacementDef(TriggerPlayer.APlayer, change, number)).Build(), player));
            var amount = random.Next(1, 6);
            var results = new HashSet<int>();
            Orders(amount, rules, results);
            var shown = string.Join(", ", rules);

            Assert.Equal(results.Max(), player.PreviewLifeGain(amount));
            Assert.Equal(results.Min(), game.Services.Replacements.PreviewLifeGain(player, amount, minimum: true));

            var asked = 0;
            game.Services.Replacements.OrderChooser = (_, _) => { asked++; return 0; };
            var life = player.LifeTotal;
            player.GainLife(amount);
            Assert.True(results.Max() == player.LifeTotal - life, $"{shown}: the first choice is the best for the player");
            Assert.True(asked > 0 == results.Count > 1, $"{shown}: asked {asked} times for {results.Count} results");

            var reached = new HashSet<int>();
            for (var tries = 0; tries < 200 && reached.Count < results.Count; tries++)
            {
                game.Services.Replacements.OrderChooser = (_, options) => random.Next(options.Count);
                life = player.LifeTotal;
                player.GainLife(amount);
                reached.Add(player.LifeTotal - life);
            }
            Assert.True(reached.SetEquals(results), $"{shown} on {amount}: {string.Join("/", reached)}, not {string.Join("/", results)}");
        }
    }

    private static void Orders(int amount, IReadOnlyList<(LifeGainChange Change, int Number)> left, HashSet<int> results)
    {
        if (left.Count == 0 || amount <= 0)
        {
            results.Add(amount);
            return;
        }
        for (var i = 0; i < left.Count; i++)
            Orders(left[i].Change switch
            {
                LifeGainChange.Multiply => amount * left[i].Number,
                LifeGainChange.Add => amount + left[i].Number,
                LifeGainChange.LoseInstead => -amount,
                _ => 0,
            }, [.. left.Where((_, at) => at != i)], results);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheWindCrystalMakesWhiteSpellsCheaperAndItsCreaturesGainTwiceTheirDamage(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var crystal = (Permanent)game.Place(alice, "The Wind Crystal");
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(alice);

        // Three mana pay for a white spell of four, two do not pay for a blue one of three.
        var white = game.Place(alice, "Heron of Hope", ZoneType.Hand);
        game.AddMana(alice, "2W");
        Assert.True(await game.CastAsync(alice, white));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, white.Zone);
        game.Leave(white, ZoneType.Exile);
        var blue = game.Place(alice, "Divination", ZoneType.Hand);
        game.AddMana(alice, "1U");
        Assert.False(await game.CastAsync(alice, blue));
        alice.EmptyManaPool();

        game.AddMana(alice, "4WW");
        Assert.True(await game.ActivateAsync(alice, Assert.Single(crystal.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.True(crystal.IsTapped);
        foreach (var keyword in new[] { "Flying", "Lifelink" })
        {
            Assert.True(CombatAbilities.HasKeyword(bears, keyword), keyword);
            Assert.False(CombatAbilities.HasKeyword(theirs, keyword), keyword);
        }

        var life = alice.LifeTotal;
        using (game.Game.EnterScope()) Fx.DealDamageFrom(bears, game.Bob, 2);
        Assert.Equal(life + 4, alice.LifeTotal);
    }

    // CR 119.3, 616.1: the loss that replaces a gain is offered to the rules about losses, in an order of its own.
    [Fact]
    public void AForecastOfAReplacementLossSaysTheBestAndTheWorstOrder()
    {
        using var game = new TestGame();
        var bus = game.Services.Replacements;
        game.Place(game.Bob, "Tainted Remedy");
        bus.Register<LifeLossIntent>(new LambdaReplacement<LifeLossIntent>(
            (loss, _) => loss.Amount > 0, (loss, _) => loss with { Amount = loss.Amount * 2 }));
        bus.Register<LifeLossIntent>(new LambdaReplacement<LifeLossIntent>(
            (loss, _) => loss.Amount > 0, (loss, _) => loss with { Amount = loss.Amount + 1 }));

        Assert.Equal(-7, bus.PreviewLifeGain(game.Alice, 3));
        Assert.Equal(-8, bus.PreviewLifeGain(game.Alice, 3, minimum: true));
    }

    [Fact]
    public void ASourceThatHasLostItsAbilitiesReplacesNothing()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Rhox Faithmender");
        game.Place(game.Bob, "Plague Drone");
        var life = game.Alice.LifeTotal;
        game.Place(game.Alice, "Dress Down");

        game.Alice.GainLife(3);

        Assert.Equal(life + 3, game.Alice.LifeTotal);
    }

    // CR 616.1: Bob's remedy, Alice's doubler. Alice, who would gain, is asked.
    [Theory]
    [InlineData(0, -3)]
    [InlineData(1, -6)]
    public void TheRemedyOfOneOpponentMeetsTheDoublerOfThePlayerWhoGains(int choice, int delta)
    {
        using var seats = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        game.Place(game.Alice, "Boon Reflection");
        var remedy = (Permanent)game.Place(game.Bob, "Tainted Remedy");
        game.Services.Replacements.OrderChooser = (who, options) =>
        {
            Assert.Same(game.Alice, who);
            Assert.Equal(2, options.Count);
            return choice;
        };
        var life = game.Alice.LifeTotal;
        game.Alice.GainLife(3);
        Assert.Equal(life + delta, game.Alice.LifeTotal);

        remedy.ChangeController(game.Alice);
        game.Alice.GainLife(3);
        Assert.Equal(life + delta + 6, game.Alice.LifeTotal);
        life = game.Bob.LifeTotal;
        game.Bob.GainLife(3);
        Assert.Equal(life - 3, game.Bob.LifeTotal);
    }
}
