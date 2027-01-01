using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SearchInstructionGame : TriggerInstructionGame
{
    internal const string ColorlessCreature =
        "search your library for a colorless creature card, reveal it, put it into your hand, then shuffle";

    internal override string Id => SearchInstructionRow.Name;
    internal override IReadOnlyList<string> Words =>
    [
        "you may search your library for a basic land card, reveal it, put it into your hand, then shuffle",
        "search your library for a basic land card, put it onto the battlefield tapped, then shuffle",
        "you may search your library for a card, put it into your graveyard, then shuffle",
        "search your library for a legendary creature card, reveal it, put it into your hand, then shuffle",
        "search your library for up to two basic land cards, reveal them, put them into your hand, then shuffle",
        "search your library for up to three basic land cards, reveal them, put them into your hand, then shuffle",
        "you may search your library for a card named Grizzly Bears, reveal that card, put it into your hand, then shuffle",
        "search your library for up to three cards named Grizzly Bears, reveal them, put them into your hand, then shuffle",
        "search your library for any number of cards named Grizzly Bears, reveal them, put them into your hand, then shuffle",
        // A permanent that enters this way must not create another watched creature entry (CR 603.6a).
        "search your library for a card named Darksteel Relic or Welding Jar, put it onto the battlefield tapped, then shuffle",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        new QualifiedLibrarySearchObserver(words).Arrange(game, you);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        new QualifiedLibrarySearchObserver(words).Watch(game, you);
}
