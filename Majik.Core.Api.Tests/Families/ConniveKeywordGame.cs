using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ConniveKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^(?<subject>.+) connives?(?: (?<count>[0-9]+)| (?<deaths>X, where X is the number of creatures that died this turn))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "connive";
    internal override Regex Printed => Shape();
    internal override bool NamesSubject => true;
    internal override bool UsesSubjectsController => true;
    internal override IReadOnlyList<string> TriggerWords => ["this creature connives", "target creature you control connives"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head)
        : at is (SelfCyclesEventGame or OwnerGraveyardDepartureEventGame) && words.StartsWith("this creature ", StringComparison.Ordinal)
            ? at.CannotChangeSource : null;

    internal override void Arrange(TestGame game, Player you, int count)
    {
        for (var i = 0; i < 8 * count; i++) game.Place(you, "Forest", ZoneType.Library);
    }

    internal override int LibraryCards(int count, IReadOnlyList<ICard> library) => count;
    internal override int Draws(int count) => count;
}
