using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GraveyardCountConditionGame : TriggerConditionGame
{
    internal override string Id => "graveyard-count";
    internal override IReadOnlyList<string> Texts => ["there are seven or more cards in your graveyard"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (met)
        {
            var condition = (ConditionDef.GraveyardCount)ConditionPhrases.Condition(text, null)!;
            GraveyardCountArrangement.Enable(game, you, condition);
            return;
        }
        foreach (var card in you.Zones.Graveyard.CardsView.OfType<Core.Cards.Card>().ToArray())
            GraveyardCountArrangement.Move(game, you, card, ZoneType.Exile);
    }
}
