using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>"Protection from the color of your choice" asks as it resolves (CR 608.2d, 702.16).</summary>
[OwnCardRows("that the color is asked as the spell or ability resolves, never as it is announced (CR 608.2d)")]
public sealed class ChosenColorProtectionInAGameTests
{
    [Theory]
    [Validates("Mother of Runes", 1)]
    [InlineData("Mother of Runes")]
    public async Task AnActivatedGrantAsksOnResolutionAndStopsTheChosenColor(string card)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: [card, "Grizzly Bears"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, card);
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var bolt = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(bears.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "Red") : null;
        var protectedOnStack = false;

        await t.RunAsync(p =>
        {
            if (t.AliceTurn || !t.IsMain) return null;
            protectedOnStack |= t.StackCount == 1 && bolt.Zone == ZoneType.Stack && HasProtection(bears, "red");
            return t.StackCount == 1 && bolt.Zone == ZoneType.Stack && Offered(p, source) ? Activate(source) : null;
        }, _ => !t.AliceTurn && t.IsMain && t.StackCount == 0 && bolt.Zone == ZoneType.Hand ? LiveTable.Cast(bolt) : null,
        maxTurns: 2);

        t.Problems.Should().BeEmpty();
        AssertOffer(t, t.Alice.Id, "White", "Blue", "Black", "Red", "Green");
        protectedOnStack.Should().BeTrue("the chosen colour applies while the Bolt is still on the stack");
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task ARehomedTextGrantAsksOnResolution()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Agatha's Soul Cauldron", "Hill Giant", "Grizzly Bears", "Plains", "Plains", "Plains"],
                Graveyard: ["Armored Guardian"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var cauldron = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Agatha's Soul Cauldron");
        var giant = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Hill Giant");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var guardian = t.In(t.Alice, ZoneType.Graveyard, "Armored Guardian");
        var bolt = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");
        t.TargetOrder.Enqueue(guardian.InstanceId);
        t.TargetOrder.Enqueue(giant.InstanceId);
        t.PreferTargets.Add(bears.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "Red") : null;
        var exile = cauldron.EffectiveAbilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
        var activatedExile = false;

        await t.RunAsync(p =>
        {
            if (t.AliceTurn && t.IsMain && t.StackCount == 0 && !activatedExile)
            {
                activatedExile = true;
                return new ActivateAbilityCommand(cauldron.InstanceId, exile.Id);
            }

            if (t.AliceTurn || !t.IsMain || bolt.Zone != ZoneType.Stack || t.StackCount != 1) return null;
            var granted = p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == giant.InstanceId);
            return granted is null ? null : new ActivateAbilityCommand(giant.InstanceId, granted.AbilityId);
        }, _ => !t.AliceTurn && t.IsMain && t.StackCount == 0 && bolt.Zone == ZoneType.Hand ? LiveTable.Cast(bolt) : null,
        maxTurns: 2);

