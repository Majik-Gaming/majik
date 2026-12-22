using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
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

        var options = candidates.Cast<ChosenProtection.Option>()
            .Select(option => (option, new ProtectionAbility(option.Quality).Qualities))
            .ToList();
        answer = [Best(ctx, options) ?? candidates[0]];
        return true;
    }

    private static object? Best(GameContext? ctx, List<(ChosenProtection.Option Option, IReadOnlyList<Rules.ProtectionQuality> Qualities)> options)
    {
        if (ctx is null) return null;
        bool Opposes(Player other) => !ReferenceEquals(other, ctx.Self);

        foreach (var entry in ctx.Stack.GetAll())
        {
            if (!Opposes(entry.Controller)) continue;
            var source = entry switch
            {
                ISpell spell => spell,
                IActivatedAbility ability => ability.Source,
                ITriggeredAbility ability => ability.Source,
                _ => (object?)null,
            };
            if (source is null) continue;
            foreach (var (option, qualities) in options)
                if (qualities.Any(q => q.Matches(source))) return option;
        }

        var threats = ctx.AllPlayers.Where(p => Opposes(p) && !p.HasLost)
            .SelectMany(p => p.Zones.Battlefield.GetCards())
            .OfType<Permanent>()
            .Where(c => c.IsEffectivelyCreature())
            .ToList();
        var best = options
            .Select(o => (o.Option, Weight: threats.Where(t => o.Qualities.Any(q => q.Matches(t)))
                .Sum(t => 1 + Math.Max(0, t.GetEffectivePower()))))
            .OrderByDescending(o => o.Weight)
            .First();
        return best.Weight > 0 ? best.Option : null;
    }
}
