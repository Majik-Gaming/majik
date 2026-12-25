using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckValidation;

[Trait("Category", "Guard")]
public sealed class SourceTappedConditionGuardTests
{
    // CR 603.4, 608.2h, 400.7. Every card that prints "if this ... is tapped/untapped" and has a condition for it: a
    // condition that reads the live card gives another answer once the card has left, or has come back.
    [Fact]
    public void EverySelfTappedConditionIsAboutTheObjectThatTriggered()
    {
        var checkedCards = new List<string>();
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            var name = row.Name;
            if (row.OracleText is not { } text) continue;
            var match = Regex.Match(text, @"(?:When|Whenever|At) [^.\n]*?, if (?:this \w+|" +
                Regex.Escape(name.Split(',')[0]) + @") is (tapped|untapped),");
            if (!match.Success) continue;
            var tapped = match.Groups[1].Value == "tapped";

            using var game = new TestGame();
            var card = (Permanent)game.Place(game.Alice, name);
            var conditions = card.Abilities.OfType<TriggeredAbility>().Where(t => t.InterveningIf is not null).ToArray();
            // A refused card may not have its line built yet; a playable one asks its printed "if" (CR 603.4).
            Assert.False(conditions.Length == 0 && row.IsImplemented, $"{name}: playable without its intervening if");
            if (conditions.Length == 0) continue;
            if (tapped) card.Tap();
            var firings = conditions.Select(t => t.NewFiring()).ToArray();
            foreach (var firing in firings) firing.NameSourceObject(null);
            Assert.All(firings, f => Assert.True(f.CanBePutOnStack(), $"{name}: true as it triggered"));

            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Graveyard);
            Assert.All(firings, f => Assert.True(f.CanBePutOnStack(), $"{name}: as it last existed (CR 608.2h)"));
            game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield);
            if (!tapped) card.Tap();
            else if (card.IsTapped) card.Untap();
            Assert.All(firings, f => Assert.True(f.CanBePutOnStack(), $"{name}: not the new object (CR 400.7)"));
            checkedCards.Add(name);
        }
        Assert.Contains("Cynical Loner", checkedCards);
        Assert.Contains("Howling Mine", checkedCards);
    }
}
