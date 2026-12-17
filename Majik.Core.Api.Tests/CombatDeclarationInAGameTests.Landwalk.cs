using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class CombatDeclarationInAGameTests
{
    [Fact]
    public async Task Swampwalk_RefusesAnAttemptedBlockAgainstANonbasicSwamp()
    {
        var (table, run) = await BlockedBy("Anaconda", "Grizzly Bears", "Watery Grave");
        Refused(table, run, "Grizzly Bears", "Anaconda", "swampwalk");
        table.Bob.LifeTotal.Should().Be(17);
    }
}
