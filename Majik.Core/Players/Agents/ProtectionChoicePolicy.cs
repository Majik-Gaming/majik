using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Which protection a bot chooses (CR 702.16), shared by the engine's and the client's bots: a quality of the topmost
/// opposing spell or ability on the stack (its source, for an ability), else the quality that the most opposing
/// creatures have, weighted by power, else the first offered.
/// </summary>
public static class ProtectionChoicePolicy
{
    public static bool TryChoose(GameContext? ctx, ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        answer = Array.Empty<object>();
        if (request.Candidates is not { Count: > 0 } candidates || candidates.Any(c => c is not ChosenProtection.Option))
            return false;

        answer = [Best(ctx, candidates.Cast<ChosenProtection.Option>().ToList()) ?? candidates[0]];
        return true;
    }

    // What a quality is read from: the spell itself, or an ability's source (CR 113.7).
    internal static object? SourceOf(IStackObject entry) => entry switch
    {
        ISpell spell => spell,
        IActivatedAbility ability => ability.Source,
        ITriggeredAbility ability => ability.Source,
        _ => null,
    };

    private static object? Best(GameContext? ctx, List<ChosenProtection.Option> options)
    {
        if (ctx is null) return null;
        bool Opposes(Player other) => !ReferenceEquals(other, ctx.Self);

        // Topmost first: GetAll lists the bottom of the stack first, and the top resolves next (CR 405.5).
        foreach (var entry in ctx.Stack.GetAll().Reverse())
        {
            if (!Opposes(entry.Controller)) continue;
            if (SourceOf(entry) is not { } source) continue;
            foreach (var option in options)
                if (Protection.QualityMatches(option.Quality, source)) return option;
        }

        var threats = ctx.AllPlayers.Where(p => Opposes(p) && !p.HasLost)
            .SelectMany(p => p.Zones.Battlefield.GetCards())
            .OfType<Permanent>()
            .Where(c => c.IsEffectivelyCreature())
            .ToList();
        var best = options
            .Select(o => (Option: o, Weight: threats.Where(t => Protection.QualityMatches(o.Quality, t))
                .Sum(t => 1 + Math.Max(0, t.GetEffectivePower()))))
            .OrderByDescending(o => o.Weight)
            .First();
        return best.Weight > 0 ? best.Option : null;
    }
}
