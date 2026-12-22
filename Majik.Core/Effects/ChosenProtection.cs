using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>A protection quality chosen as an instruction resolves (CR 608.2d, 702.16).</summary>
internal static class ChosenProtection
{
    /// <summary>One answer to the question; <see cref="Quality"/> is what <see cref="Abilities.ProtectionAbility"/> reads.</summary>
    internal sealed record Option(string Label, string Quality)
    {
        public override string ToString() => Label;
    }

    internal static readonly ImmutableArray<object> Colors =
        [new Option("White", "white"), new Option("Blue", "blue"), new Option("Black", "black"),
         new Option("Red", "red"), new Option("Green", "green")];

    internal static readonly ImmutableArray<object> ColorsAndColorless =
        Colors.Add(new Option("Colorless", "colorless"));

    internal static readonly ImmutableArray<object> ColorsAndArtifacts =
        Colors.Add(new Option("Artifacts", "artifacts"));

    // Null when a departure leaves nobody to choose, or nothing to choose for. Another player chooses for a controller who
    // leaves at the question while a recipient remains, such as one that goes back to its owner (CR 800.4a, 800.4g-h).
    private static async ValueTask<string?> ChooseAsync(
        ResolutionContext context, Player chooser, string sourceName, IReadOnlyList<HeldTarget> held,
        ImmutableArray<object> options)
    {
        var request = new ChoiceRequest(ChoiceKind.PickOne, $"{sourceName} — choose protection",
            Min: 1, Max: 1, Candidates: options, Intent: BotIntent.Protection);
        var question = DeclarativeChoice.Of(chooser, context.Game?.AsSeenBy(chooser), request);
        var answer = await context.Decisions.Ask(question with
        {
            Context = context.ForObject(question.Context),
            RebuildAfterDeparture = original => held.Any(h => Remaining(h) is not null) ? original : null,
        }, context.Ct).ConfigureAwait(false);
        return answer is [Option option] ? option.Quality : null;
    }

    private static Permanent? Remaining(HeldTarget held) => held.Current is Permanent { Zone: ZoneType.Battlefield } current ? current : null;

    /// <summary>
    /// One choice for the instruction, then each of <paramref name="recipients"/> that is still the object it was when
    /// the question was asked gains protection from it until end of turn (CR 608.2d, 400.7, 702.16). No recipient, no
    /// question: a target gone by resolution leaves nothing to choose for (CR 608.2b).
    /// </summary>
    internal static async ValueTask GrantChosenAsync(
        ResolutionContext context, Player chooser, string sourceName, IEnumerable<Permanent> recipients,
        ImmutableArray<object> options)
    {
        var held = recipients.Where(r => r.Zone == ZoneType.Battlefield).Select(HeldTarget.Take).ToList();
        if (held.Count == 0) return;

        if (await ChooseAsync(context, chooser, sourceName, held, options).ConfigureAwait(false) is not { } quality) return;
        using var together = Fx.ChangeTogether(chooser);
        foreach (var recipient in held)
        {
            if (Remaining(recipient) is { } current)
                GrantUntilEndOfTurn(current, quality);
        }
    }

    internal static void GrantUntilEndOfTurn(Permanent target, string quality)
    {
        if (target.ActiveEffects is not { } effects) return;

        // A layer 6 grant sourced on its recipient lasts through cleanup (CR 613.1f, 514.2).
        var grant = AbilityEffects.Gains(target, GrantedAbility.Protection(quality));
        effects.Register(grant);
        grant.Sync();
    }
}
