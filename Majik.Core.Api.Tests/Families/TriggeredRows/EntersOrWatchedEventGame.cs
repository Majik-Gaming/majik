using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"When this creature enters and whenever an opponent draws ..." (CR 603.2, 603.6a): the entry triggers once,
/// then each draw of the other event.</summary>
internal sealed class EntersOrWatchedEventGame : PlayerDrawsEventGame
{
    internal override string Id => "enters-or-watched";

    internal override bool ItNamesSource => true;

    // The entry names no player, so the joined event hands none.
    internal override bool NamesPlayer(string head) => false;

    internal override string? CopyEntersAgain(string head) =>
        "CR 104.4b, 707.2: the copy would have this ability and trigger on its own entry.";

    internal override ZoneType SourceStartsIn => ZoneType.Hand;

    internal override IReadOnlyList<string> Heads =>
    [
        "When this creature enters and whenever an opponent draws a card except the first one they draw in each of their draw steps",
        "When this creature enters and whenever an opponent draws their second card each turn",
    ];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you, StepStateType.PreCombatMain);
        // Every other opponent has drawn this turn already, so an instruction that draws for them makes no second card
        // of theirs, which would be an event of its own.
        foreach (var seat in game.Players.Where(seat => seat != you && seat != foe)) Draw(game, seat, 2);
        // The entry and both draws happen before anything resolves, and the board is read once the source is off the hand.
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
        Draw(game, foe, 1);
        Draw(game, foe, 1);
        var happened = watch();
        await game.ResolveAsync();

        happened(head.Contains("second", StringComparison.Ordinal) ? 2 : 3);
    }
}
