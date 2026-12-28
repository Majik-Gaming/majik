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

    internal const string NoGainText = "If a player would gain life, that player gains no life instead.";

    internal string? PrintedText()
    {
        var word = AbilityWord is null ? "" : AbilityWord + " — ";
        var whileLife = WhileLifeAtMost is { } life ? $" while you have {DefinitionLiterals.Number(life)} or less life" : "";
        return (Whose, Change, Number, WhileLifeAtMost, AbilityWord) switch
        {
            (TriggerPlayer.You, LifeGainChange.Multiply, 2, _, _) =>
                $"{word}If you would gain life{whileLife}, you gain twice that much life instead.",
            (TriggerPlayer.You, LifeGainChange.Add, > 0, null, null) =>
                $"If you would gain life, you gain that much life plus {DefinitionLiterals.Number(Number)} instead.",
            (TriggerPlayer.APlayer, LifeGainChange.GainNone, 0, null, null) => NoGainText,
            (TriggerPlayer.AnOpponent, LifeGainChange.LoseInstead, 0, null, _) =>
                word + "If an opponent would gain life, that player loses that much life instead.",
            _ => null,
        };
    }

    internal override void Materialize(FrameBuildContext context)
    {
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new LifeGainReplacement((Permanent)context.Card, this, ability));
    }
}
