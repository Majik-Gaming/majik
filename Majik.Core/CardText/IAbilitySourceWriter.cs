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
/// The part of a whole-line family that writes the C# of the ability records it defines (#6076). A family that
/// defines a shape no other family defines implements it, explicitly, next to its <c>Define</c>; the writer finds it
/// by discovery (<see cref="AbilitySource"/>), so a new family never edits a shared file. A family whose
/// <c>Define</c> makes only a shape another family writes (the markers of a keyword, an equip cost) has none.
/// <para>The method is pure: it reads the ability and the card's name and returns the call, or null when the ability
/// is not a shape it writes. It keeps no state and writes no definition it did not check with the exact predicate of
/// its family: the whole of the frame, never a part of it.</para>
/// </summary>
internal interface IAbilitySourceWriter
{
    /// <summary>The call that writes <paramref name="ability"/> of the card <paramref name="cardName"/>, or null when
    /// this family does not write that ability.</summary>
    AbilitySourceCall? TryWriteAbility(AbilityDef ability, string cardName);
}
