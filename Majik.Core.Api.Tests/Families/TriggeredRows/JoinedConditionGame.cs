using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class JoinedConditionGame : TriggerConditionGame
{
    internal const string Desert = "you control a Desert or there is a Desert card in your graveyard";

    internal override string Id => "joined-condition";
    internal override IReadOnlyList<string> Texts => [Desert];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (met) game.Place(you, "Desert", ZoneType.Graveyard);
        else
            foreach (var card in you.Zones.Graveyard.CardsView.OfType<Core.Cards.Card>().ToArray())
                GraveyardCountArrangement.Move(game, you, card, ZoneType.Exile);
    }
}
