using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedDividedDamageInAGameTests
{
    [Theory]
    [InlineData("heuristic", 2)]
    [InlineData("engine", 2)]
    [InlineData("heuristic", 4)]
    [InlineData("engine", 4)]
    public async Task ABotHoldsTheSpellUntilItCanHitTheOtherSide(string kind, int seats)
    {
        using var game = Seats(seats);
        // CR 702.11c: no opponent can be targeted, and the creature on the other side can't be destroyed by damage.
        foreach (var opponent in game.Players.Skip(1)) game.Place(opponent, "Leyline of Sanctity");
        game.Place(game.Bob, "Darksteel Colossus");
        game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Pyrotechnics", ZoneType.Hand);
        for (var land = 0; land < 5; land++) game.Place(game.Alice, "Mountain");
        IPlayerAgent bot = kind == "heuristic"
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183)) : new HeuristicBotAgent();
        Assert.False(CastJudge.WouldCast(game.Context(game.Alice), spell));
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.Place(game.Bob, "Hill Giant");
        Assert.True(CastJudge.WouldCast(game.Context(game.Alice), spell));
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, cast.Card);
    }

    [Theory]
    [InlineData("heuristic", "Grizzly Bears", "Hill Giant")]
    [InlineData("engine", "Grizzly Bears", "Hill Giant")]
    [InlineData("heuristic", "Llanowar Elves", "Serra Angel")]
    [InlineData("engine", "Llanowar Elves", "Serra Angel")]
    public async Task ABotDividesATriggersDamageAsItPickedTheTargets(string kind, string first, string second)
    {
        using var game = Seats(2);
        var theirs = new[] { game.Place(game.Bob, first), game.Place(game.Bob, second) };
        game.SetAgent(game.Alice, kind == "heuristic"
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183)) : new HeuristicBotAgent());
        await game.EnterAsync(game.Alice, "Dragonlord Atarka");
        await game.ResolveAsync();
        Assert.All(theirs, creature => Assert.Equal(ZoneType.Graveyard, creature.Zone));
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("heuristic")]
    public async Task BothBotsUseTheDamageAndControllerOfALinkedSlot(string kind)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var kill = game.Place(game.Bob, "Hill Giant");
        var bystander = game.Place(game.Alice, "Llanowar Elves");
        var spell = game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        game.Enter(game.Alice, "Mountain");
        game.AddMana(game.Alice, "RR");
        game.SetAgent(game.Alice, kind == "heuristic"
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, kill.Zone);
        Assert.Equal(0, wall.MarkedDamage);
        Assert.Equal(ZoneType.Battlefield, bystander.Zone);
    }

    // The larger hit goes to what only it finishes, though others are worth more. Of several that die the best goes first,
    // and neither bot hits its own side.
    [Theory]
    [InlineData("engine")]
    [InlineData("heuristic")]
    public async Task BothBotsKillTheMostWithTheLargerAndTheSmallerHits(string kind)
    {
        using var game = Seats(2);
        var small = game.Place(game.Bob, "Llanowar Elves");
        var medium = game.Place(game.Bob, "Hill Giant");
        var large = game.Place(game.Bob, "Horned Turtle");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var own = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var better = game.Place(game.Bob, "Centaur Courser");
        var dragon = (Permanent)game.Place(game.Alice, "Drakuseth, Maw of Flames");
        game.SetAgent(game.Alice, kind == "heuristic"
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent());
        var hits = game.Record<DamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new[] { (large, 4), (better, 3), (medium, 3) }.OrderBy(hit => hit.Item1.Name),
            hits.Where(hit => hit.SourceCard == dragon && hit.DamageType != DamageType.Combat)
                .Select(hit => ((Card)hit.TargetCard!, hit.Amount)).OrderBy(hit => hit.Item1.Name));
        Assert.Equal((0, 0), (wall.MarkedDamage, own.MarkedDamage));
        Assert.Equal(ZoneType.Battlefield, small.Zone);
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("heuristic")]
    public async Task ALinkedSlotAimsAtTheGreatestThreatAndItsBestCreature(string kind)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Bob, "Llanowar Elves");
        var lesser = game.Place(game.Carol, "Llanowar Elves");
        var better = game.Place(game.Carol, "Hill Giant");
        game.Place(game.Carol, "Shivan Dragon");
        var spell = game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        game.Enter(game.Alice, "Mountain");
        game.AddMana(game.Alice, "RR");
        game.SetAgent(game.Alice, kind == "heuristic"
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent());
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((20, 17), (game.Bob.LifeTotal, game.Carol.LifeTotal));
        Assert.Equal((ZoneType.Graveyard, ZoneType.Battlefield), (better.Zone, lesser.Zone));
    }

    [Fact]
    public async Task ASeededFourSeatGameUsesTheLinkedAndDividedDamageCards()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 8)]);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: 349037408, playersGame: true);
        var names = new[] { "Drakuseth, Maw of Flames", "Fury", "Searing Blaze" };
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, index % 2 == 0 ? new HeuristicBotAgent()
                : new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: index, PrioritySearchEnabled: false)));
            for (var land = 0; land < 9; land++) game.Place(player, "Mountain");
            game.Place(player, "Grizzly Bears");
            game.Place(player, "Hill Giant");
        }
        game.Place(game.Alice, names[0], ZoneType.Hand);
        game.Place(game.Alice, names[2], ZoneType.Hand);
        game.Place(game.Bob, names[1], ZoneType.Hand);
        game.Place(game.Carol, names[1], ZoneType.Hand);
        game.Place(game.Players[^1], names[2], ZoneType.Hand);

        var hits = game.Record<DamageDealtEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 60).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Superset(names.ToHashSet(), hits.Where(hit => hit.DamageType != DamageType.Combat)
            .Select(hit => hit.SourceCard?.Name).OfType<string>().ToHashSet());
        Assert.Single(game.Players, player => !player.HasLost);
    }
}
