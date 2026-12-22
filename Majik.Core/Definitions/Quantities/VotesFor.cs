using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 701.38a, 608.2h. How many votes a choice got in the vote whose outcome is being applied.</summary>
    public sealed record VotesFor(string Option) : QuantityDef
    {
        public string Option { get; } = !string.IsNullOrWhiteSpace(Option)
            ? Option : throw new ArgumentException("A vote count names its choice.", nameof(Option));

        internal override int Evaluate(EffectContext context) =>
            (context.Votes ?? throw new InvalidOperationException($"'{Option}' votes are counted only for the outcome of a vote."))
                .CountOf(Option);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.VotesFor({DefinitionLiterals.Literal(Option)})";
    }
}
