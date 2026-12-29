using Majik.Core.CardData;
using Majik.Core.Game;

namespace Majik.Core.Tests.CardData;

/// <summary>Read the spell that the named card's printed definition supplies to the cast pipeline.</summary>
internal static class PrintedCounterspell
{
    internal static SpellDefinition Of(string name)
    {
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        return face.Spell!.ToSpellDefinition(null, name, face.Printed.ManaCost);
    }
}
