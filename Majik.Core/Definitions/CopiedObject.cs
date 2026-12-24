using Majik.Core.CardText;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

/// <summary>What a token is a copy of (CR 707.2). Not an <see cref="Affected"/>: an affected object must be there as the
/// instruction is carried out, a copied one need not be for every kind (CR 608.2h).</summary>
internal abstract record CopiedObject : IDefinitionData
{
    /// <summary>The permanent to copy, or null when there is none. <c>Object</c> is the object the ability refers to when
    /// the card may since have left and become another: its copiable values are then read as it last was (CR 400.7,
    /// 608.2h, 111.12).</summary>
    internal abstract (Permanent Original, ObjectRef? Object)? Resolve(EffectContext context);

    /// <summary>The words that name the source in the printed line, when the copy is of it.</summary>
    internal virtual string? SelfWords => null;

    /// <summary>The C# that makes this record, in a generated definition.</summary>
    internal abstract string SourceIn(DefinitionSourceWriter writer);

    /// <summary>The permanent chosen for a slot: none when it is an illegal target on resolution (CR 608.2b).</summary>
    internal sealed record Target(int Slot) : CopiedObject
    {
        internal override (Permanent Original, ObjectRef? Object)? Resolve(EffectContext context) =>
            new Affected.Target(Slot).Resolve(context) is [Permanent permanent] ? (permanent, null) : null;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Definitions", $"new CopiedObject.Target({DefinitionLiterals.Number(Slot)})");
    }

    /// <summary>The permanent the ability is on, as it is or as it last was (CR 608.2h). Unlike
    /// <see cref="Affected.ThisObject"/> it need not still be there.</summary>
    internal sealed record ThisObject(string PrintedReference) : CopiedObject
    {
        // "It" is the pronoun for the source the trigger already named.
        internal override string? SelfWords => PrintedReference == "it" ? null : PrintedReference;

        internal override (Permanent Original, ObjectRef? Object)? Resolve(EffectContext context) =>
            context.Source is { } source ? (source, context.Resolution.SourceObject) : null;

        internal override string SourceIn(DefinitionSourceWriter writer) => writer.Using("Majik.Core.Definitions",
            $"new CopiedObject.ThisObject({(PrintedReference == "it" ? DefinitionLiterals.Literal(PrintedReference) : writer.Self(PrintedReference))})");
    }

    /// <summary>The permanent the trigger event named ("it", "that creature"), as it is or as it last was
    /// (CR 608.2h).</summary>
    internal sealed record TriggeringPermanent(string Words) : CopiedObject
    {
        internal override (Permanent Original, ObjectRef? Object)? Resolve(EffectContext context) =>
            context.Resolution.TriggeringObject is { Card: Permanent entered } named ? (entered, named.Object) : null;

        internal override string SourceIn(DefinitionSourceWriter writer) => writer.Using("Majik.Core.Definitions",
            $"new CopiedObject.TriggeringPermanent({DefinitionLiterals.Literal(Words)})");
    }
}
