using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CountAsNamedCardFamily.FamilyName)]
public sealed class CountAsNamedCardInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<CountAsNamedCardFamily>().Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2));

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [MemberData(nameof(Cards))]
    public Task TheBuriedCardAddsToTheNamedSpellsCount(string name) => Play(name, 4);

    private static Task Play(string name, int seats)
    {
        var text = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!;
        var line = Assert.Single(text.Split('\n'), row => row.Contains(" count it as a card named ", StringComparison.Ordinal));
        var names = line.Split(["effects from spells named ", " count it as a card named "], StringSplitOptions.None);
        Assert.Equal(3, names.Length);
        return CardsByNameInAGameTests.CountContribution(name, names[1], names[2].TrimEnd('.'), seats, exiled: false, boost: 5);
    }
}
