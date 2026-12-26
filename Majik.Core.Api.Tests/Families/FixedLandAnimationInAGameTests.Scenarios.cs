using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedLandAnimationInAGameTests
{
    public static TheoryData<string> PlainReadings => new(new LandAnimationProof().PrintedReadings.Select(read => read.Parameters));

    [Theory]
    [MemberData(nameof(PlainReadings))]
    [ProvesFamily(LandFamily, Scenario.Baseline)]
    public Task EveryPlainReadingWorksInTheTypedFixture(string parameters) =>
        ProofRunner.For(new LandAnimationProof()).Baseline(new LineReading(LandAnimationFamily.FamilyName, parameters));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OnlyLandsWithAllTheirOtherLinesProvedAreAdmitted(int seats)
    {
        var refused = CardPlayability.RefusedIn(Lands.Select(land => land.Name), EmbeddedCardRepository.Shared, seats);
        refused.Select(r => r.Name).Should().BeEquivalentTo(
            ["Restless Reef", "Restless Vents", "Restless Vinestalk",
                "Cave of the Frost Dragon", "Mishra's Foundry", "Restless Cottage", "Restless Fortress", "Restless Ridgeline"]);
    }

    [Fact]
    public void WholeParagraphsRoundTripThroughOneReaderAndTheDefinitionWriter()
    {
        var plain = new LandAnimationFamily();
        var combat = new CombatRestrictionThisTurnFamily();
        var hits = FamilyCards.PoolLines().SelectMany(row => row.Lines
            .Where(line => plain.Read(row.Card, line.RecordText) is not null
                || line.Text.Contains(AnimateArtifactEffectFamily.LandSubject, StringComparison.Ordinal)
                    && combat.Read(row.Card, line.RecordText) is not null)
            .Select(line => (row.Card, Line: line.RecordText))).ToArray();
        hits.Select(hit => hit.Card.Name).Should().BeEquivalentTo(Lands.Select(land => land.Name));
        foreach (var (card, line) in hits)
        {
            var hasRider = card.Name == "Creeping Tar Pit";
            WholeLineFamily reader = hasRider ? combat : plain;
            WholeLineFamily other = hasRider ? plain : combat;
            var reading = Assert.IsType<LineReading>(reader.Read(card, line));
            other.Read(card, line).Should().BeNull(card.Name);
            reader.TryRender(reading).Should().Be(line);
            reader.Uncite(reader.Cite(reading), card).Should().Be(reading);
            var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(reader.Define(reading)!.Value));
            if (hasRider)
            {
                var sequence = Assert.IsType<EffectDef.Sequence>(frame.Effect);
                Assert.Collection(sequence.Steps, step => Assert.IsType<EffectDef.AnimateSelf>(step),
                    step => Assert.IsType<EffectDef.RestrictCombat>(step));
            }
            AbilitySource.PrintedLine(frame, out _).Should().Be(line);
            AbilitySource.Write(card.Name, 0, frame, AbilitySource.Writers).Call.Should().StartWith("Activated(");
        }
    }

    [Theory]
    [InlineData("{1}{U}{B}: Until end of turn, this land becomes a 3/2 blue and black Elemental creature.")]
    [InlineData("{1}{U}{B}: Until end of turn, this land becomes a 3/2 blue and black Elemental creature. It's still a land. Draw a card.")]
    [InlineData("{1}{U}{B}: Until end of turn, this land becomes a 3/2 blue and black Elemental creature. It's still a land. That creature can't be blocked this turn.")]
    [InlineData("{X}{U}{B}: Until end of turn, this land becomes a 3/2 blue and black Elemental creature. It's still a land.")]
    [InlineData("{1}{U}{B}: Until your next turn, this land becomes a 3/2 blue and black Elemental creature. It's still a land.")]
    public void BothReadersRejectANearMiss(string line)
    {
        var land = new CardEntity { Name = "Fixture", TypeLine = "Land", OracleText = line };
        new LandAnimationFamily().Read(land, line).Should().BeNull();
        new CombatRestrictionThisTurnFamily().Read(land, line).Should().BeNull();
    }

    [Fact]
    public void QuotedActivatedGrantsStayWithTheirExistingBinder()
    {
        const string name = "Wandering Fumarole";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var text = PrintedLines.Of(row).Single(line => line.Text.Contains(AnimateArtifactEffectFamily.LandSubject, StringComparison.Ordinal)).Text;
        new LandAnimationFamily().Read(row, text).Should().BeNull();
        new CombatRestrictionThisTurnFamily().Read(row, text).Should().BeNull();
        using var game = new TestGame();
        game.Place(game.Alice, name).Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which.Definition.Should().BeNull();
    }

    [Fact]
    [ProvesFamily(LandFamily, Scenario.ControlChange)]
    [ProvesFamily(CombatFamily, Scenario.ControlChange, Partition = LandCombat)]
    public async Task AStolenLandUsesItsNewControllerAndRetainsItsAnimationIfItChangesHandsAgain()
    {
        foreach (var expected in Lands)
        {
            using var game = new TestGame(carol: new());
            var source = ScenarioKit.Steal(game, game.Alice, game.Carol, expected.Name);
            source.Owner.Should().Be(game.Alice);
            await Activate(game, source, expected.Cost);
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            await game.ResolveAsync();

            source.Controller.Should().Be(game.Bob);
            AssertAnimated(game, source, expected);
            CombatDeclarationRules.EligibleAttackers(game.Bob, game.Players, game.Services.Effects).Should().NotContain(source);
            game.Players.Should().OnlyContain(player => player.ManaPool.IsEmpty);
        }
    }

    [Fact]
    [ProvesFamily(LandFamily, Scenario.Copy)]
    [ProvesFamily(CombatFamily, Scenario.Copy, Partition = LandCombat)]
    public async Task ATokenCopiesThePrintedLandAndCanAnimateIndependently()
    {
        foreach (var expected in Lands)
        {
            using var game = new TestGame();
            var source = (Permanent)game.Place(game.Alice, expected.Name);
            await Activate(game, source, expected.Cost);
            await game.ResolveAsync();
            var copy = TokenFactory.CreateCopies(source, game.Bob, 1, game.Services.Zones).Single();
            AssertReverted(game, copy, expected);
            copy.Abilities.OfType<IManaAbility>().Should().HaveCount(expected.Mana.Length);
            await Activate(game, copy, expected.Cost);
            await game.ResolveAsync();
            AssertAnimated(game, copy, expected);
            AssertAnimated(game, source, expected);
        }
    }

    [Theory]
    [InlineData("Creeping Tar Pit", true)]
    [InlineData("Frostwalk Bastion", false)]
    [ProvesFamily(LandFamily, Scenario.LastKnownInformation)]
    [ProvesFamily(CombatFamily, Scenario.LastKnownInformation, Partition = LandCombat)]
    public async Task ASourceGoneOrBlinkedBeforeResolutionDoesNotAnimate(string name, bool blink)
    {
        using var game = new TestGame();
        var expected = Lands.Single(land => land.Name == name);
        var source = (Permanent)game.Place(game.Alice, name);
        await Activate(game, source, expected.Cost);
        var old = source.Ref;
        if (blink)
        {
            var forest = game.Place(game.Alice, "Forest");
            game.Script(game.Alice).QueueTargets([source, forest]);
            await ScenarioKit.Cast(game, game.Alice, "Ghostly Flicker", "{2}{U}");
        }
        else
        {
            ScenarioKit.Leave(game, source);
        }
        await game.ResolveAsync();
        source.Ref.Should().NotBe(old);
        source.Zone.Should().Be(blink ? ZoneType.Battlefield : ZoneType.Graveyard);
        AssertReverted(game, source, expected);
    }

    [Fact]
    public async Task ASecondAnimationUsesNewTimestampsAndTheLandCanTapForMana()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var expected = Lands.Single(land => land.Name == "Celestial Colonnade");
        var source = (Permanent)game.Place(game.Alice, expected.Name);
        var effects = game.Services.Effects;
        effects.Register(TypeEffects.AddType(source, CardType.Enchantment));
        effects.Register(TypeEffects.AddSubtype(source, CardSubtype.Island));
        await Activate(game, source, expected.Cost);
        await game.ResolveAsync();

        effects.Register(TypeEffects.Animation(source, [CardSubtype.Golem], replaceCreatureSubtypes: true));
        effects.Register(ColorEffects.BecomesColors(source, [ManaColor.Red]));
        effects.Register(PtEffects.AnimatedBasePt(source, 1, 2));
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Golem).Should().BeTrue();
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((1, 2));
        await Activate(game, source, expected.Cost);
        // The loss applies to the first grant. The activation on the stack still resolves (CR 113.7a).
        effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        source.HasEffectiveKeyword("Flying").Should().BeFalse();
        await game.ResolveAsync();
        AssertAnimated(game, source, expected);
        CurrentCharacteristics.HasType(source, CardType.Enchantment).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Island).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Golem).Should().BeTrue("\"still a land\" keeps all prior subtypes (CR 205.1b)");
        await game.RunTurnAsync(game.Alice);

        await Activate(game, source, expected.Cost);
        await game.ResolveAsync();
        var ability = source.Abilities.OfType<ManaAbility>().First();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ability.ManaGenerated));
        source.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData("Celestial Colonnade", 20, 16)]
    [InlineData("Lumbering Falls", 20, 17)]
    [InlineData("Needle Spires", 20, 16)]
    [InlineData("Shambling Vent", 22, 18)]
    public async Task GrantedKeywordsApplyInActualCombat(string name, int ourLife, int theirLife)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var expected = Lands.Single(land => land.Name == name);
        var source = (Permanent)game.Place(game.Alice, name);
        await Activate(game, source, expected.Cost);
        await game.ResolveAsync();

        if (name == "Celestial Colonnade")
        {
            var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
            CombatRestrictionGames.Offered(game, blocker, source).Should().BeFalse();
        }
        if (name == "Lumbering Falls")
        {
            TargetEvaluator.Candidates(TargetSpec.CreaturePermanent, game.Context(game.Bob), new TargetChooser(game.Bob))
                .Should().NotContain(source);
            TargetEvaluator.Candidates(TargetSpec.CreaturePermanent, game.Context(game.Alice), new TargetChooser(game.Alice))
                .Should().Contain(source);
        }

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        source.IsTapped.Should().Be(name != "Celestial Colonnade");
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((ourLife, theirLife));
    }

    [Theory]
    [InlineData("Hissing Quagmire", "Hill Giant", false)]
    [InlineData("Stirring Wildwood", "Wind Drake", true)]
    public async Task DeathtouchAndReachWorkWhenTheLandBlocks(string name, string attackerName, bool landSurvives)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, name);
        var attacker = (Permanent)game.Place(game.Bob, attackerName);
        await Activate(game, source, Lands.Single(land => land.Name == name).Cost);
        await game.ResolveAsync();
        CombatRestrictionGames.Offered(game, source, attacker).Should().BeTrue();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(source, attacker)]));
        await game.RunTurnAsync(game.Bob);
        attacker.Zone.Should().Be(ZoneType.Graveyard);
        source.Zone.Should().Be(landSurvives ? ZoneType.Battlefield : ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
    }
}
