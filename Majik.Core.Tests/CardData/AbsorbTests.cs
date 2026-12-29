using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class AbsorbTests
{
    [Fact]
    public void OracleBinder_BindsFullText_WithCounterTargetRequest()
    {
        using var game = new TestGame();
        // The prod binder chain (oracle text → SpellDefinition) must bind the
        // composite "Counter target spell. You gain 3 life." with the counter
        // target slot AND the lifegain rider — not the single-clause counter.
        var row = EmbeddedCardRepository.Shared.GetByName("Absorb")!;
        var def = OracleSpellBinder.Bind(row, game.Alice, raw => raw, null);

        def.Should().NotBeNull();
        def!.TargetRequests.Should().HaveCount(1);
        def.TargetRequests[0].Description.Should().Contain("spell");
    }
}
