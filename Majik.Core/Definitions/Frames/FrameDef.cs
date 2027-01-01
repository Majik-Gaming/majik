using Majik.Core.Layers;

namespace Majik.Core.Definitions;

/// <summary>
/// An ability of a definition card that the engine plays as an object of its own: an
/// activated ability, an as-enters choice, and later a trigger, a replacement. It extends
/// <see cref="AbilityDef"/>, the ability as the view holds it, so a definition card's
/// abilities are these records and need no translation. The behaviour is a member of the
/// record: it makes the runtime object the card carries. <see cref="DefinitionBuild.Build"/>
/// handles the layer engine's own kinds (<see cref="AbilityDef.Keyword"/> and
/// <see cref="AbilityDef.Static"/>) and gives every other ability to its frame, so a new
/// frame never edits it.
/// </summary>
public abstract record FrameDef : AbilityDef, IDefinitionData
{
    private protected FrameDef() { }

    // Where the reader found this frame. Only the objects it registers can account for those words.
    internal FaceParagraph? SourceParagraph { get; init; }

    /// <summary>The C# of this ability in a generated Class definition; null for a record with no spelling there.</summary>
    internal virtual string? SourceIn(CardText.DefinitionSourceWriter writer) => null;

    /// <summary>The C# expression for an ability a token is created with (CR 111.3).</summary>
    internal virtual string? TokenAbilitySourceIn(CardText.DefinitionSourceWriter writer) => null;

    /// <summary>Whether this frame can bind independently as an ability added by a copy exception (CR 707.9a).</summary>
    internal virtual bool CanCopyAsException => false;

    /// <summary>Make the runtime ability on the card being built.</summary>
    internal abstract void Materialize(FrameBuildContext context);

    /// <summary>The static effects of this frame that can apply to its prospective battlefield object.</summary>
    internal virtual IEnumerable<AbilityDef.Static> EntryStatics => [];

    /// <summary>The links this ability reads (CR 607.2d).</summary>
    internal virtual IEnumerable<LinkDef> Reads => [];

    /// <summary>The choice this ability writes as the permanent enters (CR 614.12).</summary>
    internal virtual ChoiceSlot? Sets => null;

    /// <summary>Whether this is a characteristic-defining ability that sets power or toughness (CR 604.3, 707.9d).</summary>
    internal virtual bool DefinesPowerToughness => false;

    /// <summary>For an ability that <see cref="DefinesPowerToughness"/>: whether it supplies the toughness too.</summary>
    internal virtual bool DefinesToughness => DefinesPowerToughness;

    /// <summary>For an ability that <see cref="DefinesPowerToughness"/>: whether it supplies the power too.</summary>
    internal virtual bool DefinesPower => DefinesPowerToughness;
}

internal readonly record struct FaceParagraph(int Number, string Text);
