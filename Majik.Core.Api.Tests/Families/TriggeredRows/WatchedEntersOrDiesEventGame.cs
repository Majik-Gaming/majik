using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedEntersOrDiesEventGame : TriggerEventGame
{
    internal const string Head = "Whenever another creature you control enters or dies";

    internal override string Id => WatchedEntersOrDiesRow.Name;
    internal override IReadOnlyList<string> Heads => [Head];
    internal override int Halves => 2;
    internal override string? CopyEntersAgain(string head) => WatchedEntryEventGame.TokenEntersAgain(head);

    internal override string? Excludes(TriggerInstructionGame instruction, string head, string words) =>
        instruction is CreatureTokensInstructionGame or EachPlayerCreatureTokensInstructionGame or JoinedInstructionGame
        && words.Contains(" creature token", StringComparison.Ordinal) ? CopyEntersAgain(head) : null;

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        new WatchedEntryEventGame().Cause(game, you, source, head, watch);

    internal override async Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        if (half == 0)
        {
            await Cause(game, you, source, head, watch);
            return;
        }
        var own = Creature(game, you);
        var opponent = Creature(game, game.Players.First(player => player != you));
        var exiled = Creature(game, you);
        var expected = watch();
        game.Leave(exiled, ZoneType.Exile);
        game.Leave(opponent, ZoneType.Graveyard);
        game.Leave(own, ZoneType.Graveyard);
        await game.ResolveAsync();
        expected(1);
    }
}
