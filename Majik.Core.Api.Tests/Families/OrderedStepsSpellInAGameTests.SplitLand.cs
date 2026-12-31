using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    private static bool UntapsAfterGranting(string text) =>
        text.StartsWith("Creatures you control gain ", StringComparison.Ordinal)
        && text.EndsWith(". Untap each creature you control.", StringComparison.Ordinal);

    private static bool DestroysNonbasicThenDealsDamage(string text) =>
        text.StartsWith("Destroy target nonbasic land. ", StringComparison.Ordinal)
        && text.EndsWith(" damage to target opponent or planeswalker.", StringComparison.Ordinal);

    private static async Task PlayDestroyLandAndDamage(CardEntity row, PrintedLine line, int seats)
    {
        var face = FaceCast.Printing(row, line);
        var amount = int.Parse(System.Text.RegularExpressions.Regex.Match(line.Text, @"deals (\d+) damage").Groups[1].Value);
        foreach (var chooseWalker in new[] { false, true })
        {
            using var game = NewGame(seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var card = game.Place(you, row.Name, ZoneType.Hand);
            var land = game.Place(foe, "Karakas");
            var basic = game.Place(foe, "Forest");
            var walker = (Permanent)game.Place(foe, "Jace Beleren");
            walker.Counters.Add(CounterType.Loyalty, 3);
            var recipient = chooseWalker ? (object)walker : foe;
            var events = new List<string>();
            game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
            {
                if (ReferenceEquals(e.Card, land) && e.ToZone == ZoneType.Graveyard) events.Add("destroy");
            });
            game.Services.EventBus.Subscribe<DamageDealtEvent>(e =>
            {
                if (!ReferenceEquals((object?)e.TargetCard ?? e.TargetPlayer, recipient)) return;
                Assert.Equal(amount, e.Amount);
                events.Add("damage");
            });
            game.AddMana(you, FaceCast.PoolMana(face.ManaCost));

            Assert.True(await face.CastAsync(game, you, card, land, recipient));
            Assert.Equal(face.Name, Assert.Single(CardNames.Of(card)));
            Assert.Equal(ManaCost.Parse(face.ManaCost!).TotalValue, SpellManaValue.Of(Assert.IsType<Spell>(game.Services.Stack.Top)));
            var offered = game.Script(you).TargetRequestsSeen;
            Assert.Same(land, Assert.Single(offered[0].LegalCandidates));
            Assert.DoesNotContain(you, offered[1].LegalCandidates);
            Assert.Contains(walker, offered[1].LegalCandidates);
            await game.ResolveAsync();

            Assert.Equal(new[] { "destroy", "damage" }, events);
            Assert.Equal(ZoneType.Battlefield, basic.Zone);
            Assert.Equal(row.Faces.Select(printed => printed.Name), CardNames.Of(card));
            Assert.Equal(row.Name, card.Name);
        }
    }
}
