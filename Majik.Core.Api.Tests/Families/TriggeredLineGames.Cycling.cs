using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredLineGames
{
    internal static async Task PlayCycling(TestGame game, Player you, Player foe, TriggeredWords words, Card source,
        bool sourceLeaves = false, bool copyTrigger = false, bool accepts = true)
    {
        var board = Board.Of(game, you, foe);
        if (words.Destroys && words.Subject.StartsWith("all ", StringComparison.Ordinal))
            DestroyKindsInstructionGame.PutVictims(game, you, "destroy " + words.Subject);
        var bearer = source as Permanent;
        var targets = Chosen(words, board, bearer, you);
        Target(game, you, words, targets, () => bearer);
        words.Own?.Arrange(game, you, words, () => bearer);
        if (words.Optional) game.Script(you).QueueYesNo(accepts);

        if (words.Subject.Contains("attacking", StringComparison.Ordinal))
        {
            game.SetTurn(you, StepStateType.DeclareAttackers);
            using var scope = game.Game.EnterScope();
            LiveAttack.Declare(you, foe, [.. targets ?? [.. board.Yours]]);
        }

        var cycling = SelfCyclingInAGameTests.Cycling(source);
        if (cycling.Definition is CyclingDef { Price: CostDef.Mana price } && price.Cost != "{0}")
            game.AddMana(you, Majik.Core.ValueObjects.ManaCost.Parse(price.Cost).ToString());
        Assert.True(await game.ActivateAsync(you, cycling));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        if (sourceLeaves)
            game.Services.Zones.MoveCard(source, source.Zone, ZoneType.Exile, you);
        if (copyTrigger)
        {
            var original = Assert.IsType<StackEntry>(game.Services.Stack.TargetableEntries()[^1]);
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, you, game.Services.EventBus);
            var stifle = game.Place(foe, "Stifle", ZoneType.Hand);
            game.AddMana(foe, "U");
            Assert.True(await game.CastAsync(foe, stifle, original));
            await SelfCyclingInAGameTests.ResolveNext(game, you);
            Assert.Same(copy, game.Services.Stack.Top);
        }

        var moment = Look(game, words, source, you, targets, targets ?? [], board);
        await SelfCyclingInAGameTests.ResolveNext(game, you);
        Compare(game, you, words, moment, Capture(game, words), firings: accepts ? 1 : 0);

        var top = you.Zones.Library.CardsView[0];
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        var drawn = Assert.Single(draws);
        Assert.Same(you, drawn.Player);
        Assert.Same(top, drawn.Card);
    }
}
