using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A spell's ordinary paragraph exiles a creature and then instructs its controller to
/// manifest their top card (CR 608.2b, 608.2c, 608.2h, 701.13, 701.40).</summary>
public sealed class ExileAndManifestFamily()
    : WholeLineFamily(FamilyName, "CR 608.2b", "CR 608.2c", "CR 608.2h", "CR 701.13", "CR 701.40"),
        IAbilitySourceWriter
{
    public const string FamilyName = "exile-and-manifest";
    private const string Text = "Exile target creature. Its controller manifests the top card of their library.";
    private static readonly LineReading Reading = new(FamilyName, "creature");
    private static readonly SpellDef Spell = new(Seq.Of(TargetSpec.CreaturePermanent),
        new EffectDef.ThenForTargetController(0, new EffectDef.Exile(new Affected.Target(0)), new EffectDef.ManifestTop()));

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text.StartsWith("Exile target creature.", StringComparison.Ordinal) && LineText.Bare(text) == Text
        && card is { Faces.Count: 0 } && LineText.IsInstantOrSorcery(card)
        && LineText.UnconditionalParagraph(card, Text) is { Face: null } ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Text : null;

    public override SpellDef? DefineSpell(LineReading reading) => reading == Reading ? Spell : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell == Spell && spell.Effect.SourceIn(new DefinitionSourceWriter(cardName)) is { } source
            ? AbilitySourceCall.Needing($"Spell(static targets => targets.Target(TargetSpec.CreaturePermanent),\n            {source})",
                "Majik.Core.Targeting")
            : null;
}
