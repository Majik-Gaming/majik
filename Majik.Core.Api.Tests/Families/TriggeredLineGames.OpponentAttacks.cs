using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredLineGames
{
    private static async Task OpposingDeclaration(TestGame game, Player you, Player foe, TriggeredWords words,
        Permanent source, Board board, bool sourceLeaves)
    {
        var minimum = words.If is { } condition ? DeclaredAttackersAgainstYouConditionGame.Minimum(condition) : 1;
        var walker = (Permanent)game.Place(you, "Karn, the Great Creator");
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        if (minimum > 1)
        {
            await DefendingPlayerDamageInAGameTests.Declare(game, foe,
                [.. Enumerable.Range(0, minimum - 1).Select(_ => (Attacker(game, foe, "creatures", counted: true), (object)you))]);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
        }

        var chosen = Chosen(words, board, source, you);
        Target(game, you, words, chosen, () => source);
        if (words.Optional) game.Script(you).QueueYesNo(true);
        await DefendingPlayerDamageInAGameTests.Declare(game, foe,
            [.. Enumerable.Range(0, minimum).Select(i => (Attacker(game, foe, "creatures", counted: true), i == 0 ? (object)you : walker))]);
        await DefendingPlayerDamageInAGameTests.Announce(game, foe);
        if (sourceLeaves) Leave(game, source);
        var before = Look(game, words, source, you, chosen, [], board);
        await game.ResolveAsync();
        Compare(game, you, words, before, Capture(game, words));
    }
}
