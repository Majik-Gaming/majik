using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatRestrictionProof
{
    internal static bool SpellOrBeside(LineReading node) => node.Parameters.Split(';', 2)[0]
        is CombatRestrictionThisTurnFamily.SpellPartition or CombatRestrictionThisTurnFamily.BesidePartition;

    private static bool Activated(LineReading node) => node.Parameters.StartsWith("beside;activated;", StringComparison.Ordinal);

    private CardEntity SpellOrBesideHost(LineReading node)
    {
        var type = Activated(node) ? "Creature" : "Instant";
        var text = Family.TryRender(node)!;
        var name = node.Self ?? node.Rest ?? "Restriction fixture";
        return node.Rest is { } face
            ? new CardEntity
            {
                Name = $"Other face // {face}", TypeLine = $"Creature // {type}",
                Faces = [new("Other face", TypeLine: "Creature"), new(face, TypeLine: type, OracleText: text[(face.Length + 2)..])],
            }
            : new CardEntity { Name = name, TypeLine = type, OracleText = text,
                ManaCost = text.StartsWith("X target ", StringComparison.Ordinal) ? "{X}" : null };
    }

    private async Task PlaySpellOrBeside(LineReading node, Scene scene, bool omitted)
    {
        var original = (LineReading)scene.Facts["original"]!;
        if (node.Self != original.Self || node.Rest != original.Rest)
            throw new NotSupportedException("The source and face must match the original reading.");
        var text = original.Parameters.Split(';')[^1];
        var you = scene.You;
        var game = scene.Game;
        var self = Activated(original) && !text.Contains("target ", StringComparison.OrdinalIgnoreCase);
        // A creature within any printed power cap, with enough toughness to survive the damage cases.
        var target = (Permanent)game.Place(you, "Horned Turtle");
        var subject = target;
        var bystander = (Permanent)game.Place(you, "Hill Giant");
        scene.Facts["bystander"] = bystander;
        if (Activated(original))
        {
            var builder = CardDefinition.Creature("Restriction fixture", "{1}", 4, 4);
            if (!omitted) builder.WithAbility(Family.Define(node)!.Value[0]);
            var source = game.Place(you, (Permanent)DefinitionBuild.Build(builder, you));
            source.ClearSummoningSickness();
            if (self) subject = source;
            var costs = text[..text.IndexOf(':')];
            CombatRestrictionGames.Fodder(game, you, costs);
            if (costs.EndsWith("Sacrifice a creature or enchantment", StringComparison.Ordinal))
                game.Place(you, "Grizzly Bears");
            CombatRestrictionGames.PayMana(game, you, costs);
            scene.Facts["beforePt"] = (subject.GetEffectivePower(), subject.GetEffectiveToughness());
            if (!omitted)
                (await game.ActivateAsync(you, source.Abilities.OfType<ActivatedAbility>().Single(), self ? [] : [target])).Should().BeTrue();
        }
        else
        {
            scene.Facts["beforePt"] = (subject.GetEffectivePower(), subject.GetEffectiveToughness());
            if (omitted)
            {
                scene.Facts["subject"] = subject;
                return;
            }
            var spec = Family.DefineSpell(node)!;
            var counted = text.StartsWith("X target ", StringComparison.Ordinal);
            var builder = CardDefinition.Instant("Restriction fixture", counted ? "{X}" : "{1}").WithSpell(spec);
            var spell = game.Place(you, (Card)DefinitionBuild.Build(builder, you), ZoneType.Hand);
            if (counted)
            {
                var second = (Permanent)game.Place(you, "Grizzly Bears");
                scene.Facts["second"] = second;
                game.AddMana(you, "CC");
                game.Script(you).QueueX(2);
                game.Script(you).QueueTargets([target, second]);
                (await game.CastAsync(you, spell)).Should().BeTrue();
            }
            else
            {
                game.AddMana(you, "C");
                (await game.CastAsync(you, spell, target)).Should().BeTrue();
            }
        }

        scene.Facts["subject"] = subject;
        await game.ResolveAsync();
    }

    private static void CheckSpellOrBeside(LineReading node, Scene scene)
    {
        var text = node.Parameters.Split(';')[^1];
        var subject = (Permanent)scene.Facts["subject"]!;
        var bystander = (Permanent)scene.Facts["bystander"]!;
        var effects = scene.Game.Services.Effects;
        foreach (var verb in new[] { "can't block", "can't be blocked", "can't attack or block" })
        foreach (var restriction in Restrictions(verb))
            if (text.Contains(verb + " this turn.", StringComparison.Ordinal))
            {
                effects.HasRestriction(subject, restriction).Should().BeTrue(text);
                if (scene.Facts.TryGetValue("second", out var second))
                    effects.HasRestriction((Permanent)second!, restriction).Should().BeTrue(text);
                effects.HasRestriction(bystander, restriction).Should().BeFalse(text);
            }

        var (power, toughness) = ((int, int))scene.Facts["beforePt"]!;
        if (Regex.Match(text, @" gets? ([+-]\d+)/([+-]\d+) until end of turn") is { Success: true } pump)
            (subject.GetEffectivePower(), subject.GetEffectiveToughness())
                .Should().Be((power + int.Parse(pump.Groups[1].Value), toughness + int.Parse(pump.Groups[2].Value)));
        if (Regex.Match(text, @" gains? (\w+) until end of turn") is { Success: true } grant)
            CombatAbilities.HasKeyword(subject, grant.Groups[1].Value).Should().BeTrue(text);
        if (Regex.Match(text, @" deals (\d+) damage to ") is { Success: true } damage)
            subject.MarkedDamage.Should().Be(int.Parse(damage.Groups[1].Value), text);
        if (text.Contains("+1/+1 counter", StringComparison.Ordinal))
            subject.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(text.Contains("two +1/+1", StringComparison.Ordinal) ? 2 : 1);
        if (text.Contains("-1/-1 counter", StringComparison.Ordinal))
            subject.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
    }
}

