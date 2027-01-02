using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ReturnTargetsAndGroupsInAGameTests
{
    // CR 614.5, 616.1. Each affected permanent gets its own modified move.
    [Theory]
    [InlineData(2, 0, ZoneType.Exile, ZoneType.Hand)]
    [InlineData(2, 1, ZoneType.Graveyard, ZoneType.Exile)]
    [InlineData(4, 0, ZoneType.Exile, ZoneType.Hand)]
    [InlineData(4, 1, ZoneType.Graveyard, ZoneType.Exile)]
    public async Task TheControllerOrdersCompetingReplacementsAndAOneUseEffectIsConsumedOnlyOnce(
        int seats, int order, ZoneType firstZone, ZoneType secondZone)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var owner = game.Players[^1];
        var spell = PlaceSpell(game, "Quicksilver Geyser");
        var first = game.Place(owner, "Grizzly Bears");
        var second = game.Place(owner, "Hill Giant");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.ToZone == ZoneType.Hand && (move.Card == first || move.Card == second),
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.ToZone == ZoneType.Hand && move.Card == first,
            (move, _) => move with { ToZone = ZoneType.Graveyard }));
        game.Script(owner).QueueReplacementOrder(order);
        game.AddMana(you, "UCCCC");
        game.Script(you).QueueTargets([first, second]);

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        Assert.Single(game.Script(owner).ReplacementOrdersAsked);
        Assert.Equal(firstZone, first.Zone);
        Assert.Equal(secondZone, second.Zone);
    }

    // CR 400.7. The trigger has no current host if the attached object left, even if that card returned.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task MarkOfEvictionCannotReturnItsOldHostAfterItLeaves(int seats, bool blink)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var owner = game.Players[^1];
        var host = (Permanent)game.Place(owner, "Grizzly Bears");
        var mark = (Permanent)game.Place(you, "Mark of Eviction");
        mark.AttachTo(host);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            game.Leave(host, ZoneType.Exile);
            if (blink) game.Enter(owner, host);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(blink ? ZoneType.Battlefield : ZoneType.Exile, host.Zone);
        Assert.Equal(ZoneType.Graveyard, mark.Zone);
    }
}
