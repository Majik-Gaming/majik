using System.Reflection;

namespace Majik.Core.CardData;

/// <summary>The resource assembly shared by the card data readers and save identity.</summary>
internal static class CardDataResources
{
    internal const string DefinitionPackName = "Majik.Core.CardData.definitions.pack";

    internal static Assembly Assembly => typeof(DefinitionPackMarker).Assembly;
}
