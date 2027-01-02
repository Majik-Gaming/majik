namespace Majik.Core.Definitions;

public partial class EffectContext
{
    internal int InstructionAmount(InstructionResultKind kind) =>
        this is WithInstructionResult result && result.Value.Kind == kind ? result.Value.Amount : 0;

    internal EffectContext AfterInstruction(InstructionResult result) => new WithInstructionResult(this, result);

    // Only the next instruction receives this context. Ordinary resolutions store no result.
    private sealed class WithInstructionResult(EffectContext before, InstructionResult result)
        : WithCardResults(before._resolution, before._card, before.DiscoveredManaValue, before.Votes,
            before.ChosenPlayer, before.RevealedTopCards, before.ExiledGraveyardTypes, before.ExiledFromHand)
    {
        internal InstructionResult Value { get; } = result;
    }
}
