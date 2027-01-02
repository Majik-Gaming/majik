using System.Reflection;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests for the shared target-spec writer")]
public sealed class TargetSpecSourceTests
{
    [Fact]
    public void ACreatureInAnyGraveyardIsAcceptedAtTheReanimationAurasTargetSlot()
    {
        var target = new TargetSpec(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Is(CardType.Creature)),
            1, 1, TargetRules.None) { Description = ReanimationAuraFamily.ReturnTarget };
        var targets = Seq.Of(target);
        var when = new TriggerDef.EntersSelf();
        var reanimate = new TriggeredAbilityDef(when, new EffectDef.ReanimateAndAttach(TargetSlot: 0), targets);
        Assert.Same(target, reanimate.Targets[0]);

        EffectDef[] unrelated =
        [
            new EffectDef.ReturnCardFromGraveyard(0),
            new EffectDef.ReturnFromGraveyard(new Affected.Target(0), new ReturnTo.Battlefield()),
            new EffectDef.Exile(new Affected.Target(0)),
            new EffectDef.ReanimateAndAttach(TargetSlot: 1),
        ];
        Assert.All(unrelated, effect => Assert.Throws<ArgumentException>(
            () => new TriggeredAbilityDef(when, effect, targets)));
    }

    [Fact]
    public void StackAbilityTargetsRoundTripAsTypedKinds()
    {
        (string Words, StackObjectKind Kind)[] shapes =
        [
            ("target activated ability", StackObjectKind.Activated),
            ("target activated or triggered ability", StackObjectKind.Ability),
            ("target spell, activated ability, or triggered ability", StackObjectKind.Any),
        ];
        var specs = new List<TargetSpec>();
        foreach (var (words, kind) in shapes)
        {
            var spec = StackTargetPhrase.Read(words)!;
            spec.Filter.Should().Be(new StackObjectSelector(kind));
            StackTargetPhrase.Print(spec).Should().Be(words);
            StackTargetPhrase.ReadSpell(words).Should().BeNull();
            ReturnSpellToHandPhrase.Write(spec).Should().BeNull();
            TargetSpecSource.TryWrite(spec with { Description = "target spell" }).Should().BeNull();
            specs.Add(spec);
        }

        DefinitionTargets.RefuseRuntimeBound(Seq.Of(specs.ToArray()));
        Compile(specs.Select(spec => TargetSpecSource.TryWrite(spec)!).ToArray(), []).Should().Equal(specs);
    }

    [Theory]
    [InlineData("target activated ability from an artifact source")]
    [InlineData("target activated or triggered ability you don't control")]
    [InlineData("target activated ability, triggered ability, or legendary spell")]
    [InlineData("target triggered ability")]
    [InlineData("target mana ability")]
    public void TheStackReaderRefusesUnprovedAbilityShapes(string words) =>
        StackTargetPhrase.Read(words).Should().BeNull();

    [Fact]
    public void CompiledSourceReconstructsEveryWritableFilteredEntrySpec()
    {
        var reader = new PutCountersOnTargetFamily();
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var specs = pool.Where(card => PutCountersOnTargetFamily.MayRead(card.OracleText ?? "")
                || card.Faces.Any(face => PutCountersOnTargetFamily.MayRead(face.OracleText ?? "")))
            .SelectMany(card => PrintedLines.Of(card).Select(line => reader.Read(card, line.RecordText)))
            .OfType<LineReading>()
            .Select(read => PutCountersOnTargetFamily.Frame(read)!.Targets[0])
            .Concat(new[] { "target non-Human creature", "target creature or Vehicle you control",
                "target blocking creature", "target attacking or blocking creature" }.Select(Read))
            .Distinct()
            .Where(spec => !spec.Description.EndsWith("without flying", StringComparison.Ordinal))
            .ToArray();
        specs.Should().HaveCountGreaterThan(10);
        var sources = specs.Select(TargetSpecSource.TryWrite).ToArray();
        sources.Should().NotContainNulls();
        sources.Should().OnlyContain(source => !source!.Contains('"', StringComparison.Ordinal));

        Compile(sources!, []).Should().Equal(specs);
    }

    [Fact]
    public void CompiledSourceReconstructsTheControlledCreatureWithoutFlyingFilter()
    {
        var spec = Read("target creature you control without flying");
        var source = TargetSpecSource.TryWrite(spec)!;
        source.Should().Contain("ObjectFilter.YouControl").And.Contain("!ObjectFilter.HasKeyword(\"flying\")");
        Compile([source], TargetSpecSource.NamespacesOf(source)).Should().Equal(spec);
    }

    // The terms of the static group selectors are spelled for a target too: its writer must ask for their namespaces.
    [Theory]
    [InlineData("target blue creature", "Majik.Core.ValueObjects")]
    [InlineData("target creature with a +1/+1 counter on it", "Majik.Core.Counters")]
    public void AWrittenFilterNamesTheNamespacesOfItsTerms(string phrase, string needed)
    {
        var spec = Read(phrase);
        var source = TargetSpecSource.TryWrite(spec)!;
        var namespaces = TargetSpecSource.NamespacesOf(source).ToArray();
        namespaces.Should().Equal(needed);
        Compile([source], namespaces).Should().Equal(spec);

        var when = new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
            new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1), Seq.Of(spec));
        var call = ((IAbilitySourceWriter)new PutCountersOnTargetFamily()).TryWriteAbility(when, "Fixture")!.Value;
        call.Namespaces.Should().Contain(namespaces);
        var turn = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), Seq.Of(spec),
            new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotBlock)), TimingDef.AnyTime);
        ((IAbilitySourceWriter)new CombatRestrictionThisTurnFamily()).TryWriteAbility(turn, "Fixture")!.Value
            .Namespaces.Should().Contain(namespaces);
    }

    [Fact]
    public void TriggeringPlayerTargetsRoundTripWithoutCapturingAPlayer()
    {
        TargetSpec[] targets = [TargetSpec.ArtifactThatOpponentControls, TargetSpec.PlaneswalkerThatPlayerControls];
        DefinitionTargets.RefuseRuntimeBound(Seq.Of(targets));
        Compile(targets.Select(t => TargetSpecSource.TryWrite(t)!).ToArray(), []).Should().Equal(targets);
        foreach (var target in targets)
        {
            TargetSpecSource.TryWrite(target.UpTo(1)).Should().BeNull();
            TargetSpecSource.TryWrite(target with { Description = "target creature" }).Should().BeNull();
        }
    }

    [Fact]
    public void TheCastManaValueTargetWritesOnlyTheSupportedShape()
    {
        var spec = TargetSpec.OpposingNonlandPermanentWithinCastManaValue;
        DefinitionTargets.RefuseRuntimeBound(Seq.Of(spec));
        var source = TargetSpecSource.TryWrite(spec);
        source.Should().NotBeNull();
        Compile([source!], []).Should().Equal(spec);
        TargetSpecSource.TryWrite(spec.Exactly(1)).Should().BeNull();
        TargetSpecSource.TryWrite(spec.Another()).Should().BeNull();
    }

    [Theory]
    [InlineData(ZoneType.Battlefield, null, false, "target nonland permanent with mana value X")]
    [InlineData(ZoneType.Graveyard, false, true, "target creature card with mana value X or less from your graveyard")]
    [InlineData(ZoneType.Graveyard, true, false, "target creature card with mana value X or greater from a graveyard")]
    public void AnnouncedXTargetsRoundTripThroughTheWriter(ZoneType zone, bool? atLeast, bool owned, string wording)
    {
        var filter = ObjectFilter.Is(CardType.Creature);
        var basis = zone == ZoneType.Battlefield ? Selector.Permanents(!ObjectFilter.Is(CardType.Land))
            : Selector.CardsIn(zone, owned ? ObjectFilter.OwnedByYou & filter : filter);
        var spec = new TargetSpec(basis.WithAnnouncedManaValue(atLeast), 1, 1, TargetRules.None) { Description = wording };
        DefinitionTargets.RefuseRuntimeBound(Seq.Of(spec));

        Grammar.Engine.Start().Render(NodeKind.Filter, spec).Should().Be(wording);
        var source = TargetSpecSource.TryWrite(spec);
        source.Should().NotBeNull();
        Compile([source!], TargetSpecSource.NamespacesOf(source!)).Should().Equal(spec);
        TargetSpecSource.TryWrite(spec with { Description = "target creature" }).Should().BeNull();
    }

    [Fact]
    public void AnAnnouncedXTargetPreservesPluralControllerWording()
    {
        var basis = Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls);
        var spec = new TargetSpec(basis.WithAnnouncedManaValue(atLeast: false), 2, 2, TargetRules.None)
        {
            Description = "two target creatures your opponents control with mana value X or less",
        };

        var source = TargetSpecSource.TryWrite(spec);
        source.Should().NotBeNull();
        Compile([source!], []).Should().Equal(spec);
    }

    // CR 115.1a: every wording the reader takes is a filter whose words and C# give the same filter again.
    [Fact]
    public void ASpellOnTheStackIsWrittenFromItsFilter()
    {
        string[] before = ["", "blue ", "red or green ", "multicolored ", "colorless ", "legendary ", "nonblack ", "nonartifact "];
        string[] types = ["", "creature ", "noncreature ", "instant or sorcery ", "artifact, creature, or planeswalker "];
        string[] after = ["", " with mana value 3", " with mana value 2 or less", " with mana value 4 or greater", " with mana value X",
            " with mana value X or less", " with mana value X or greater", " you don't control", " with mana value 1 or less you don't control"];
        var phrases = (from b in before from t in types from a in after select $"target {b}{t}spell{a}").ToArray();
        var specs = phrases.Select(phrase => StackTargetPhrase.Read(phrase)!).ToArray();

        specs.Should().NotContainNulls().And.OnlyHaveUniqueItems();
        specs.Select(StackTargetPhrase.Print).Should().Equal(phrases);
        specs.Should().OnlyContain(spec => spec.Filter is SpellSelector);
        DefinitionTargets.RefuseRuntimeBound(Seq.Of(specs));
        Compile(specs.Select(spec => TargetSpecSource.TryWrite(spec)!).ToArray(), ["Majik.Core.ValueObjects"]).Should().Equal(specs);
    }

    [Theory]
    [InlineData("target spell unless its controller pays {1}")]
    [InlineData("target Spirit or Arcane spell")]
    [InlineData("target spell that targets a creature")]
    [InlineData("target spell with mana value 02")]
    [InlineData("target spell with mana value 99999999999")]
    [InlineData("target activated ability")]
    [InlineData("target creature")]
    public void AWordingWithNoTermIsNoSpellTarget(string phrase) => StackTargetPhrase.ReadSpell(phrase).Should().BeNull();

    [Fact]
    public void ASpellIsNotDescribedByWhatOnlyAPermanentHas()
    {
        var tapped = () => Selector.Spells(ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Creature) & ObjectFilter.Tapped);
        tapped.Should().Throw<ArgumentException>();
        var spell = StackTargetPhrase.Read("target creature spell")!;
        TargetSpecSource.TryWrite(spell.UpTo(1)).Should().BeNull();
        TargetSpecSource.TryWrite(spell with { Description = "target spell" }).Should().BeNull();
    }

    private static TargetSpec[] Compile(IReadOnlyList<string> sources, IEnumerable<string> namespaces)
    {
        var tree = CSharpSyntaxTree.ParseText(string.Concat(namespaces.Select(n => $"using {n};\n")) + """
            using Majik.Core.Cards.Types;
            using Majik.Core.CardText.Families;
            using Majik.Core.Targeting;
            public static class Rebuilt
            {
                public static TargetSpec[] Specs() => new TargetSpec[]
                {
            """ + string.Join(",\n", sources) + "} ; }");
        var references = new[] { typeof(object).Assembly.Location, typeof(TargetSpec).Assembly.Location,
            Assembly.Load("System.Runtime").Location }.Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("Majik.Core.Tests", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        result.Success.Should().BeTrue(string.Join("\n", result.Diagnostics));
        return (TargetSpec[])Assembly.Load(image.ToArray()).GetType("Rebuilt")!.GetMethod("Specs")!.Invoke(null, null)!;
    }

    [Theory]
    [InlineData("X target artifacts")]
    [InlineData("X target creatures")]
    [InlineData("X target lands")]
    [InlineData("X target nonland permanents")]
    [InlineData("X target noncreature artifacts")]
    public void ExactXTargetsRoundTripThroughTheWriter(string wording)
    {
        // A reader without games for the count is not given it.
        Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, new Phrase(wording)).Should().BeNull();
        var spec = Read(new Phrase(wording) { ExactX = true });
        spec.CountIsX.Should().BeTrue();
        Grammar.Engine.Start().Render(NodeKind.Filter, spec).Should().Be(wording);
        var source = TargetSpecSource.TryWrite(spec);
        source.Should().Contain(".ExactlyX()");
        Compile([source!], []).Should().Equal(spec);

        var conflicting = spec with { MaximumQuantity = QuantityDef.AnnouncedX };
        TargetSpecSource.TryWrite(conflicting).Should().BeNull();
        var validate = () => DefinitionTargets.RefuseRuntimeBound(Seq.Of(conflicting));
        validate.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AnUnsupportedFilterHasNoSource() =>
        TargetSpecSource.TryWrite(Read("target creature that's attacking alone")).Should().BeNull();

    private static TargetSpec Read(string phrase) => Read(new Phrase(phrase));

    private static TargetSpec Read(Phrase phrase) =>
        Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, phrase)
        ?? throw new InvalidOperationException($"The target grammar did not read {phrase.Text}.");
}
