using FluentAssertions;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Bot.Tests.FullGameGate;

[Trait("Category", "Guard")]
public sealed class RefusalCitationGuardTests
{
    [Fact]
    public void EveryCitedItem_HasALegacyGateRow()
    {
        var missing = CardImplementation.CitedItems()
            .Where(citation => !LegacyGateIssues.NodeIds.ContainsKey(citation.Key)
                && !LegacyGateIssues.CarriedOn.ContainsKey(citation.Key))
            .Select(citation => $"#{citation.Key} ({citation.Value})");

        missing.Should().BeEmpty("each refusal citation needs a row. Add the issue's node ID to "
            + "LegacyGateIssues.NodeIds or the Project item that carries on its work to LegacyGateIssues.CarriedOn");
    }
}
