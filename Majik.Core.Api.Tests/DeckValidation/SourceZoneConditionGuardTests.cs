using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckValidation;

[Trait("Category", "Guard")]
public sealed class SourceZoneConditionGuardTests
{
    // CR 603.4, 608.2a. Read the printed lines independently of the builder. A missing
    // condition and a condition that accepts a new object in the same zone both fail.
    [Fact]
    public void EveryAdmittedSelfZoneConditionRejectsTheReturnedCard()
    {
        var checkedLines = 0;
        foreach (var record in CardRecords.All.Values)
        {
            var row = EmbeddedCardRepository.Shared.GetByName(record.Card);
            if (row is null || CardRecords.Judge(row, record) is not null) continue;
            var conditions = PrintedLines.Of(row).Select(SourceZone).OfType<ZoneType>();
            foreach (var group in conditions.GroupBy(zone => zone))
            {
                using var game = new TestGame(playersGame: true);
                var card = game.Place(game.Alice, row.Name, group.Key);
                var firings = card.AbilitiesOfEveryFace.OfType<TriggeredAbility>()
                    .Where(t => t.ActiveZones.Contains(group.Key) && t.InterveningIf is not null)
                    .Select(t => t.NewFiring()).ToArray();
                Assert.True(firings.Length >= group.Count(), $"{row.Name} needs {group.Count()} conditions in {group.Key}");
                foreach (var firing in firings) firing.NameSourceObject(null);
                var initiallyTrue = firings.Where(f => f.CanBePutOnStack()).ToArray();
                Assert.True(initiallyTrue.Length >= group.Count(), $"{row.Name} must be exercised with its condition true");
                game.Services.Zones.MoveCard(card, group.Key, ZoneType.Library);
                game.Services.Zones.MoveCard(card, ZoneType.Library, group.Key);
                Assert.Equal(group.Key, card.Zone);
                foreach (var firing in initiallyTrue)
                {
                    Assert.NotEqual(firing.SourceObject, card.Ref);
                    Assert.False(firing.CanBePutOnStack(), $"{row.Name} accepted a new {group.Key} object (CR 400.7)");
                }
                checkedLines += group.Count();
            }
        }
        Assert.True(checkedLines > 0);
    }

    private static ZoneType? SourceZone(PrintedLine line)
    {
        if (!line.Text.Contains(", if ", StringComparison.Ordinal)) return null;
        var match = Regex.Match(line.Text,
            @"\b(?:When(?:ever)?|At) [^.]*?, if (?:this \w+|[A-Z][^,]*?) is " +
            @"(?:the only creature card )?(in your graveyard|in your hand|exiled|in exile|suspended|in the command zone)\b");
        return match.Groups[1].Value switch
        {
            "in your graveyard" => ZoneType.Graveyard,
            "in your hand" => ZoneType.Hand,
            "exiled" or "in exile" or "suspended" => ZoneType.Exile,
            "in the command zone" => ZoneType.Command,
            _ => null,
        };
    }
}
