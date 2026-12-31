using Majik.Core.Abilities;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static class SharedActivationTiming
{
    internal const string Rider = " Any player may activate this ability";
    private static readonly string[] Windows =
        [".", " but only as a sorcery.", " but only during their turn.", " but only during their draw step.", " but only during any upkeep step."];

    internal static ((bool, bool, bool, bool) Observed, (bool, bool, bool, bool) Expected) Observe(
        TestGame game, Player controller, ActivatedAbility? ability, string line)
    {
        var guest = game.Players.First(player => player != controller);
        bool Legal(Player active, StepStateType step)
        {
            game.SetTurn(active, step);
            return ability is not null && ActivationLegality.Check(ability, guest, game.Context(guest)).IsValid;
        }

        var observed = (Legal(guest, StepStateType.PreCombatMain), Legal(guest, StepStateType.Draw),
            Legal(controller, StepStateType.Upkeep), Legal(controller, StepStateType.Draw));
        game.SetTurn(controller);
        var expected = line[(line.IndexOf(Rider, StringComparison.Ordinal) + Rider.Length)..] switch
        {
            " but only as a sorcery." => (true, false, false, false),
            " but only during their turn." => (true, true, false, false),
            " but only during their draw step." => (false, true, false, false),
            " but only during any upkeep step." => (false, false, true, false),
            _ => (true, true, true, true),
        };
        return (observed, expected);
    }

    internal static IEnumerable<string> Mutations(string line)
    {
        var plain = line[..line.IndexOf(Rider, StringComparison.Ordinal)];
        yield return plain;
        foreach (var window in Windows)
        {
            var changed = plain + Rider + window;
            if (changed != line) yield return changed;
        }
    }
}
