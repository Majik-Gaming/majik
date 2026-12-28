using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>A live battlefield replacement of each eligible gain (CR 119.10, 614.5, 614.6).
/// Whose and the optional life limit are read against the source's current controller (CR 109.5).</summary>
public sealed record LifeGainReplacementDef(
    TriggerPlayer Whose, LifeGainChange Change, int Number = 0, int? WhileLifeAtMost = null, string? AbilityWord = null) : FrameDef
{
    internal override string SourceIn(DefinitionSourceWriter writer)
    {
        writer.Namespaces.Add("Majik.Core.Effects");
        var number = Number == 0 ? "" : $", {DefinitionLiterals.Number(Number)}";
        var limit = WhileLifeAtMost is { } life ? $", WhileLifeAtMost: {DefinitionLiterals.Number(life)}" : "";
        var word = AbilityWord is null ? "" : ", AbilityWord: " + DefinitionLiterals.Literal(AbilityWord);
        return $"new LifeGainReplacementDef(TriggerPlayer.{Whose}, LifeGainChange.{Change}{number}{limit}{word})";
    }

    internal override void Materialize(FrameBuildContext context)
    {
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new LifeGainReplacement((Permanent)context.Card, this, ability));
    }
}
