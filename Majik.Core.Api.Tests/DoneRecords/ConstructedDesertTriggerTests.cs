using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedDesertTriggerTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("untyped")]
    [InlineData("source")]
    [InlineData("controller")]
    [InlineData("zone")]
    [InlineData("event")]
    [InlineData("amount")]
    [InlineData("target slot")]
    [InlineData("target filter")]
    [InlineData("target bounds")]
    public void TheGeneratedDesertRequiresOneMatchingLiveFrame(string mutation)
    {
        const string name = "Bristling Backwoods";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, _, built, seat) =>
        {
            var land = Assert.IsAssignableFrom<Card>(built);
            var record = CardRecords.All[name];
            var triggers = ConstructedTriggers.Own(land).ToList();
            var live = triggers.Should().ContainSingle().Which;
            var original = Assert.IsType<TriggerProgram.FrameProgram>(live.Program).Frame;
            var consumed = new List<IAbility>();
            var correct = ConstructedTriggers.Check(row, land, record, consumed, triggers);
            correct.Problems.Should().BeEmpty();
            correct.Replay.Should().BeEmpty();
            correct.Compared["triggered: frame"].Should().Be(1);
            consumed.Should().ContainSingle(ability => ReferenceEquals(ability, live));

            var identity = new TriggerIdentity(Guid.NewGuid(), default, null);
            var game = seat.Game!;
            var other = game.Players.First(player => player != seat);
            var damage = Assert.IsType<EffectDef.DealDamage>(original.Effect);
            var changed = mutation switch
            {
                "event" => new TriggeredAbilityDef(new TriggerDef.DiesSelf(), damage, original.Targets),
                "amount" => new TriggeredAbilityDef(original.When,
                    new EffectDef.DealDamage(Assert.IsType<Affected.Target>(damage.Recipient), new QuantityDef.Fixed(2)), original.Targets),
                "target slot" => new TriggeredAbilityDef(original.When,
                    new EffectDef.DealDamage(new Affected.Target(1), damage.Amount), Seq.Of(TargetSpec.Opponent(), TargetSpec.Opponent())),
                "target filter" => new TriggeredAbilityDef(original.When, damage, Seq.Of(TargetSpec.Player())),
                "target bounds" => new TriggeredAbilityDef(original.When, damage, Seq.Of(TargetSpec.Target("target opponent", 0, 1))),
                _ => original,
            };
            var wrongSource = mutation == "source" ? (Card)game.CreateCard(seat, "Forest") : land;
            var wrong = mutation == "zone"
                ? new TriggeredAbility(land, seat, live.Condition, effects: live.Effects, activeZones: [ZoneType.Graveyard],
                    targetRequests: live.TargetRequests) { Program = live.Program }
                : changed.Build(wrongSource, mutation == "controller" ? other : seat, identity);
            if (mutation == "untyped") wrong.Program = null;
            if (mutation is "event" or "target filter" or "target bounds") wrong.Program = live.Program;
            TriggeredAbility[] installations = mutation switch
            {
                "missing" => [],
                "duplicate" => new[] { live, wrong },
                _ => [wrong],
            };

            var found = ConstructedTriggers.Check(row, land, record, [], installations);
            found.Problems.Should().NotBeEmpty(mutation);
            found.Replay.Should().BeEmpty();
        });
    }
}
