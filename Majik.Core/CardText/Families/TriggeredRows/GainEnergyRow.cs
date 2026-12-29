using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"you get {E}{E}" (CR 107.14, 122.1b): the controller of the ability gets the energy counters.</summary>
internal sealed class GainEnergyRow : TriggerInstructionRow
{
    private static readonly Regex Printed = new(@"^[Yy]ou get (?<energy>(?:\{E\})+)\z", RegexOptions.CultureInvariant);

    internal override string Id => "gain-energy";

    internal override bool UsesOnlyController => true;

    internal override bool Records(EffectDef effect) => effect is EffectDef.GainEnergy;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.GainEnergy { Amount: > 0 };

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        Printed.Match(phrase.Text) is { Success: true } match
            ? new EffectDef.GainEnergy(match.Groups["energy"].Length / "{E}".Length) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.GainEnergy { Amount: > 0 and var amount }
            ? "you get " + string.Concat(Enumerable.Repeat("{E}", amount)) : null;
}
