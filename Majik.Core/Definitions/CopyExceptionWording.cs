using Majik.Core.CardText;

namespace Majik.Core.Definitions;

/// <summary>How a card prints its "except" words where that is not the usual way. It changes no value of the copy: it is
/// what lets a definition print its line back.</summary>
/// <param name="NotLegendaryFirst">"Except it isn't legendary and it's ..." instead of last.</param>
/// <param name="His">"His name is ..." rather than "its".</param>
/// <param name="Her">"Her name is ..." rather than "its".</param>
internal sealed record CopyExceptionWording(bool NotLegendaryFirst = false, bool His = false, bool Her = false,
    bool Entry = false, bool CreatureTypes = false, bool ImplicitSubject = false) : IDefinitionData
{
    internal string Possessive => Her ? "her" : His ? "his" : "its";
    internal string Subject => Her ? "she" : His ? "he" : "it";

    /// <summary>The C# that makes this record, in a generated definition.</summary>
    internal string SourceIn(DefinitionSourceWriter writer)
    {
        var parts = new List<string>(3);
        if (NotLegendaryFirst) parts.Add("NotLegendaryFirst: true");
        if (His) parts.Add("His: true");
        if (Her) parts.Add("Her: true");
        if (Entry) parts.Add("Entry: true");
        if (CreatureTypes) parts.Add("CreatureTypes: true");
        if (ImplicitSubject) parts.Add("ImplicitSubject: true");
        return writer.Using("Majik.Core.Definitions", $"new CopyExceptionWording({string.Join(", ", parts)})");
    }
}
