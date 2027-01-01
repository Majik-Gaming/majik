using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots and "base power and toughness 5/5 until end of turn" (CR 613.4b): for a creature of their own that it
/// makes bigger in a fight, never for one of an opponent.</summary>
public sealed class RingSizeBotInAGameTests
{
    private const int Seed = 527;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotCastsItOnItsOwnBlockerThatThenWinsTheFight(bool client)
    {
        using var game = Table(client);
        game.Alice.SetLifeTotal(3);
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var bystander = game.Place(game.Bob, "Memnite");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        var trick = game.Place(game.Alice, "Dreadful as the Storm", ZoneType.Hand);
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Bob);

        Assert.Same(blocker, Assert.IsType<Spell>(Assert.Single(casts).Spell).ChosenTargets[0]);
        Assert.Equal(ZoneType.Graveyard, trick.Zone);
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);
        Assert.Equal(ZoneType.Battlefield, bystander.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsItWhenOnlyAnOpposingCreatureWouldGrow(bool client)
    {
        using var game = Table(client);
        var own = game.Place(game.Alice, new Creature("Large creature", "", 6, 6));
        var attacker = (Permanent)game.Place(game.Bob, "Memnite");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        var trick = game.Place(game.Alice, "Dreadful as the Storm", ZoneType.Hand);
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Bob);
        await game.RunTurnAsync(game.Alice, 3);

        Assert.Empty(casts);
        Assert.Equal(ZoneType.Hand, trick.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
    }

    private static TestGame Table(bool client)
    {
        var game = new TestGame(new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 9)]),
            new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 9)]), seed: Seed);
        game.SetAgent(game.Alice, client
            ? BotSeat.Create(game.Alice, "Default", Seed, "heuristic")
            : new HeuristicBotAgent());
        return game;
    }
}
