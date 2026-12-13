using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class GiverOfRunesInAGameTests
{
    [Theory]
    [Validates("Giver of Runes", 1)]
    [InlineData("Red", ZoneType.Battlefield, false)]
    [InlineData("Blue", ZoneType.Graveyard, false)]
    [InlineData("Red", ZoneType.Graveyard, true)]
    public async Task ChoosesAfterTargeting_AndProtectionExpiresAtCleanup(
        string choice, ZoneType finalZone, bool boltAgain)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Giver of Runes", "Grizzly Bears"]),
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt"], Battlefield: ["Mountain", "Mountain"]));
        var giver = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Giver of Runes");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var bolts = t.Bob.Zones.Hand.GetCards().Where(c => c.Name == "Lightning Bolt").ToArray();
        t.PreferTargets.Add(bears.InstanceId);
        var activationEnteredPriority = false;
        var applied = false;
        var firstBoltTurn = 0;
        var survivedFirstBolt = false;
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, choice) : null;

        await t.RunAsync(p =>
        {
            if (t.AliceTurn || !t.IsMain) return null;
            if (activationEnteredPriority && t.StackCount == 1 && bolts[0].Zone == ZoneType.Stack)
                applied |= HasProtection(bears, choice.ToLowerInvariant());
            if (t.StackCount == 2 && t.Facade.LiveStack.Top is not Majik.Core.Spells.Spell)
                activationEnteredPriority = giver.IsTapped && !t.Prompts.Any(IsQuality);
            return t.StackCount == 1 && bolts[0].Zone == ZoneType.Stack && Offered(p, giver)
                ? Activate(giver) : null;
        }, _ =>
        {
            if (!t.IsMain || t.StackCount != 0) return null;
            if (bolts[0].Zone == ZoneType.Hand)
            {
                if (t.AliceTurn) return null;
                firstBoltTurn = t.Facade.CurrentTurn;
                return LiveTable.Cast(bolts[0]);
            }
            if (!boltAgain || bolts[1].Zone != ZoneType.Hand) return null;
            if (t.Facade.CurrentTurn == firstBoltTurn)
            {
                survivedFirstBolt |= bears.Zone == ZoneType.Battlefield && bears.MarkedDamage == 0;
                return null;
            }
            t.Facade.CurrentTurn.Should().Be(firstBoltTurn + 1);
            return LiveTable.Cast(bolts[1]);
        }, maxTurns: boltAgain ? 3 : 2);

        t.Problems.Should().BeEmpty();
        var offer = AssertQualityOffer(t);
        offer.PlayerId.Should().Be(t.Alice.Id);
        var target = t.Prompts.Single(p => p.PlayerId == t.Alice.Id && p.TargetsView is not null);
        target.Candidates!.Select(c => c.InstanceId).Should().Equal(bears.InstanceId);
        t.Prompts.IndexOf(target).Should().BeLessThan(t.Prompts.IndexOf(offer));
        activationEnteredPriority.Should().BeTrue("the target is declared before priority and the choice waits for resolution");
        applied.Should().BeTrue("the selected quality is active while the Bolt is still on the stack");
        bolts[0].Zone.Should().Be(ZoneType.Graveyard);
        if (boltAgain)
        {
            survivedFirstBolt.Should().BeTrue();
            bolts[1].Zone.Should().Be(ZoneType.Graveyard);
        }
        bears.Zone.Should().Be(finalZone);
        if (finalZone == ZoneType.Battlefield) bears.MarkedDamage.Should().Be(0);
    }

    [Fact]
    [Validates("Giver of Runes", 1)]
    public async Task ColorlessStopsWalkingBallista()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Giver of Runes", "Memnite"]),
            new Seat(Battlefield: ["Walking Ballista"]));
        var giver = t.In(t.Alice, ZoneType.Battlefield, "Giver of Runes");
        var memnite = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Memnite");
        var ballista = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Walking Ballista");
        ballista.Counters.Add(CounterType.PlusOnePlusOne, 2);
        t.PreferTargets.Add(memnite.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "Colorless") : null;
        var fired = false;

        await t.RunAsync(p => t.StackCount == 1 && Offered(p, giver) ? Activate(giver) : null,
            p =>
            {
                if (!t.IsMain || t.StackCount != 0 || fired || !Offered(p, ballista)) return null;
                fired = true;
                return new ActivateAbilityCommand(ballista.InstanceId, ballista.Abilities.OfType<ActivatedAbility>().Last().Id);
            });

        t.Problems.Should().BeEmpty();
        fired.Should().BeTrue();
        AssertQualityOffer(t).PlayerId.Should().Be(t.Alice.Id);
        memnite.Zone.Should().Be(ZoneType.Battlefield, "one damage from Ballista would kill Memnite");
    }

    [Fact]
    public async Task RemovedSourceStillAsksTheActivationController()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Shock"], Battlefield: ["Giver of Runes", "Mountain"]),
            new Seat(Hand: ["Sower of Temptation"], Battlefield: ["Grizzly Bears", "Island", "Island", "Island", "Island"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        var giver = t.In(t.Alice, ZoneType.Battlefield, "Giver of Runes");
        var bears = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var shock = t.In(t.Alice, ZoneType.Hand, "Shock");
        var sower = t.In(t.Bob, ZoneType.Hand, "Sower of Temptation");
        t.TargetOrder.Enqueue(giver.InstanceId);
        t.TargetOrder.Enqueue(bears.InstanceId);
        t.TargetOrder.Enqueue(giver.InstanceId);
        t.ChoiceAnswer = p =>
        {
            if (!IsQuality(p)) return null;
            giver.Zone.Should().Be(ZoneType.Graveyard);
            return Pick(p, "Red");
        };
        var activated = false;
        var protectedAtPriority = false;

        await t.RunAsync(
            _ => activated && t.StackCount == 1 && shock.Zone == ZoneType.Hand ? LiveTable.Cast(shock) : null,
            p =>
            {
                if (p.PlayerId != t.Bob.Id || t.Facade.ActivePlayerId != t.Bob.Id || !t.IsMain || t.StackCount != 0)
                    return null;
                if (sower.Zone == ZoneType.Hand) return LiveTable.Cast(sower);
                protectedAtPriority |= HasProtection(bears, "red");
                if (!Offered(p, giver)) return null;
                giver.Controller.Should().Be(t.Bob);
                activated = true;
                return Activate(giver);
            }, maxTurns: 5);

        t.Problems.Should().BeEmpty();
        activated.Should().BeTrue();
        AssertQualityOffer(t).PlayerId.Should().Be(t.Bob.Id);
        protectedAtPriority.Should().BeTrue();
        giver.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.Zones.Graveyard.GetCards().Should().Contain(giver);
    }

    [Fact]
    public async Task BlinkInvalidatesTheTargetWithoutAskingOrSubstituting()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Ephemerate"], Battlefield: ["Giver of Runes", "Grizzly Bears", "Hill Giant", "Plains"]),
            new Seat());
        var giver = t.In(t.Alice, ZoneType.Battlefield, "Giver of Runes");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var spare = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Hill Giant");
        var blink = t.In(t.Alice, ZoneType.Hand, "Ephemerate");
        t.PreferTargets.Add(bears.InstanceId);
        var before = bears.Ref;
        var inspected = false;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain) return null;
            if (t.StackCount == 0 && Offered(p, giver)) return Activate(giver);
            if (t.StackCount == 1 && blink.Zone == ZoneType.Hand) return LiveTable.Cast(blink);
            if (t.StackCount == 0 && bears.Ref != before)
            {
                bears.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
                spare.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
                inspected = true;
            }
            return null;
        });

        t.Problems.Should().BeEmpty();
        inspected.Should().BeTrue();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        t.Prompts.Should().NotContain(p => IsQuality(p));
    }

    [Fact]
    public async Task CannotActivateWithOnlyItselfAsACreatureTarget()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Giver of Runes"]), new Seat(Battlefield: ["Grizzly Bears"]));
        var giver = t.In(t.Alice, ZoneType.Battlefield, "Giver of Runes");

        await t.RunAsync(_ => null);

        t.Problems.Should().BeEmpty();
        var priority = t.Prompts.First(p => p.PlayerId == t.Alice.Id && p.LegalActions is not null);
        Offered(priority, giver).Should().BeFalse();
        t.Prompts.Should().NotContain(p => IsQuality(p));
    }

    [Fact]
    public async Task MissingMultipleAndUnknownAnswersAreRefusedBeforeGranting()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Giver of Runes", "Grizzly Bears"]), new Seat());
        var giver = t.In(t.Alice, ZoneType.Battlefield, "Giver of Runes");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        t.PreferTargets.Add(bears.InstanceId);
        var refused = 0;
        var protectedAtPriority = false;
        t.ChoiceAnswer = p =>
        {
            if (!IsQuality(p)) return null;
            var red = p.ChoiceOptions!.Single(c => c.Label == "Red").Id;
            var blue = p.ChoiceOptions!.Single(c => c.Label == "Blue").Id;
            foreach (Guid[] ids in new Guid[][] { [], [red, blue], [Guid.Empty] })
            {
                var bad = new ChoiceCommand(p.ChoiceView!.Kind, ids) { PlayerId = p.PlayerId };
                var submission = t.Facade.SubmitAsync(bad);
                submission.IsFaulted.Should().BeTrue("the invalid command is refused at submission");
                submission.Exception!.GetBaseException().Should().BeOfType<InvalidOperationException>();
                bears.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
                refused++;
            }
            return Pick(p, "Red");
        };

        await t.RunAsync(p =>
        {
            if (!t.IsMain || t.StackCount != 0) return null;
            protectedAtPriority |= HasProtection(bears, "red");
            return Offered(p, giver) ? Activate(giver) : null;
        });

        t.Problems.Should().BeEmpty();
        AssertQualityOffer(t).PlayerId.Should().Be(t.Alice.Id);
        refused.Should().Be(3);
        protectedAtPriority.Should().BeTrue();
    }

    private static bool IsQuality(PromptDto p) => p.ChoiceView?.Kind == "PickOne"
        && p.Label?.Contains("protection", StringComparison.OrdinalIgnoreCase) == true;

    private static PromptDto AssertQualityOffer(LiveTable table)
    {
        var p = table.Prompts.Should().ContainSingle(p => IsQuality(p)).Subject;
        p.ChoiceView!.Min.Should().Be(1);
        p.ChoiceView.Max.Should().Be(1);
        p.ExpectedKinds.Should().Equal(nameof(ChoiceCommand));
        p.ChoiceOptions!.Select(c => c.Label).Should().Equal("White", "Blue", "Black", "Red", "Green", "Colorless");
        p.ChoiceOptions!.Should().OnlyContain(c => c.Kind == "Value" && c.Id != Guid.Empty);
        p.ChoiceOptions!.Select(c => c.Id).Should().OnlyHaveUniqueItems();
        return p;
    }

    private static ChoiceCommand Pick(PromptDto p, string label) =>
        new(p.ChoiceView!.Kind, [p.ChoiceOptions!.Single(c => c.Label == label).Id]);

    private static bool Offered(PromptDto p, ICard card) =>
        p.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == card.InstanceId) == true;

    private static ActivateAbilityCommand Activate(ICard card) =>
        new(card.InstanceId, card.Abilities.OfType<ActivatedAbility>().Single().Id);

    private static bool HasProtection(Permanent permanent, string quality) =>
        permanent.Abilities.OfType<ProtectionAbility>().Any(a => a.Quality == quality);
}