public sealed partial class CombatRestrictionProofTests
{
    private const string Spell = CombatRestrictionThisTurnFamily.SpellPartition;
    private const string Beside = CombatRestrictionThisTurnFamily.BesidePartition;

    private static bool IsHasteAndUnblockableActivation(FoundLine line) =>
        line.Parameters.StartsWith("beside;activated;", StringComparison.Ordinal)
        && line.Text.EndsWith("gains haste until end of turn and can't be blocked this turn.", StringComparison.Ordinal);

    private static async Task PlayHasteAndUnblockableActivation(string name, IReadOnlyList<FoundLine> lines)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var table = Table.Of(game);
        var you = table.You;
        game.SetTurn(you);
        var source = table.Arrive(name);
        var target = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
        var blocker = (Permanent)game.Place(table.Foe, "Hill Giant");
        var line = Assert.Single(lines, IsHasteAndUnblockableActivation);
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability.Label == line.Text);
        Assert.False(CombatAbilities.HasHaste(target));
        Assert.True(CombatRestrictionGames.Offered(game, blocker, target));

        CombatRestrictionGames.PayMana(game, you, line.Text[..line.Text.IndexOf(':')]);
        Assert.True(await game.ActivateAsync(you, activation, [target]));
        await game.ResolveAsync();

        Assert.True(CombatAbilities.HasHaste(target));
        Assert.False(CombatRestrictionGames.Offered(game, blocker, target));
        await game.RunTurnAsync(you);
        Assert.False(CombatAbilities.HasHaste(target));
        Assert.True(CombatRestrictionGames.Offered(game, blocker, target));
    }

    private static bool PlaysReboundPump(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) is { } row
        && ReboundKeywordProofTests.HasPrintedRebound(row)
        && Family.LinesOf(name).Any(line => line.Parameters.StartsWith("beside;spell;Target creature gets +", StringComparison.Ordinal));

    private static Task ReboundPump(string name, IReadOnlyList<FoundLine> lines)
    {
        var text = Assert.Single(lines).Text;
        var amount = Regex.Match(text, @"^Target creature gets \+(\d+)/\+0 until end of turn and can't be blocked this turn\.$");
        Assert.True(amount.Success, text);
        return ReboundKeywordInAGameTests.PlayPump(name,
            int.Parse(amount.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    public static TheoryData<string> ReboundPumps() => [.. Family.PlayedCards().Where(PlaysReboundPump)];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(ReboundPumps))]
    public async Task ReboundPumpsChooseAFreshTargetAtUpkeep(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var table = TestGame.AtLeastSeats(seats);
            await ReboundPump(name, Family.LinesOf(name));
        }
    }

    private static readonly string[] SpellRows =
    [
        "row:f438deb8a737", "row:11919ef17019", "row:fe2c52049fed", "row:703bf5360ea9", "row:c3b625f83dff",
        "row:bbaaf56fc0db", "row:de089fa21291", "row:76297aab62bf", "row:7009e7af43d9", "row:653e5f22aee0",
        "row:1e2461c74ab4", "row:0002100a4c01", "row:7ab4d9fa88d5", "row:1b0680afd725", "row:1091428677b7",
        "row:6dfac0479740", "row:e7099c970ddf", "row:d925edc44303", "row:6680585a2907", "row:c16d6777cab2",
        "row:07bd9bd4851d", "row:96a92d5176e6", "row:f2f8df92e05a", "row:d6fedb1af51a",
    ];

    [Fact]
    public void SpellAndBesideRowsRoundTripThroughTheirOwnFaces()
    {
        var lines = FamilyCards.PoolLines().SelectMany(card => card.Lines
            .Select(line => (card.Card, Line: line, Reading: Family.Read(card.Card, line.RecordText))))
            .Where(l => l.Reading is not null && CombatRestrictionProof.SpellOrBeside(l.Reading)).ToArray();
        var rows = lines.SelectMany(l => RowNormaliser.Rows(l.Line, [l.Card.Name]))
            .Select(row => "row:" + RowNormaliser.RowId(row.Row)).Distinct().ToArray();
        output.WriteLine($"{lines.Length} paragraphs, {rows.Length} rows");
        rows.Should().BeEquivalentTo(SpellRows);
        foreach (var (card, line, reading) in lines)
        {
            Family.TryRender(reading!).Should().Be(line.RecordText, card.Name);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
        }
    }

    public static TheoryData<string, string?, string?> SpellReadings
    {
        get
        {
            var cases = new TheoryData<string, string?, string?>();
            foreach (var reading in Proof.PoolReadings.Where(CombatRestrictionProof.SpellOrBeside))
                cases.Add(reading.Parameters, reading.Self, reading.Rest);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(SpellReadings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Beside)]
    public Task EverySpellAndBesideReadingRuns(string parameters, string? self, string? face) =>
        ProofRunner.For(Proof).Baseline(new LineReading(Family.Name, parameters, self, face));

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Beside)]
    public Task EachNewCardUnderAnotherController() => PlayNewCards(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Beside)]
    public Task EachNewCardAtThreeSeats() => PlayNewCards(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Beside)]
    public Task EachNewCardCopied() => PlayNewCards(Variant.Copy);

    /// <summary>The animation rider and the beside lines both hold two instructions: each line has one reader, and a
    /// card built by name installs its line once.</summary>
    [Fact]
    public void EachTwoPartLineHasOneReaderAndOneInstalledActivation()
    {
        var twoPart = FamilyCards.PoolLines().SelectMany(card => card.Lines
            .Select(line => (card.Card, Line: line, Reading: Family.Read(card.Card, line.RecordText))))
            .Where(l => l.Reading is not null && Proof.PartitionOf(l.Reading) is Beside
                or CombatRestrictionThisTurnFamily.AnimationPartition or CombatRestrictionThisTurnFamily.LandAnimationPartition)
            .ToArray();
        twoPart.Select(l => l.Card.Name).Should().Contain(["Dimir Keyrune", "Creeping Tar Pit", .. CombatRestrictionSpellsInAGameTests.Activations]);
        foreach (var (card, line, reading) in twoPart)
        {
            FamilyRegistry.LineFamilies.Where(family => family.Read(card, line.RecordText) is not null)
                .Should().ContainSingle(line.RecordText).Which.Should().BeOfType<CombatRestrictionThisTurnFamily>();
            var animation = Proof.PartitionOf(reading!) is CombatRestrictionThisTurnFamily.AnimationPartition
                or CombatRestrictionThisTurnFamily.LandAnimationPartition;
            var effect = Family.DefineSpell(reading!)?.Effect ?? ((ActivatedAbilityDef)Family.Define(reading!)!.Value.Single()).Effect;
            (((EffectDef.Sequence)effect).Steps[0] is EffectDef.AnimateSelf).Should().Be(animation, line.RecordText);
        }

        using var game = new TestGame();
        foreach (var name in CombatRestrictionSpellsInAGameTests.Activations.Concat(["Dimir Keyrune", "Creeping Tar Pit"]))
            game.Place(game.Alice, name).Abilities.OfType<ActivatedAbility>()
                .Should().ContainSingle(name);
    }

    private static async Task PlayNewCards(Variant variant)
    {
        foreach (var name in CombatRestrictionSpellsInAGameTests.Spells.Concat(CombatRestrictionSpellsInAGameTests.Activations))
            await CombatRestrictionSpellsInAGameTests.Play(name, variant);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Beside)]
    public async Task NewPartitionsRecheckTheirTargetsOnResolution()
    {
        var game = new CombatRestrictionSpellsInAGameTests();
        await game.CountedTargetsAllowNoneAndKeepOnlyTheLegalPick(2, true);
        await game.TaigamsStrikeAppliesBothPartsToOneObjectAndBothExpire(true);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Beside)]
    public async Task NewPartitionsResolveWithReplacements()
    {
        using (var game = new TestGame())
        {
            await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.GraveyardReplacement);
            var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            var spell = await ScenarioKit.Cast(game, game.Alice, "Off Balance", "W", target);
            await game.ResolveAsync();
            spell.Zone.Should().Be(ZoneType.Exile);
            game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock).Should().BeTrue("CR 608.2n, 614.6");
        }
        await new CombatRestrictionSpellsInAGameTests().CounterReplacementDoesNotGateTheRestriction("Solemnity", 0);
    }
}
