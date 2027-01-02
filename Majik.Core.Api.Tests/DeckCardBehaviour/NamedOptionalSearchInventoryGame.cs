using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

internal static class NamedOptionalSearchInventoryGame
{
    internal static async Task<bool?> Asked(CardEntity card, string line)
    {
        if (!line.Contains("you may search your library for a card named ", StringComparison.Ordinal)
            || new TriggeredLineFamily().Read(card, line) is not { } reading
            || TriggeredLineFamily.FrameOn(card, reading) is not
                { Optional: true, Effect: EffectDef.SearchForLands { Finds: ObjectFilter.HasName named } } trigger)
            return null;
        var kicked = trigger is { When: TriggerDef.EntersSelf, If: ConditionDef.SourceWasKicked };
        if (!kicked && trigger.When is not TriggerDef.ObjectLeaves { Host: not null }) return null;

        using var game = new TestGame();
        var you = game.Alice;
        var host = game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(you, card.Name, ZoneType.Hand);
        game.Place(you, named.Name, ZoneType.Library);
        if (kicked)
            await KickedConditionGame.Cast(game, you, source, kicked: true);
        else
        {
            game.AddMana(you, source.ManaCost);
            Assert.True(await game.CastAsync(you, source, host));
        }
        game.Script(you).QueueYesNo(false);
        await game.ResolveAsync();
        if (!kicked)
        {
            Assert.Same(host, source.AttachedTo);
            game.Leave(host, ZoneType.Graveyard);
            await game.ResolveAsync();
        }
        return game.Script(you).YesNoAsked.Count == 1;
    }
}
