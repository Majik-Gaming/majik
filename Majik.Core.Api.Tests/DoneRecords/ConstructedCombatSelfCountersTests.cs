using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedCombatSelfCountersTests
{
    [Fact]
    public void ConstructionRejectsMissingExtraAndMisboundFirings()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Stromkirk Patrol")!;
        NamedDeckBuild.Visit([row], (_, _, built, seat) =>
        {
            var card = Assert.IsAssignableFrom<Card>(built);
            var record = CardRecords.All[card.Name];
            var live = Assert.Single(ConstructedTriggers.Own(card));
            var stamped = Assert.IsType<TriggerProgram.FrameProgram>(live.Program);
            var frame = stamped.Frame;
            var effect = Assert.IsType<EffectDef.PutCounters>(frame.Effect);
            var hit = Assert.IsType<TriggerDef.CombatDamageSelf>(frame.When);
            TriggerFindings Check(params TriggeredAbility[] abilities) =>
                ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(ReferenceEqualityComparer.Instance), abilities);

            Check(live).Problems.Should().BeEmpty();
            Check().Problems.Should().ContainSingle().Which.Should().Contain("no installed trigger");
            Check(live, frame.Build(card, seat)).Problems.Should().ContainSingle().Which.Should().Contain("installed twice");

            void Reject(TriggeredAbility replacement, string reason)
            {
                replacement.Program = stamped;
                Check(replacement).Problems.Should().ContainSingle().Which.Should().Contain(reason);
            }

            Reject(new TriggeredAbilityDef(hit with { To = TriggerPlayer.AnOpponent }, effect).Build(card, seat),
                "the event condition differs");
            Reject(new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), effect).Build(card, seat),
                "the event condition differs");
            Reject(new TriggeredAbilityDef(hit, effect with { Count = 2 }).Build(card, seat), "the effect differs");
            Reject(new TriggeredAbilityDef(hit, effect with { Counter = CounterType.MinusOneMinusOne }).Build(card, seat),
                "the effect differs");
            Reject(new TriggeredAbilityDef(hit, effect with { Who = new Affected.TriggeringPermanent() }).Build(card, seat),
                "the effect differs");
            Reject(new TriggeredAbilityDef(hit, effect with { Who = new Affected.Target(0) }, Seq.Of(TargetSpec.CreaturePermanent))
                .Build(card, seat), "the ability holds more than its frame");
            Reject(new TriggeredAbility(card, seat, live.Condition, effects: live.Effects, activeZones: live.ActiveZones,
                optionalPrompt: new OptionalTriggerPrompt("Put a counter on it?", BotIntent.Buff)),
                "the ability holds more than its frame");
            var otherBearer = seat.Game!.CreateCard(seat, "Grizzly Bears");
            Reject(frame.Build(otherBearer, seat), "the source differs");
        });
    }
}
