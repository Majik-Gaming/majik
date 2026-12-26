using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class StormSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("target-creature-gets", "target", "zone identity", ReadTime.Resolve),
            "Astral Steel", "family:target-creature-gets(+1/+2)", "spell.Targets[0]", TargetSpec.CreaturePermanent,
            typeof(StormCopyTargetGames), nameof(StormCopyTargetGames.ARetargetedCopyDoesNotFollowABlinkedCreature),
            [2], ["Hill Giant", "Ornithopter", "Flicker of Fate"]),
    ];
}

public sealed class StormCopyTargetGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task ARetargetedCopyDoesNotFollowABlinkedCreature(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var alice = game.Alice;
        game.SetTurn(alice);
        var originalTarget = (Creature)game.Place(alice, "Hill Giant");
        var copyTarget = (Creature)game.Place(alice, "Hill Giant");
        var beforeBlink = copyTarget.Ref;
        var flicker = game.Place(alice, "Flicker of Fate", ZoneType.Hand);

        await ScenarioKit.Cast(game, alice, "Ornithopter", "");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, alice, "Astral Steel", "2W", originalTarget);
        game.Script(alice).QueueTargets([copyTarget]);
        game.AddMana(alice, "1W");
        game.Services.EventBus.Subscribe<SpellCopiedEvent>(_ =>
        {
            game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Script(alice).QueueTargets([copyTarget]);
                return new PriorityAction.CastSpell(flicker, []);
            });
        });
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, flicker.Zone);
        Assert.NotEqual(beforeBlink, copyTarget.Ref);
        Assert.Equal((3, 3), (copyTarget.Power, copyTarget.Toughness));
        Assert.Equal((4, 5), (originalTarget.Power, originalTarget.Toughness));
    }
}
