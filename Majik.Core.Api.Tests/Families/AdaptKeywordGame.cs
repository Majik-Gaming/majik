using System.Text.RegularExpressions;
using Majik.Core.Cards;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class AdaptKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^adapt (?<count>[0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "adapt";
    internal override Regex Printed => Shape();
    internal override bool NamesSubject => true;

    protected override int Firings(int times, Permanent? source, ObjectRef? identity) =>
        source is { IsPresentOnBattlefield: true } && source.Ref == identity ? times : 0;
}
