using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceEntryHistoryConditionGame : TriggerConditionGame
{
    internal override string Id => "source-entry-history";
    internal override IReadOnlyList<string> Texts => ["this creature didn't enter the battlefield this turn"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        var state = game.Services.TurnState;
        if (met) state.ClearEntryHistory();
        else state.RecordPermanentEnteredBattlefield(source);
    }
}
