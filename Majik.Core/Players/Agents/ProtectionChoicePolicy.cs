using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Which protection a bot chooses (CR 702.16), shared by the engine's and the client's bots, and when it is worth having
/// (<see cref="Helps"/>). It chooses a quality of the topmost opposing spell or ability (its source, for an ability) that
/// aims at the permanent to protect, or at nothing, else one of the creatures that permanent fights, else the quality that
/// the most opposing creatures have, weighted by power, else the first offered.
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

    /// <summary>Whether one of <paramref name="options"/> gives <paramref name="permanent"/> of <paramref name="game"/>'s bot
    /// something it needs now: an opposing spell or ability aims at it (CR 608.2b), or a creature it fights would destroy it
    /// (CR 702.16e), and it has no protection from that one yet.</summary>
    internal static bool Helps(ImmutableArray<object> options, Permanent permanent, GameContext game)
    {
        if (!ReferenceEquals(permanent.Controller, game.Self)) return false;
        foreach (var entry in game.Stack.GetAll())
            if (Opposes(entry, game.Self) && OntoTheStack.TargetsOf(entry).Contains(permanent)
                && SourceOf(entry) is { } source && Answers(options, permanent, source)) return true;
        return DiesInItsFight(permanent, game) && Fighters(permanent, game).Any(fighter => Answers(options, permanent, fighter));
    }

    private static bool Opposes(IStackObject entry, Player self) => !ReferenceEquals(entry.Controller, self);

    private static bool Answers(ImmutableArray<object> options, Permanent permanent, object source) =>
        !Protection.IsProtectedFrom(permanent, source)
        && options.Any(option => Protection.QualityMatches(((ChosenProtection.Option)option).Quality, source));

    private static List<Permanent> Fighters(Permanent creature, GameContext game) =>
        CombatStatus.Of(game.Self) is { CombatDamageDealt: false } combat
            ? [.. combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature)).Where(other => other.Controller != game.Self)]
            : [];

    // CR 510.1, 704.5g, 704.5h.
    private static bool DiesInItsFight(Permanent creature, GameContext game)
    {
        if (game.CurrentPhase != StepStateType.DeclareBlockers || !creature.IsEffectivelyCreature()
            || CombatAbilities.HasIndestructible(creature)) return false;
        var fighters = Fighters(creature, game).Where(other => !Protection.IsProtectedFrom(creature, other)).ToList();
        return fighters.Sum(other => Math.Max(0, other.GetEffectivePower())) is > 0 and var damage
            && (damage >= creature.GetEffectiveToughness() - creature.MarkedDamage
                || fighters.Any(other => CombatAbilities.HasKeyword(other, "Deathtouch")));
    }

    private static object? Best(GameContext? ctx, List<ChosenProtection.Option> options)
    {
        if (ctx is null) return null;
        // The permanents the resolving spell or ability aims at (CR 608.2n); none for a group.
        var recipients = ctx.Stack.CurrentlyResolving is { } resolving && ReferenceEquals(resolving.Controller, ctx.Self)
            ? OntoTheStack.TargetsOf(resolving).OfType<Permanent>().ToList() : [];

        // Topmost first: GetAll lists the bottom of the stack first, and the top resolves next (CR 405.5).
        foreach (var entry in ctx.Stack.GetAll().Reverse())
        {
            if (!Opposes(entry, ctx.Self) || SourceOf(entry) is not { } source) continue;
            if (recipients.Count > 0 && (recipients.All(recipient => Protection.IsProtectedFrom(recipient, source))
                || OntoTheStack.TargetsOf(entry) is { Count: > 0 } aimed && !recipients.Exists(aimed.Contains))) continue;
            foreach (var option in options)
                if (Protection.QualityMatches(option.Quality, source)) return option;
        }

        var fought = recipients.SelectMany(recipient => Fighters(recipient, ctx)
            .Where(fighter => !Protection.IsProtectedFrom(recipient, fighter))).ToList();
        if (Heaviest(options, fought) is { } inTheFight) return inTheFight;

        var threats = ctx.AllPlayers.Where(p => !ReferenceEquals(p, ctx.Self) && !p.HasLost)
            .SelectMany(p => p.Zones.Battlefield.GetCards())
            .OfType<Permanent>()
            .Where(c => c.IsEffectivelyCreature())
            .ToList();
        return Heaviest(options, threats);
    }

    private static object? Heaviest(List<ChosenProtection.Option> options, List<Permanent> threats)
    {
        var best = options
            .Select(o => (Option: o, Weight: threats.Where(t => Protection.QualityMatches(o.Quality, t))
                .Sum(t => 1 + Math.Max(0, t.GetEffectivePower()))))
            .OrderByDescending(o => o.Weight)
            .First();
        return best.Weight > 0 ? best.Option : null;
    }
}
