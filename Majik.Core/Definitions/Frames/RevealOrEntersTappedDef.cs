using Majik.Core.Cards.Types;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>"As this land enters, you may reveal a card of one of <paramref name="AnyOf"/> from your hand. If you don't,
/// this land enters tapped." (CR 614.1c, 614.12, 701.20a). The controller chooses the card or none, as part of the one
/// replacement. <paramref name="OrElse"/> is the exception the line states beside the reveal ("... or you control a
/// Dragon"): while it holds, a land with no card revealed enters untapped all the same; null for none.</summary>
public sealed record RevealOrEntersTappedDef(Seq<CardSubtype> AnyOf, EntersUntappedCondition? OrElse = null) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Replace(RevealCardFromHandReplacement.OrEntersTapped(context.Card, AnyOf, Label(AnyOf), OrElse));

    // "a Plains or Island card", "an Island or Swamp card".
    internal static string Label(Seq<CardSubtype> anyOf) =>
        $"{("AEIOU".Contains(anyOf[0].ToString()[0]) ? "an" : "a")} {string.Join(" or ", anyOf)} card";
}
