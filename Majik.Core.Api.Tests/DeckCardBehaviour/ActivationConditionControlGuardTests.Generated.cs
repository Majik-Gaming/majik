using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class ActivationConditionControlGuardTests
{
    private static IEnumerable<(string Card, string Text)> GeneratedRestrictionLines()
    {
        var bespoke = BespokeScenarios().ToHashSet(StringComparer.Ordinal);
        foreach (var name in GeneratedCardInventory.Names.Order(StringComparer.Ordinal))
        {
            if (bespoke.Contains(name) || CardImplementation.RefusalOf(name) is not null) continue;
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            foreach (var line in PrintedLines.Of(card))
                if (ConditionalRestriction.IsMatch(line.Text) && SimpleActivationProofTests.PlaysActivationRestriction(name, line.Number))
                    yield return (name, line.RecordText);
        }
    }

    public static TheoryData<string, string> GeneratedConditions()
    {
        var data = new TheoryData<string, string>();
        foreach (var (card, text) in GeneratedRestrictionLines()) data.Add(card, text);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(GeneratedConditions))]
    public Task AGeneratedRestrictionUsesTheActivatingController(string card, string text) =>
        SimpleActivationProofTests.PlayStolenRestriction(card, text);
}
