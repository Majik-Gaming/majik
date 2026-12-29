using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever [a player] cycles a card" (CR 702.29c, 603.2): a card cycled from the hand; the other player's
/// cycling is a near miss of "you" and "an opponent". Typecycling is <c>DrawCycleAttackCardsInAGameTests</c>.</summary>
internal sealed class PlayerCyclesEventGame : TriggerEventGame
{
    internal override string Id => "player-cycles";

    internal override bool NamesPlayer(string head) => !head.StartsWith("Whenever you cycle ", StringComparison.Ordinal);

    internal override IReadOnlyList<string> Heads =>
    [
        "Whenever you cycle a card",
        "Whenever you cycle another card",
        "Whenever an opponent cycles a card",
        "Whenever a player cycles a card",
    ];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        var yours = head.Contains("you cycle", StringComparison.Ordinal);
        var everyone = head.Contains("a player", StringComparison.Ordinal);
        var (actor, other) = yours ? (you, foe) : (foe, you);
        game.SetTurn(you, StepStateType.PreCombatMain);
        if (!everyone)
        {
            await Cycle(game, other, "Barren Moor", "B");
            await game.ResolveAsync();
        }
        // The trigger resolves above the cycling ability (CR 702.29c), so the board is read before the cycler draws.
        await Cycle(game, actor, "Barren Moor", "B");
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var happened = watch();
        await SelfCyclingInAGameTests.ResolveNext(game, you);
        happened(1);
        await game.ResolveAsync();
    }

    private static async Task Cycle(TestGame game, Player player, string name, string mana)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        KeywordLines.Give(game, player, mana);
        var cycling = Assert.Single(card.Abilities.OfType<ActivatedAbility>()
            .Where(ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling)));
        Assert.True(await game.ActivateAsync(player, cycling));
    }
}
