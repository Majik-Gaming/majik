using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceSuspectedConditionGame : TriggerConditionGame
{
    internal override string Id => "source-suspected";
    internal override IReadOnlyList<string> Texts => ["it's not suspected", "this creature is suspected"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        if (met == !text.Contains("not", StringComparison.Ordinal)) SuspectAction.Apply(source, source.Ref);
        else SuspectAction.Clear([source], game.Services.Effects);
    }
}
