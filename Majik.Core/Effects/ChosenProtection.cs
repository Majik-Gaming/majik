using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Effects;

/// <summary>A protection quality chosen as an instruction resolves (CR 608.2d, 702.16).</summary>
internal static class ChosenProtection
{
    private sealed record Option(string Label, string Quality)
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

    internal static async ValueTask<string> ChooseAsync(
        ResolutionContext context, Player chooser, string sourceName, ImmutableArray<object> options)
    {
        var request = new ChoiceRequest(ChoiceKind.PickOne, $"{sourceName} — choose protection",
            Min: 1, Max: 1, Candidates: options);
        var answer = await context.Decisions.Ask(
            DeclarativeChoice.Of(chooser, context.Game, request), context.Ct).ConfigureAwait(false);
        return ((Option)answer[0]).Quality;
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
