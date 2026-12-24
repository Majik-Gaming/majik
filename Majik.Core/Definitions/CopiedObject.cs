using Majik.Core.CardText;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

/// <summary>What a token is a copy of (CR 707.2). Not an <see cref="Affected"/>: an affected object must be there as the
/// instruction is carried out, a copied one need not be for every kind (CR 608.2h).</summary>
internal abstract record CopiedObject : IDefinitionData
{
    /// <summary>The permanent to copy, or null when there is none.</summary>
    internal abstract Permanent? Resolve(EffectContext context);

    /// <summary>The C# that makes this record, in a generated definition.</summary>
    internal abstract string SourceIn(DefinitionSourceWriter writer);

    /// <summary>The permanent chosen for a slot: none when it is an illegal target on resolution (CR 608.2b).</summary>
    internal sealed record Target(int Slot) : CopiedObject
    {
        internal override Permanent? Resolve(EffectContext context) =>
            new Affected.Target(Slot).Resolve(context) is [Permanent permanent] ? permanent : null;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Definitions", $"new CopiedObject.Target({DefinitionLiterals.Number(Slot)})");
    }
}
