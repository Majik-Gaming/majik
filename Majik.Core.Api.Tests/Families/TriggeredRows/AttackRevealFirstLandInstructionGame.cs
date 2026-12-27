using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackRevealFirstLandInstructionGame : TriggerInstructionGame
{
    internal const string Example = "reveal cards from the top of your library until you reveal a land card. "
        + "Put that card onto the battlefield tapped and the rest on the bottom of your library in a random order";

    internal override string Id => AttackRevealFirstLandRow.Name;
    internal override IReadOnlyList<string> Words => [Example];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfAttackEventGame ? null : "CR 508.3a: the product plays this reveal when its source attacks.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) => Stock(game, you);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var library = you.Zones.Library.CardsView.ToArray();
        var at = Array.FindIndex(library, card => CurrentCharacteristics.HasType(card, CardType.Land));
        Assert.InRange(at, 1, library.Length - 2);
        var reveals = game.Record<CardRevealedEvent>();
        return times =>
        {
            Assert.Equal(1, times);
            Assert.Equal(library[..(at + 1)], reveals.Select(reveal => reveal.Card));
            Assert.True(Assert.IsAssignableFrom<Permanent>(library[at]).IsTapped);
            Assert.Equal(ZoneType.Battlefield, library[at].Zone);
            Assert.Equal(library[(at + 1)..], you.Zones.Library.CardsView.Take(library.Length - at - 1));
            Assert.Equal(library[..at].Select(card => card.InstanceId).Order(),
                you.Zones.Library.CardsView.TakeLast(at).Select(card => card.InstanceId).Order());
        };
    }

    internal static void Stock(TestGame game, Player player)
    {
        var names = new[] { "Hill Giant", "Grizzly Bears", "Hill Giant", "Forest", "Island" };
        var library = player.Zones.Library;
        for (var i = 0; i < names.Length; i++)
        {
            var card = game.Place(player, names[i], ZoneType.Library);
            library.RemoveCard(card);
            library.InsertCardAt(i, card);
        }
    }
}
