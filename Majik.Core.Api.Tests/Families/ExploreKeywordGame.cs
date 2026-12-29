using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ExploreKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^(?<subject>.+) explores$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "explore";
    internal override Regex Printed => Shape();
    internal override bool NamesSubject => true;
    internal override bool UsesSubjectsController => true;

    internal override int LibraryCards(int count, IReadOnlyList<ICard> library) =>
        library.FirstOrDefault()?.CardTypes.Contains(CardType.Land) == true ? 1 : 0;

    internal override int HandCards(int count, IReadOnlyList<ICard> library) => LibraryCards(count, library);
}
