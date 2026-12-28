using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>CR 700.6: the same qualifier in a permanent, card or spell phrase.</summary>
internal static class HistoricNoun
{
    internal const string Word = "historic";

    internal static ObjectFilter? Read(string word) => word == Word ? ObjectFilter.Historic : null;
}
