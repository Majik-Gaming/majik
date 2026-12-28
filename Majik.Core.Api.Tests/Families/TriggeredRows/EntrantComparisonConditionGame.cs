using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class EntrantComparisonConditionGame : TriggerConditionGame
{
    internal override string Id => EntrantComparisonConditionRow.Name;
    internal override IReadOnlyList<string> Texts => ["it has greater power than this creature"];
    internal override bool HasDedicatedGame => true;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The comparison requires a creature entry.");
}
