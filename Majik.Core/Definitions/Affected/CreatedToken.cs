using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    internal enum TokenAttachWording { And, Then, Optional }

    /// <summary>CR 301.5c, 608.2c, 701.7a. "It" refers to the entrants of the enclosing creation instruction,
    /// which supplies its committed batch to the move. A standalone instruction has no such batch.</summary>
    internal sealed record CreatedToken(TokenAttachWording Wording) : Affected
    {
        internal override IReadOnlyList<object> Resolve(EffectContext context) => [];

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.CreatedToken(Affected.TokenAttachWording.{Wording})";
    }
}
