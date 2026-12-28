using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceTapStateConditionGame : TriggerConditionGame
{
    internal override string Id => "source-tap-state";
    internal override IReadOnlyList<string> Texts => ["this creature is tapped", "this creature is untapped"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        var tapped = met == text.EndsWith(" is tapped", StringComparison.Ordinal);
        if (tapped && !source.IsTapped) source.Tap();
        if (!tapped && source.IsTapped) source.Untap();
    }
}
