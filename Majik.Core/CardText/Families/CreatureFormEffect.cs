using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Adapts the original intervening-attack form to its existing proof and serialized record.</summary>
internal static class CreatureFormEffect
{
    internal static EffectDef.BecomeForm? Read(Phrase phrase)
    {
        if (BecomeFormRow.ReadModern(phrase, Grammar.Engine.Start(phrase.Card)) is not
            {
                Subject: null, DurationFirst: true, Subtypes: [_], Keywords: [_], Type: null,
                Power: QuantityDef.Fixed, Toughness: QuantityDef.Fixed, LosesAbilities: false,
                AddsTypes: false, Colors.Count: 0, ArtifactCreature: false,
            } form || form.Duration != DurationDef.UntilEndOfTurn) return null;
        return form with { Duration = null, UntilEndOfTurn = true, DurationFirst = false, SaysBaseSize = false };
    }

    internal static string? Render(EffectDef.BecomeForm form) =>
        form is
        {
            Subject: null, SaysBaseSize: false, Duration: null, UntilEndOfTurn: true, Type: null,
            Subtypes: [_], Keywords: [_], Power: QuantityDef.Fixed, Toughness: QuantityDef.Fixed,
            Protection: null, ProtectionFromThatSpell: false, Quoted: null,
        } ? BecomeFormRow.ModernWords(form with { DurationFirst = true }, Grammar.Engine.Start()) : null;
}
