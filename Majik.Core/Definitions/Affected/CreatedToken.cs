using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    internal enum TokenAttachWording { And, Then, Optional }

    /// <summary>CR 301.5c, 608.2c, 701.7a. "It" refers to the entrants of the enclosing creation instruction,
    /// which supplies its committed batch to the move. Any other instruction that names it is refused.</summary>
    internal sealed record CreatedToken(TokenAttachWording Wording) : Affected
    {
        internal override IReadOnlyList<object> Resolve(EffectContext context) => throw new InvalidOperationException(
            "Only the instruction that creates a token can name the token it created.");

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.CreatedToken(Affected.TokenAttachWording.{Wording})";
    }
}
