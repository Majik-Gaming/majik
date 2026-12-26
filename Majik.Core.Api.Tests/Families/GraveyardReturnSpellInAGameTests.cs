using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of a paragraph of an instant or sorcery that returns cards of your graveyard (CR 400.7, 608.2b). Every card
/// whose line it reads is cast in a real game: it may choose exactly what its words name, and those alone move.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(GraveyardReturnSpellFamily.FamilyName)]
public sealed class GraveyardReturnSpellInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => GraveyardReturnSpellGame.Plays(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(GraveyardReturnSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_ReturnsOnlyWhatItsWordsName(string name) => GraveyardReturnSpellGame.Plays(name, Variant.Plain);
}
