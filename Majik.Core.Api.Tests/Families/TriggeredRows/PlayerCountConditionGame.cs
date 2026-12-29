using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using static Majik.Core.Definitions.ConditionDef;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PlayerCountConditionGame : TriggerConditionGame
{
    internal override string Id => "player-count";
    internal override IReadOnlyList<string> Texts =>
        ["you have 10 or less life", "you have seven or more cards in hand"];

    internal static PlayerCount? Expect(string words) => words switch
    {
        "you have a card in hand" => new(CountSubject.You, CountMeasure.Hand, CountComparison.ACard, 1),
        "you have no cards in hand" => new(CountSubject.You, CountMeasure.Hand, CountComparison.None, 0),
        "that player has no cards in hand" => new(CountSubject.ThatPlayer, CountMeasure.Hand, CountComparison.None, 0),
        "you have three or fewer cards in hand" => new(CountSubject.You, CountMeasure.Hand, CountComparison.AtMost, 3),
        "you have five or more cards in hand" => new(CountSubject.You, CountMeasure.Hand, CountComparison.AtLeast, 5),
        "you have seven or more cards in hand" => new(CountSubject.You, CountMeasure.Hand, CountComparison.AtLeast, 7),
        "you have 5 or less life" => new(CountSubject.You, CountMeasure.Life, CountComparison.AtMost, 5),
        "you have 10 or less life" => new(CountSubject.You, CountMeasure.Life, CountComparison.AtMost, 10),
        "that player has 5 or less life" => new(CountSubject.ThatPlayer, CountMeasure.Life, CountComparison.AtMost, 5),
        _ => null,
    };

    internal static void PutAtThreshold(TestGame game, Player player, PlayerCount expected)
    {
        if (expected.Measure == CountMeasure.Life)
        {
            player.LifeTotal = expected.Count;
            return;
        }
        for (var i = player.Zones.Hand.Count; i < expected.Count; i++) game.Place(player, "Island", ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        foreach (var card in player.Zones.Hand.CardsView.Skip(expected.Count).ToArray())
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Graveyard, player);
    }

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (text.EndsWith(" life", StringComparison.Ordinal))
        {
            you.LifeTotal = met ? 10 : 11;
            return;
        }

        var cards = you.Zones.Hand.Count;
        if (met)
            for (var i = cards; i < 7; i++) game.Place(you, "Island", ZoneType.Hand);
        else
        {
            using var scope = game.Game.EnterScope();
            foreach (var card in you.Zones.Hand.CardsView.Skip(6).ToArray())
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Graveyard, you);
        }
    }
}
