using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceIsEnchantedConditionGame : TriggerConditionGame
{
    internal override string Id => "source-is-enchanted";
    internal override IReadOnlyList<string> Texts => ["this creature is enchanted"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Fixture Source");
        var opponent = game.Players.First(player => player != you);
        var aura = opponent.Zones.Battlefield.CardsView.OfType<Permanent>()
            .SingleOrDefault(card => card.Name == "Curse of Chains");
        if (met && aura is null)
        {
            aura = (Permanent)game.Place(opponent, "Curse of Chains");
            aura.AttachAura(source);
        }
        else if (!met && aura is not null) game.Leave(aura, ZoneType.Exile);
    }
}
