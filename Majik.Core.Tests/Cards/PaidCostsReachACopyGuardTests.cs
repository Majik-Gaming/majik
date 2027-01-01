using System.Reflection;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Spells;
using Xunit;

namespace Majik.Core.Tests.Cards;

/// <summary>CR 707.10: a copy of a spell copies what was paid for it. A new fact a card records of its cast says whether
/// the token of a copy is told it.</summary>
[Trait("Category", "Guard")]
public class PaidCostsReachACopyGuardTests
{
    [Fact]
    public void EveryCastStamp_IsCopiedWithTheSpell_OrStaysBehind()
    {
        var stamps = typeof(CastStamps).GetFields(BindingFlags.Instance | BindingFlags.Public).Select(field => field.Name);

        PaidCostsOnEntry.RecordedOnTheCard.Select(cost => cost.Stamp).Concat(PaidCostsOnEntry.StaysBehind)
            .Should().BeEquivalentTo(stamps,
                "a paid cost belongs in PaidCostsOnEntry.RecordedOnTheCard, a fact of the cast itself in StaysBehind");
    }
}
