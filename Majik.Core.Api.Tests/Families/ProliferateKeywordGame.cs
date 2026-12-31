using System.Text.RegularExpressions;
using Majik.Core.Keywords;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ProliferateKeywordGame : FixedKeywordGame
{
    [GeneratedRegex("^proliferate(?: twice|, then proliferate again)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => KeywordActionFamilies.Proliferate;
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["proliferate", "proliferate twice", "proliferate, then proliferate again"];
    internal override int RepetitionsIn(string words) =>
        words.Equals("proliferate", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
}
