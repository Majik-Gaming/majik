using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>Writes the builder call for a generated layout around its independently written faces.</summary>
internal static class DefinitionLayoutSource
{
    internal static string Write(GeneratedCard card, Func<FaceDef, string, string, string, string> writeFace) =>
        card.Definition.Layout switch
        {
            Layout.Adventure => WritePair(card.Definition, "Adventurer", writeFace),
            Layout.Split => WritePair(card.Definition, "Split", writeFace),
            Layout.Leveler => $"CardDefinition.Leveler({writeFace(card.Definition.Faces[0], card.Card, "CardName", "        ")})",
            _ => writeFace(card.Definition.Faces[0], card.Card, "CardName", "        "),
        };

    // Each face's self-reference uses its own name (CR 709.3, 716.2b, 721.2b).
    private static string WritePair(CardDefinition definition, string entry, Func<FaceDef, string, string, string, string> writeFace)
    {
        var faces = definition.Faces.Select(face =>
            "\n        " + writeFace(face, face.Printed.Name, DefinitionLiterals.Literal(face.Printed.Name), "            "));
        return $"CardDefinition.{entry}(CardName,{string.Join(",", faces)})";
    }
}
