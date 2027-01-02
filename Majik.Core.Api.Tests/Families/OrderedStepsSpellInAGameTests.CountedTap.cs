using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    private static async Task TapBeforeScry(string name, int seats, int x)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var creatures = Enumerable.Range(0, 3)
            .Select(_ => (Permanent)game.Place(game.Players[^1], "Grizzly Bears")).ToArray();
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        var top = you.Zones.Library.CardsView[0];
        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, $"{x}W");
        game.Script(you).QueueX(x);
        if (x > 0) game.Script(you).QueueTargets([.. creatures.Take(x)]);
        game.Script(you).QueueScryDecision(new([top], []));
        var atScry = new List<int>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
        {
            if (action.Action == KeywordActionFamilies.Scry) atScry.Add(creatures.Count(creature => creature.IsTapped));
        });

        Assert.True(await game.CastAsync(you, spell), string.Join("\n", game.Script(you).ActionsReversed));
        await game.ResolveAsync();

        Assert.Equal(new[] { x }, atScry);
        Assert.Equal(x, creatures.Count(creature => creature.IsTapped));
        Assert.False(creatures[^1].IsTapped);
        Assert.Same(top, you.Zones.Library.GetCards().Last());
    }
}
