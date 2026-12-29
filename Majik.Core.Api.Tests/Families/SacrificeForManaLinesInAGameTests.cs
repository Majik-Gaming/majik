using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(SacrificeForManaFamily.FamilyName)]
public sealed class SacrificeForManaLinesInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(SacrificeForManaFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachPrintedSacrificeManaAbilityPaysImmediately(string name) => Play(name);

    private static async Task Play(string name)
    {
        foreach (var line in Family.LinesOf(name))
            await FixedManaOutputGames.Play(name, line.Text);
    }
}
