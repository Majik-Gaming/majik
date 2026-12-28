using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEntryOrAttackInAGameTests
{
    // CR 702.26d. Phasing in is no entry, and a permanent that is phased out as the ability resolves can't be given a counter.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PhasingInIsNoEntryAndAPhasedOutCommanderGetsNoCounter(int seats)
    {
        using var game = CommanderTable(seats, ["Forest", "Island"]);
        game.Place(game.Alice, Janice);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, commander, game.Alice);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        commander.SetPhasedStatus(new(game.Alice.Id));
        await game.ResolveAsync();
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, land => land.Name == "Forest");

        commander.SetPhasedStatus(null);
        Assert.True(commander.IsPresentOnBattlefield);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Equal(0, Count(commander));
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
    }

    // CR 603.2d. The entry triggers an additional time as any artifact's or creature's does. The attack is no entry.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAdditionalEntryTriggerDoesNotReachTheAttack(int seats)
    {
        using var game = CommanderTable(seats, ["Forest", "Island", "Forest", "Island", "Forest"]);
        game.Place(game.Alice, Janice);
        await game.EnterAsync(game.Alice, "Panharmonicon");
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, commander, game.Alice);
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(2, Count(commander));

        commander.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(commander, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(3, Count(commander));
    }

    // CR 603.2, 109.5. The commander that attacks is the source itself, cast from the command zone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JaniceAsTheCommanderCountsHerOwnCastAndHerOwnAttack(int seats)
    {
        using var game = CommanderTable(seats, ["Forest", "Grizzly Bears", "Island", "Plains", "Forest"], Janice);
        var janice = (Permanent)game.CommandersOf(game.Alice).Single();
        game.AddMana(game.Alice, "{3}{G}");
        Assert.True(await game.CastAsync(game.Alice, janice));
        await game.ResolveAsync();
        Assert.Equal(1, Count(janice));

        janice.ClearSummoningSickness();
        var opponent = game.Players[^1];
        var life = opponent.LifeTotal;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(janice, opponent)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(2, Count(janice));
        Assert.Equal(life - 5, opponent.LifeTotal);

        // Under Bob she is his ability and his commander creature, whoever owns the card (CR 603.3a, 903.3d).
        janice.ChangeController(game.Bob);
        janice.Untap();
        janice.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(janice, game.Alice)]));
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(3, Count(janice));
        Assert.Contains(game.Bob.Zones.Battlefield.CardsView, land => land.Name == "Swamp");
    }
}
