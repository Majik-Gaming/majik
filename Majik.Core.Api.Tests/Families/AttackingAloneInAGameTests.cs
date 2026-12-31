using Majik.Core.Layers;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackingAloneInAGameTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task AngelicBenedictionCountsDeclarationsBeforeTheAttackChanges(int seats, bool alone)
    {
        using var game = Seats(seats);
        var watcher = CardDefinition.Creature("Benediction fixture", "", 0, 4)
            .WithAbility(new AbilityDef.Keyword("Exalted"));
        var frame = TriggerProductGame.TryFrame("Whenever a creature you control attacks alone", "you may tap target creature");
        if (frame is not null) watcher.WithAbility(frame);
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(watcher.Build(), game.Alice));

        var attacker = Bear(game, game.Alice);
        var companion = Bear(game, game.Alice);
        var target = Bear(game, game.Bob);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueYesNo(true);

        if (alone)
        {
            await Declare(game, game.Alice, (attacker, game.Bob));
            game.Game.Combat!.PutAttacking(companion, AttackTarget.Player(game.Bob));
        }
        else
        {
            await Declare(game, game.Alice, (attacker, game.Bob), (companion, game.Players[^1]));
            game.Leave(companion, ZoneType.Exile);
        }
        await game.ResolveAsync();

        Assert.Equal(alone, target.IsTapped);
        Assert.Equal(alone ? 3 : 2, attacker.GetEffectivePower());
    }
}
