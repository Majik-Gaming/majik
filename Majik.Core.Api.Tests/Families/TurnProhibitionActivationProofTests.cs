using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(TurnProhibitionActivationFamily.FamilyName)]
public sealed class TurnProhibitionActivationProofTests
{
    private static readonly TurnProhibitionActivationFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(Play);

    public static TheoryData<string> Cards() => Family.Cards();

    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.Define(reading) is [var frame]
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task APaidActivationImposesItsPrintedRestriction(string card) => Play(card);

    private static async Task Play(string card)
    {
        var line = Assert.Single(Family.LinesOf(card)).Text;
        foreach (var seats in new[] { 2, 4 })
        {
            if (line.EndsWith("can't gain life this turn.", StringComparison.Ordinal))
                await RoilingVortexInAGameTests.PlayLifeProhibition(card, seats, teams: seats == 4, changeControl: false, copy: false);
            else
                await TurnProhibitionsInAGameTests.PlayCastingProhibition(card, seats);
        }
    }
}
