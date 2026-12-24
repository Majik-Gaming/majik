using System.Collections.Immutable;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// One builder call of a generated definition (#6076): the call as it follows the dot in the file (no leading dot, so
/// <c>WithKeyword("Flying")</c>), with the namespaces the call needs beyond the ones every generated file has.
/// </summary>
/// <param name="Call">The call, possibly over several lines; never empty.</param>
/// <param name="Namespaces">The namespaces the call needs, such as <c>Majik.Core.Layers</c>.</param>
internal readonly record struct AbilitySourceCall(string Call, ImmutableArray<string> Namespaces)
{
    /// <summary>A call that needs no namespace beyond the ones every generated file has.</summary>
    internal AbilitySourceCall(string call) : this(call, []) { }

    /// <summary>A call that needs <paramref name="namespaces"/>.</summary>
    internal static AbilitySourceCall Needing(string call, params string[] namespaces) => new(call, [.. namespaces]);
}

/// <summary>
/// The part of a whole-line family that writes the C# of the ability records it defines (#6076) and of the spell
/// ability it defines (#5990). A family that defines a shape no other family defines implements it, explicitly, next to
/// its <c>Define</c> (or <c>DefineSpell</c>); the writer finds it by discovery (<see cref="AbilitySource"/>), so a new
/// family never edits a shared file. A family whose <c>Define</c> makes only a shape another family writes (the markers of
/// a keyword, an equip cost) has none.
/// <para>Both methods are pure: they read the record and the card's name and return the call, or null when the record
/// is not a shape the family writes. They keep no state and write no definition they did not check with the exact
/// predicate of the family: the whole of the frame, never a part of it. A family that defines only abilities leaves the
/// spell method as it is, and one that defines only a spell leaves the ability method.</para>
/// </summary>
internal interface IAbilitySourceWriter
{
    /// <summary>The call that writes <paramref name="ability"/> of the card <paramref name="cardName"/>, or null when
    /// this family does not write that ability.</summary>
    AbilitySourceCall? TryWriteAbility(AbilityDef ability, string cardName) => null;

    /// <summary>The call that writes <paramref name="spell"/>, the spell ability of the card <paramref name="cardName"/>
    /// (the builder's <c>Spell</c>), or null when this family does not write that spell.</summary>
    AbilitySourceCall? TryWriteSpell(Definitions.SpellDef spell, string cardName) => null;

    /// <summary>The line <paramref name="ability"/> prints as, without a face name (#6145), or null when this family does not
    /// print it. A family that defines an activated ability implements it next to <c>TryWriteAbility</c>, for exactly the
    /// frames it defines, so the binder of the activation (<c>ActivatedAbilityDef.Bind</c>) names no family: the line is the
    /// ability's label, which keys its once-each-turn count (CR 602.5b), so it is the same bytes for the same frame.</summary>
    string? TryPrintAbility(AbilityDef ability) => null;

    /// <summary>Keep the previous stack and event text when adding a label to a formerly unlabelled activation.
    /// The stack composes costs and effect descriptions separately (CR 602.1).</summary>
    bool LabelOnly => false;
}

/// <summary>A spell writer that writes a spell's kicked form too (CR 702.33e).</summary>
internal interface IKickedSpellWriter;
