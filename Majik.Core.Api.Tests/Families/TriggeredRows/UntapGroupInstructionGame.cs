using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Untap all creatures you control" and the additional combat phase after it (CR 500.8, 701.26b): your
/// creatures untap, an opponent's stays tapped, and one combat phase is booked each time.</summary>
internal sealed class UntapGroupInstructionGame : TriggerInstructionGame
{
    internal override string Id => "untap-group";

    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override IReadOnlyList<string> Words =>
    [
        "untap all creatures you control",
        "after this phase, there is an additional combat phase",
        "untap all creatures you control. After this phase, there is an additional combat phase",
        "untap all other creatures you control and after this phase, there is an additional combat phase",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        TriggerEventGame.Creature(game, you);
        foreach (var opponent in Opponents(game, you)) TriggerEventGame.Creature(game, opponent);
    }

    // A goaded creature that untaps has to attack again in the added combat phase, which adds another, without end
    // (CR 104.4b, 508.1d, 701.15b): the creatures leave once the check is made.
    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        var check = Watch(game, you, source, words);
        if (!head.Contains("goaded", StringComparison.Ordinal) || !words.Contains("additional combat", StringComparison.Ordinal))
            return check;
        return times =>
        {
            check(times);
            foreach (var creature in game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Creature>()
                         .Where(creature => creature != source).ToArray())
                game.Leave(creature, ZoneType.Exile);
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var creatures = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Creature>()
            .Where(creature => creature != source).ToArray();
        // The event may already have tapped some of them: an attack does.
        foreach (var creature in creatures.Where(creature => !creature.IsTapped)) creature.Tap();
        int pending;
        using (game.Game.EnterScope()) pending = AdditionalCombatRegistryProvider.Current.Pending;
        var untaps = words.Contains("untap", StringComparison.Ordinal);
        var combats = words.Contains("additional combat", StringComparison.Ordinal);
        return times =>
        {
            // A creature the event took off the battlefield is no longer the one that was tapped (CR 400.7).
            Assert.All(creatures.Where(creature => creature.Zone == ZoneType.Battlefield),
                creature => Assert.Equal(!(untaps && creature.Controller == you), creature.IsTapped));
            using var scope = game.Game.EnterScope();
            Assert.Equal(pending + (combats ? times : 0), AdditionalCombatRegistryProvider.Current.Pending);
        };
    }
}
