using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class CastAtTargetsReleaseInAGameTests
{
    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData("Akroan Crusader")]
    [InlineData("Gnarlback Rhino")]
    public async Task ASeededFourSeatBotGameFinishesAfterItTargetsTheHero(string name)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 17);
        game.SetTurn(game.Alice);
        foreach (var player in game.Players)
        {
            for (var i = 0; i < 3; i++) game.Place(player, "Forest");
            for (var i = 0; i < (player == game.Alice ? 8 : 3); i++)
                game.Place(player, i % 2 == 0 ? "Forest" : "Grizzly Bears", ZoneType.Library);
        }

        var hero = game.Place(game.Alice, name);
        game.Place(game.Alice, "Grizzly Bears");
        var bots = game.Players.Select((seat, index) =>
            new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: 17 + index, PrioritySearchEnabled: false))).ToArray();
        game.Script(game.Alice).OtherTargets = request =>
            bots[0].ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
        var trick = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        using var faults = EngineDiagnostics.Collect();
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, trick));
        Assert.Same(hero, Assert.Single(game.Services.Stack.GetAll().OfType<Spell>().Single().ChosenTargets));
        await game.ResolveAsync();
        Assert.Single(firings, firing => ReferenceEquals(firing.Ability.Source, hero));

        for (var i = 0; i < bots.Length; i++) game.SetAgent(game.Players[i], bots[i]);
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 24).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Single(game.Players, player => !player.HasLost);
    }
}
