using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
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

    // The full game reads the item of a listed entry it no longer reaches, and does not read CarriedOn for it.
    [Fact]
    public void EveryListedEntrysItem_HasALegacyGateRow()
    {
        var missing = FullGameGateTests.AllowList.Select(e => (Issue: (int?)e.Value.Issue, Where: e.Key))
            .Concat(NoChangeAllowList.Entries.Select(e => (e.Value.Issue, Where: e.Key)))
            .Concat(LayerShadowBaseline.Rows.Where(r => r.SeenBy == LayerShadowBaseline.Gate)
                .Select(r => (Issue: (int?)int.Parse(r.Issue[1..]), Where: $"{r.EffectClass}|{r.Characteristic}")))
            .Where(e => e.Issue is { } issue && !LegacyGateIssues.NodeIds.ContainsKey(issue))
            .Select(e => $"#{e.Issue} ({e.Where})");

        missing.Should().BeEmpty("the gate reads the item of each listed entry it no longer reaches. "
            + "Add the issue's node ID to LegacyGateIssues.NodeIds");
    }
}
