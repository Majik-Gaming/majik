using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"A spell or ability an opponent controls" is either opponent's and never your own (CR 102.2, 603.2), and
/// "target opponent" is whichever of the two is chosen (CR 603.3d).</summary>
public sealed class BecomesTheTargetThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Cloud Cover", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Fey Steed", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("MACO Strike Team", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Pawpatch Recruit", 3, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Shapers' Sanctuary", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Swarm Shambler", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Ashenmoor Liege", 3, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Diffusion Sliver", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Mossdog", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Old Fat Spider", 3, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Ruric Thar, Biomagus", 3, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Thorn Lieutenant", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Frost Titan", 1, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentsSpellSetsItOffAndYourOwnDoesNot(string card)
    {
        using var game = new TestGame(carol: new());
        // Entered, for Swarm Shambler's own counter; stocked, for the draws.
        // Frost Titan is placed: its entry aims a tap of its own, which is another line.
        var watcher = (Permanent)(card == "Frost Titan" ? game.Place(game.Alice, card) : game.Enter(game.Alice, card));
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bears.Counters.Add(CounterType.PlusOnePlusOne, 1);

        // These are aimed at themselves; the others watch the creature beside them.
        var itself = card is "Ashenmoor Liege" or "Diffusion Sliver" or "Mossdog" or "Old Fat Spider"
            or "Ruric Thar, Biomagus" or "Thorn Lieutenant" or "Frost Titan";

        foreach (var (caster, fires) in new[] { (game.Bob, 1), (game.Carol, 1), (game.Alice, 0) })
        {
            var growth = game.Place(caster, "Giant Growth", ZoneType.Hand);
            game.SetTurn(caster);
            game.AddMana(caster, "G");
            if (fires == 1)
            {
                // What the watcher asks its controller: its "may", or the creature for its counter.
                game.Script(game.Alice).QueueYesNo(true);
                if (card == "Pawpatch Recruit") game.Script(game.Alice).QueueTargets([watcher]);
            }

            Assert.True(await game.CastAsync(caster, growth, itself ? watcher : bears));

            var firings = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
                .OfType<TriggeredAbility>().Count(firing => firing.Source == watcher
                    // Ruric Thar's own prowess is not the ability asked about.
                    && firing.Definition?.When is TriggerDef.BecomesTarget);
            Assert.True(firings == fires, $"{card}, cast by {caster.Name}: {firings} firings");
            await game.ResolveAsync();
            // Cloud Cover may have taken the creature back.
            if (bears.Zone != ZoneType.Battlefield)
                bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        }
    }

    [Theory]
    [ThreeSeatCase("Venerated Rotpriest", 2, OpponentWordings.TargetOpponent, false)]
    [ThreeSeatCase("Venerated Rotpriest", 2, OpponentWordings.TargetOpponent, true)]
    public async Task OnlyTheChosenOpponentGetsThePoison(string card, bool carol)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, card);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var (chosen, other) = carol ? (game.Carol, game.Bob) : (game.Bob, game.Carol);
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueTargets([bears]);
        game.Script(game.Alice).QueueTargets([chosen]);

        Assert.True(await game.CastAsync(game.Alice, growth));
        await game.ResolveAsync();

        Assert.Equal((1, 0, 0), (chosen.PoisonCounters, other.PoisonCounters, game.Alice.PoisonCounters));
    }
}