        t.Problems.Should().BeEmpty();
        t.Prompts.Count(IsQuality).Should().Be(1);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.MarkedDamage.Should().Be(0);
    }

    [Theory]
    [InlineData("Apostle's Blessing", "Grizzly Bears", "Red")]
    [InlineData("Sejiri Shelter", "Grizzly Bears", "Red")]
    public async Task ASpellGrantAsksOnResolutionAndStopsTheChosenColor(string card, string target, string choice)
    {
        var t = LiveTable.Create(
            new Seat(Hand: [card], Battlefield: [target, "Plains", "Plains"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var spell = t.In(t.Alice, ZoneType.Hand, card);
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, target);
        var bolt = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(bears.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, choice) : null;

        await t.RunAsync(p =>
        {
            if (t.AliceTurn || !t.IsMain) return null;
            return t.StackCount == 1 && bolt.Zone == ZoneType.Stack && spell.Zone == ZoneType.Hand
                ? LiveTable.Cast(spell) : null;
        }, _ => !t.AliceTurn && t.IsMain && t.StackCount == 0 && bolt.Zone == ZoneType.Hand ? LiveTable.Cast(bolt) : null,
        maxTurns: 2);

        t.Problems.Should().BeEmpty();
        t.Prompts.Count(IsQuality).Should().Be(1);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.MarkedDamage.Should().Be(0);
    }

    [Theory]
    [InlineData("Midvast Protector", false)]
    [InlineData("Sejiri Steppe", true)]
    public async Task AnEntryTriggerAsksOnResolution(string card, bool land)
    {
        var t = LiveTable.Create(
            new Seat(Hand: [card], Battlefield: ["Grizzly Bears", "Plains", "Plains", "Plains", "Plains"]),
            new Seat());
        var entering = t.In(t.Alice, ZoneType.Hand, card);
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        t.PreferTargets.Add(bears.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "Blue") : null;
        var granted = false;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain) return null;
            granted |= HasProtection(bears, "blue");
            HasProtection(bears, "white").Should().BeFalse();
            if (t.StackCount != 0 || entering.Zone != ZoneType.Hand) return null;
            return land ? new PlayLandCommand(entering.InstanceId) : LiveTable.Cast(entering);
        }, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        t.Prompts.Count(IsQuality).Should().Be(1);
        granted.Should().BeTrue();
    }

    [Fact]
    public async Task AnEntryTriggerWhoseTargetIsGoneAsksNothingAndTakesNoOther()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Midvast Protector"], Battlefield: ["Grizzly Bears", "Hill Giant", "Plains", "Plains", "Plains", "Plains"]),
            new Seat(Hand: ["Shock"], Battlefield: ["Mountain"]));
        var protector = (Permanent)t.In(t.Alice, ZoneType.Hand, "Midvast Protector");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var giant = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Hill Giant");
        var shock = t.In(t.Bob, ZoneType.Hand, "Shock");
        t.PreferTargets.Add(bears.InstanceId);

        await t.RunAsync(p => t.AliceTurn && t.IsMain && t.StackCount == 0 && protector.Zone == ZoneType.Hand
                ? LiveTable.Cast(protector) : null,
            p => protector.Zone == ZoneType.Battlefield && t.StackCount == 1 && shock.Zone == ZoneType.Hand
                ? LiveTable.Cast(shock) : null,
            maxTurns: 1);

        t.Problems.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Graveyard);
        t.Prompts.Should().NotContain(p => IsQuality(p));
        giant.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        protector.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task BraveTheElementsChoosesOnResolutionForEachWhiteCreature()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Brave the Elements"], Battlefield: ["Savannah Lions", "White Knight", "Grizzly Bears", "Plains"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var spell = t.In(t.Alice, ZoneType.Hand, "Brave the Elements");
        var lions = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Savannah Lions");
        var knight = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "White Knight");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var bolt = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(lions.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "Red") : null;
        var checkedGroup = false;

        await t.RunAsync(p =>
        {
            if (t.AliceTurn || !t.IsMain) return null;
            if (spell.Zone == ZoneType.Graveyard && HasProtection(lions, "red"))
            {
                HasProtection(knight, "red").Should().BeTrue();
                HasProtection(bears, "red").Should().BeFalse();
                checkedGroup = true;
            }
            return t.StackCount == 1 && bolt.Zone == ZoneType.Stack && spell.Zone == ZoneType.Hand
                ? LiveTable.Cast(spell) : null;
        }, _ => !t.AliceTurn && t.IsMain && t.StackCount == 0 && bolt.Zone == ZoneType.Hand ? LiveTable.Cast(bolt) : null,
        maxTurns: 2);

        t.Problems.Should().BeEmpty();
        t.Prompts.Count(IsQuality).Should().Be(1);
        checkedGroup.Should().BeTrue();
        lions.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ATargetGoneByResolutionAsksNothing()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Mother of Runes", "Grizzly Bears", "Hill Giant"], Hand: ["Shock"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain", "Mountain"]));
        var mother = t.In(t.Alice, ZoneType.Battlefield, "Mother of Runes");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var bolt = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(bears.InstanceId);
        var activated = false;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain) return null;
            if (t.StackCount == 0 && !activated && Offered(p, mother))
            {
                activated = true;
                return Activate(mother);
            }

            return null;
        }, p => activated && t.StackCount == 1 && bolt.Zone == ZoneType.Hand ? LiveTable.Cast(bolt) : null, maxTurns: 1);

        t.Problems.Should().BeEmpty();
        activated.Should().BeTrue();
        bears.Zone.Should().Be(ZoneType.Graveyard, "the Bolt resolved first");
        t.Prompts.Should().NotContain(p => IsQuality(p));
    }

    [Fact]
    [Validates("Mother of Runes", 1)]
    public async Task AMotherThatHasLeftStillLetsItsControllerChoose()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Mother of Runes", "Grizzly Bears"]),
            new Seat(Hand: ["Shock"], Battlefield: ["Mountain"]));
        var mother = t.In(t.Alice, ZoneType.Battlefield, "Mother of Runes");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var shock = t.In(t.Bob, ZoneType.Hand, "Shock");
        t.TargetOrder.Enqueue(bears.InstanceId);
        t.TargetOrder.Enqueue(mother.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "Red") : null;
        var activated = false;
        var granted = false;

        await t.RunAsync(p =>
        {
            granted |= HasProtection(bears, "red");
            if (!t.AliceTurn || !t.IsMain || activated || !Offered(p, mother)) return null;
            activated = true;
            return Activate(mother);
        }, p => activated && t.StackCount == 1 && shock.Zone == ZoneType.Hand ? LiveTable.Cast(shock) : null, maxTurns: 1);

        t.Problems.Should().BeEmpty();
        mother.Zone.Should().Be(ZoneType.Graveyard);
        AssertOffer(t, t.Alice.Id, "White", "Blue", "Black", "Red", "Green");
        granted.Should().BeTrue("CR 113.7a: the ability resolves without its source");
    }

    [Fact]
    public async Task TheChosenColorFallsOffTheCreaturesOwnAuraAndEndsInCleanup()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Holy Strength"], Battlefield: ["Mother of Runes", "Grizzly Bears", "Plains"]),
            new Seat(), new Seat(Battlefield: ["Grizzly Bears"]));
        var mother = t.In(t.Alice, ZoneType.Battlefield, "Mother of Runes");
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var aura = t.In(t.Alice, ZoneType.Hand, "Holy Strength");
        t.PreferTargets.Add(bears.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "White") : null;
        var fell = false;
        var activated = false;
        var expired = false;

        await t.RunAsync(p =>
        {
            if (t.AliceTurn && t.IsMain && t.StackCount == 0)
            {
                if (aura.Zone == ZoneType.Hand) return LiveTable.Cast(aura);
                if (!activated && aura.Zone == ZoneType.Battlefield && Offered(p, mother))
                {
                    activated = true;
                    return Activate(mother);
                }

                fell |= activated && aura.Zone == ZoneType.Graveyard && HasProtection(bears, "white");
            }

            expired |= activated && !t.AliceTurn && !HasProtection(bears, "white");
            return null;
        }, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        AssertOffer(t, t.Alice.Id, "White", "Blue", "Black", "Red", "Green");
        fell.Should().BeTrue("CR 704.5m: the white Aura can't stay on a creature with protection from white");
        expired.Should().BeTrue("the protection ends in cleanup");
    }

    [Fact]
    public async Task ApostlesBlessingOnAnArtifactChoosesArtifactsUntilEndOfTurn()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Apostle's Blessing"], Battlefield: ["Ornithopter", "Plains", "Plains"]),
            new Seat());
        var spell = t.In(t.Alice, ZoneType.Hand, "Apostle's Blessing");
        var thopter = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Ornithopter");
        t.PreferTargets.Add(thopter.InstanceId);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, "Artifacts") : null;
        var granted = false;
        var expired = false;

        await t.RunAsync(p =>
        {
            granted |= HasProtection(thopter, "artifacts");
            expired |= granted && !t.AliceTurn && !HasProtection(thopter, "artifacts");
            return t.AliceTurn && t.IsMain && t.StackCount == 0 && spell.Zone == ZoneType.Hand ? LiveTable.Cast(spell) : null;
        }, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        AssertOffer(t, t.Alice.Id, "White", "Blue", "Black", "Red", "Green", "Artifacts");
        granted.Should().BeTrue();
        expired.Should().BeTrue();
    }

    [Fact]
    public async Task ACopyOfBraveTheElementsChoosesItsOwnColor()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Brave the Elements", "Reverberate"], Battlefield: ["Savannah Lions", "Plains", "Mountain", "Mountain"]),
            new Seat(), new Seat());
        var brave = t.In(t.Alice, ZoneType.Hand, "Brave the Elements");
        var reverberate = t.In(t.Alice, ZoneType.Hand, "Reverberate");
        var lions = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Savannah Lions");
        var answers = new Queue<string>(["Blue", "Black"]);
        t.ChoiceAnswer = p => IsQuality(p) ? Pick(p, answers.Dequeue()) : null;
        var both = false;

        await t.RunAsync(p =>
        {
            both |= HasProtection(lions, "blue") && HasProtection(lions, "black");
            if (!t.AliceTurn || !t.IsMain) return null;
            if (brave.Zone == ZoneType.Hand && t.StackCount == 0) return LiveTable.Cast(brave);
            return brave.Zone == ZoneType.Stack && reverberate.Zone == ZoneType.Hand ? LiveTable.Cast(reverberate) : null;
        }, maxTurns: 1);

        t.Problems.Should().BeEmpty();
        t.Prompts.Count(IsQuality).Should().Be(2);
        t.Prompts.Where(IsQuality).Should().OnlyContain(p => p.PlayerId == t.Alice.Id);
        both.Should().BeTrue();
    }

    private static bool IsQuality(PromptDto p) => p.ChoiceView?.Kind == "PickOne"
        && p.Label?.Contains("protection", StringComparison.OrdinalIgnoreCase) == true;

    private static void AssertOffer(LiveTable t, Guid player, params string[] options)
    {
        var p = t.Prompts.Should().ContainSingle(p => IsQuality(p)).Subject;
        p.PlayerId.Should().Be(player);
        p.ChoiceOptions!.Select(c => c.Label).Should().Equal(options);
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
