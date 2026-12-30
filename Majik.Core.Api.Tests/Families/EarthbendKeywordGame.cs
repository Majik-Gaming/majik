using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class EarthbendKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^earthbend (?<count>[1-9][0-9]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => KeywordActionFamilies.Earthbend;
    internal override Regex Printed => Shape();
    internal override string? ImplicitTarget => "land you control";
    internal override IReadOnlyList<string> TriggerWords => ["earthbend 2"];
    internal override bool NamesSubject => true;

    internal override void CheckObjects(KeywordActionEvent action)
    {
        var land = Assert.IsAssignableFrom<Permanent>(Assert.Single(action.Objects));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.True(CombatAbilities.HasHaste(land));
        Assert.True(land.Counters.Count(CounterType.PlusOnePlusOne) >= action.Amount);
    }
}
