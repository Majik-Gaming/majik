using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LinkedCreatureReturnEffectGame : TriggeredEffectGame
{
    private const string Head = "Whenever ~ deals combat damage to a player";

    internal override string Id => LinkedCreatureReturnRow.Name;
    internal override (string Trigger, string Effect) Example => (Head, LinkedCreatureReturnRow.Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Head && effect == LinkedCreatureReturnRow.Words
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        LinkedCreatureReturnInstructionGame.Seed(game, you, source()!);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        for (var seat = 0; seat < was.Seats.Count; seat++)
            Assert.Equal(was[seat].Exile - (game.Players[seat] == you && firings > 0 ? 1 : 0), now[seat].Exile);
    }
}
