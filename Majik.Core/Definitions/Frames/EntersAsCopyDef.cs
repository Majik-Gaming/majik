using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 614.1c, 614.12, 707.5, 707.9 — "You may have [this] enter [tapped] as a copy of [kind] [where][, except ...]".
/// What may be copied and the copiable exceptions are data. <paramref name="Origin"/> is the card whose text holds the
/// line: it identifies the replacement when a copy carries it (CR 614.5, 707.2).
/// </summary>
/// <param name="Origin">The printed name of the card.</param>
/// <param name="Zone">The battlefield, or a graveyard.</param>
/// <param name="From">Whose.</param>
/// <param name="AnyOf">The kinds named; one is enough.</param>
/// <param name="Except">The exceptions, or null for none.</param>
/// <param name="EntersTapped">"Enter tapped as a copy".</param>
internal sealed record EntersAsCopyDef(
    string Origin,
    ZoneType Zone,
    CopyFrom From,
    Seq<CopyKind> AnyOf,
    CopyExceptionsDef? Except = null,
    bool EntersTapped = false) : FrameDef
{
    public ObjectFilter? Filter { get; init; }

    public Seq<CopyKind> AnyOf { get; } = AnyOf.Count > 0
        ? AnyOf : throw new ArgumentException("A copy line names what it may copy.", nameof(AnyOf));

    internal override void Materialize(FrameBuildContext context) =>
        Register(context, new EntersAsCopy(
            new CopySources(Zone, From, [.. AnyOf]) { Filter = Filter },
            Except?.ToExceptions() ?? new CopyExceptions(),
            EntersTapped), Origin);

    /// <summary>The one way a definition's "enters as a copy" becomes a replacement (CR 614.12), for this frame and
    /// for the narrower frames of one wording each.</summary>
    internal static void Register(FrameBuildContext context, EntersAsCopy rule, string origin)
    {
        var services = context.Build.Services;
        context.Replace(new EntersAsCopyReplacement(context.Card, rule, services.Effects, services.Replacements, origin));
    }
}
