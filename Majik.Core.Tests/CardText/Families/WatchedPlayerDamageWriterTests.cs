using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the watched player-damage words")]
public sealed class WatchedPlayerDamageWriterTests
{
    private const string Self = "Whenever this creature deals damage to a player";
    private const string Poison = "that player gets a poison counter.";
    private static readonly TriggeredLineFamily Family = new();

    [Theory]
    [InlineData(Self + ", " + Poison, DamageFrequency.Pair)]
    [InlineData("Whenever one or more Pirates you control deal damage to a player, " + Poison, DamageFrequency.Recipient)]
    public void NamesTheRecipientAndRoundTripsItsFrequency(string line, DamageFrequency frequency)
    {
        var row = Row("Fixture", "Creature — Pirate", line);
        var reading = Assert.IsType<LineReading>(Family.Read(row, line));
        Assert.Equal(line, Family.TryRender(reading));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        var damage = Assert.IsType<TriggerDef.WatchedDamage>(frame.When);
        Assert.Equal(frequency, damage.Frequency);
        Assert.True(damage.NamesPlayer);
        Assert.NotNull(((IAbilitySourceWriter)Family).TryWriteAbility(frame, row.Name));
    }

    [Theory]
    [InlineData("Whenever this creature deals damage to a creature, " + Poison)]
    [InlineData("Whenever this creature deals noncombat damage to a player, " + Poison)]
    [InlineData("Whenever this creature deals damage to a player or permanent, " + Poison)]
    [InlineData("Whenever this creature deals 0 or more damage to a player, " + Poison)]
    [InlineData("Whenever one or more Pirates you control deals damage to a player, " + Poison)]
    [InlineData("Whenever one or more deal damage to a player, " + Poison)]
    [InlineData("When this creature enters, " + Poison)]
    [InlineData(Self + ", that player gets a poison counters.")]
    [InlineData(Self + ", that player gets a poison counter if you control an artifact.")]
    [InlineData(Self + ", that player discards all the cards in their hand, then draws that many cards at random.")]
    [InlineData(Self + ", this creature deals that much damage to target player.")]
    public void RefusesANearMissOfTheHeadOrInstruction(string line) =>
        Assert.Null(Family.Read(Row("Fixture", "Creature — Pirate", line), line));
}
