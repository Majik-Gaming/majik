using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SpellParagraphsInAGameTests
{
    private static async Task ReturnsThenAmasses(string name, int seats, string returnLine, int amount)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var returnsToHand = returnLine.EndsWith("to your hand.", StringComparison.Ordinal);
        var target = game.Place(you, returnsToHand ? "Grizzly Bears" : "Lightning Bolt", ZoneType.Graveyard);
        var spell = InHand(game, name);
        ZoneType? zoneAtAmass = null;
        bool onTopAtAmass = false;
        game.Services.EventBus.Subscribe<KeywordActionEvent>(effect =>
        {
            if (effect.Action != "amass") return;
            Assert.Same(you, effect.Player);
            Assert.Equal(amount, effect.Amount);
            zoneAtAmass = target.Zone;
            onTopAtAmass = ReferenceEquals(you.Zones.Library.CardsView.FirstOrDefault(), target);
        });

        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        Assert.True(await game.CastAsync(you, spell, target));
        await game.ResolveAsync();

        Assert.Equal(returnsToHand ? ZoneType.Hand : ZoneType.Library, zoneAtAmass);
        if (!returnsToHand) Assert.True(onTopAtAmass);
    }
}
