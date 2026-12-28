using System.Reflection;

namespace Majik.Core.CardData;

/// <summary>The resource assembly shared by the card data readers and save identity.</summary>
internal static class CardDataResources
{
    internal static Assembly Assembly => typeof(DefinitionPackMarker).Assembly;
}
