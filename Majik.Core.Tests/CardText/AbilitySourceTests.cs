using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6076 — the one writer of an ability: exactly one family claims each ability, two claimants and no claimant are
/// faults that name their families, and a miss leaves no trace in the file. The candidates are local fixtures; the
/// registry of the engine is never changed.
/// </summary>
[Trait("NotAGuard", "unit tests of the resolver over writers of their own; the guard over the pool is ReaderGuardTests")]
public sealed class AbilitySourceTests
{
    private sealed class Claimant(Func<AbilityDef, AbilitySourceCall?> write) : IAbilitySourceWriter
    {
        public int Asked { get; private set; }

        public AbilitySourceCall? TryWriteAbility(AbilityDef ability, string cardName)
        {
            Asked++;
            return write(ability);
        }
    }

    private sealed class FixtureFamilyA;

    private sealed class FixtureFamilyB;

    private sealed class FixtureFamilyC;

    private static readonly AbilityDef Marker = new AbilityDef.Keyword("Flying");

    private static AbilitySource.Candidate Candidate(string id, Type type, Func<AbilityDef, AbilitySourceCall?> write) =>
        new(id, type, new Claimant(write));

    private static AbilitySource.Candidate Decoy(string id, Type type) => Candidate(id, type, _ => null);

    private static AbilitySource.Candidate WritesMarker(string id, Type type, string call = "WithKeyword(\"Flying\")") =>
        Candidate(id, type, a => a is AbilityDef.Keyword ? new AbilitySourceCall(call) : null);

    private static AbilitySourceCall Write(AbilityDef ability, params AbilitySource.Candidate[] candidates) =>
        AbilitySource.Write("Zz Fixture", 0, ability, candidates);

    [Fact]
    public void TheOneWriterThatClaimsTheAbility_IsTheOneThatWrites_WhateverTheDecoysAroundIt()
    {
        var decoyA = Decoy("line.a", typeof(FixtureFamilyA));
        var decoyC = Decoy("line.c", typeof(FixtureFamilyC));
        var winner = WritesMarker("line.b", typeof(FixtureFamilyB));

        Write(Marker, decoyA, winner, decoyC).Call.Should().Be("WithKeyword(\"Flying\")");
        Write(Marker, winner, decoyA, decoyC).Call.Should().Be("WithKeyword(\"Flying\")");
        Write(Marker, decoyA, decoyC, winner).Call.Should().Be("WithKeyword(\"Flying\")");
    }

    [Theory]
    [InlineData("WithKeyword(\"Flying\")", "WithKeyword(\"Flying\")")]
    [InlineData("WithKeyword(\"Flying\")", "WithKeyword(\"Reach\")")]
    public void TwoWritersOfOneAbility_AreAnError_NamingBoth_InAStableOrder_EvenIfTheyWriteTheSameBytes(string first, string second)
    {
        var a = WritesMarker("line.a", typeof(FixtureFamilyA), first);
        var b = WritesMarker("line.b", typeof(FixtureFamilyB), second);

        var forward = () => AbilitySource.Write("Zz Fixture", 2, Marker, [a, b]);
        var backward = () => AbilitySource.Write("Zz Fixture", 2, Marker, [b, a]);

        var message = forward.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain("Zz Fixture").And.Contain("ability 2").And.Contain("Keyword")
            .And.Contain("line.a (" + typeof(FixtureFamilyA).FullName + ") and line.b (" + typeof(FixtureFamilyB).FullName + ")");
        backward.Should().Throw<InvalidOperationException>().Which.Message.Should().Be(message, "the order the writers were found in is not in the message");
    }

    [Fact]
    public void ThreeWritersOfOneAbility_AreAllNamed()
    {
        var all = new[]
        {
            WritesMarker("line.c", typeof(FixtureFamilyC)), WritesMarker("line.a", typeof(FixtureFamilyA)),
            WritesMarker("line.b", typeof(FixtureFamilyB)),
        };

        var write = () => AbilitySource.Write("Zz Fixture", 0, Marker, all);

        write.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain("line.a (").And.Contain("line.b (").And.Contain("line.c (");
    }

    [Fact]
    public void AnAbilityNoWriterClaims_IsAnError_NamingTheCard_TheIndexAndTheAbility()
    {
        var write = () => AbilitySource.Write("Zz Fixture", 3, new EquipDef("{2}"), [Decoy("line.a", typeof(FixtureFamilyA))]);

        write.Should().Throw<NotSupportedException>().Which.Message
            .Should().Contain("Zz Fixture").And.Contain("ability 3").And.Contain("EquipDef").And.Contain("{2}");
    }

    [Fact]
    public void NoWritersAtAll_WritesNothing_AndTheCardIsAnError()
    {
        var write = () => AbilitySource.Write("Zz Fixture", 0, Marker, []);

        write.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".WithKeyword(\"Flying\")")]
    [InlineData(" WithKeyword(\"Flying\")")]
    public void AnEmptyOrMalformedCall_IsAnError_NamingTheWriter(string call)
    {
        var bad = WritesMarker("line.a", typeof(FixtureFamilyA), call);

        var write = () => AbilitySource.Write("Zz Fixture", 1, Marker, [bad, Decoy("line.b", typeof(FixtureFamilyB))]);

        write.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain("line.a").And.Contain(typeof(FixtureFamilyA).FullName!).And.Contain("ability 1");
    }

    [Fact]
    public void ANamespaceThatIsNotAName_IsAnError()
    {
        var bad = Candidate("line.a", typeof(FixtureFamilyA), _ => new AbilitySourceCall("Foo()", ["Majik.Core.Layers; using Evil"]));

        var write = () => Write(Marker, bad);

        write.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("line.a").And.Contain("namespace");
    }

    [Fact]
    public void EveryWriterIsAskedOncePerAbility_SoTheWorkIsTheAbilitiesTimesTheWriters()
    {
        var claimants = Enumerable.Range(0, 6).Select(i => new Claimant(a => i == 4 ? new AbilitySourceCall("WithKeyword(\"Flying\")") : null)).ToArray();
        var candidates = claimants.Select((c, i) => new AbilitySource.Candidate($"line.{i}", typeof(FixtureFamilyA), c)).ToArray();
        var card = Hand(new AbilityDef.Keyword("Flying"), new AbilityDef.Keyword("Flying"), new AbilityDef.Keyword("Flying"));

        _ = DefinitionSource.Write(card, candidates);

        claimants.Should().OnlyContain(c => c.Asked == 3);
    }

    [Fact]
    public void AMiss_AddsNoImport_AndASuccessAddsItsNamespacesOnce_InOrdinalOrder()
    {
        var needs = Candidate("line.a", typeof(FixtureFamilyA), a => a is EquipDef
            ? AbilitySourceCall.Needing("WithAbility(new EquipDef(\"{1}\"))", "Majik.Core.Targeting", "Majik.Core.Layers", "Majik.Core.Targeting") : null);
        var decoyWithNamespaces = Candidate("line.b", typeof(FixtureFamilyB), _ => null);
        var plain = Hand(Marker);
        var equipped = Hand(Marker, new EquipDef("{1}"), new EquipDef("{1}"));

        var withoutImports = DefinitionSource.Write(plain, [needs, decoyWithNamespaces, WritesMarker("line.c", typeof(FixtureFamilyC))]);
        var withImports = DefinitionSource.Write(equipped, [needs, WritesMarker("line.c", typeof(FixtureFamilyC))]);

        withoutImports.Should().Contain("using Majik.Core.Definitions;\n\n").And.NotContain("Layers").And.NotContain("Targeting");
        withImports.Should().Contain("using Majik.Core.Definitions;\nusing Majik.Core.Layers;\nusing Majik.Core.Targeting;\n\n");
        withImports.Split("using Majik.Core.Layers;").Should().HaveCount(2);
        withImports.Should().Contain(".WithKeyword(\"Flying\")\n        .WithAbility(new EquipDef(\"{1}\"))\n        .WithAbility(new EquipDef(\"{1}\"));\n");
    }

    [Fact]
    public void TheEnvelopeImports_AreOrdinal_WithAWritersNamespacesAmongThem()
    {
        var row = Row("Zz Fixture Grove", "Land Creature — Forest Dryad", cost: "", power: "1", toughness: "1", indicator: ["G"]);
        var card = Written(row) with { Definition = CardDefinition.Creature("Zz Fixture Grove", "", 1, 1).WithType(Majik.Core.Cards.Types.CardType.Land)
            .WithColorIndicator(Majik.Core.ValueObjects.ManaColor.Green).WithAbility(new EquipDef("{1}")).Build() };
        var writer = Candidate("line.a", typeof(FixtureFamilyA), _ => AbilitySourceCall.Needing("WithAbility(new EquipDef(\"{1}\"))", "Majik.Core.Targeting", "Majik.Core.Layers"));

        var text = DefinitionSource.Write(card, [writer]);

        text.Should().Contain("using Majik.Core.Cards.Types;\nusing Majik.Core.Definitions;\nusing Majik.Core.Layers;\nusing Majik.Core.Targeting;\nusing Majik.Core.ValueObjects;\n\n");
    }

    [Fact]
    public void WritingIsPure_ManyCardsAtOnce_WriteTheBytesOneAtATimeWrite()
    {
        var cards = Enumerable.Range(0, 64).Select(i => WithAbilities(Written(Row($"Zz Fixture Many {i}")),
            new AbilityDef.Keyword("Flying"), new EquipDef($"{{{i}}}"))).ToArray();
        var expected = cards.Select(c => DefinitionSource.Write(c)).ToArray();

        var concurrent = new string[cards.Length];
        Parallel.For(0, cards.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            for (var pass = 0; pass < 20; pass++) concurrent[i] = DefinitionSource.Write(cards[i]);
        });

        concurrent.Should().Equal(expected);
    }

    [Fact]
    public void TheWritersOfTheEngine_AreTheFamiliesAndTheStandaloneFrameWriters_InTheRegistrysOrder()
    {
        var writers = AbilitySource.Writers;

        writers.Should().NotBeEmpty();
        writers.Select(w => w.FamilyId).Should().OnlyHaveUniqueItems();
        writers.Select(w => w.Type.FullName).Should().BeInAscendingOrder(StringComparer.Ordinal, "the registry's order");
        writers.Should().OnlyContain(w => w.Type.Assembly == typeof(DefinitionSource).Assembly
                && (w.Writer is WholeLineFamily || w.Type == typeof(FaceDownCastSource) || w.Type == typeof(CreatureTypeChoiceSource)
                    || w.Type == typeof(ClassSectionSource) || w.Type == typeof(LevelerSections)),
            "a fixture of a test assembly never enters the engine's writers");
        writers.Where(w => w.Writer is not WholeLineFamily).Select(w => w.Type)
            .Should().BeEquivalentTo(new[]
                { typeof(ClassSectionSource), typeof(LevelerSections), typeof(FaceDownCastSource), typeof(CreatureTypeChoiceSource) });
        AbilitySource.Writers.Should().BeSameAs(writers);
    }

    [Fact]
    public void TheOnlyWriterOfAnAbility_RemovedFromAValidCard_IsAMissingWriterError_NamingTheAbility()
    {
        var card = Written(Pool("Youthful Scholar"));
        var without = AbilitySource.Writers.Where(w => w.FamilyId != "line.dies-draw").ToArray();

        var write = () => DefinitionSource.Write(card, without);

        write.Should().Throw<NotSupportedException>().Which.Message
            .Should().Contain("Youthful Scholar").And.Contain("ability 0").And.Contain("DiesSelf");
        DefinitionSource.Write(card).Should().Contain("DiesSelf");
    }

    [Fact]
    public void ASecondRealWriterOfTheShape_OnAnotherFamilyWithItsOwnId_FailsTheCard_NamingBoth()
    {
        var card = Written(Pool("Youthful Scholar"));
        var duplicate = Candidate("line.zz-fixture", typeof(FixtureFamilyA), a => a is TriggeredAbilityDef { When: TriggerDef.DiesSelf }
            ? new AbilitySourceCall("WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(2))))") : null);

        var write = () => DefinitionSource.Write(card, [.. AbilitySource.Writers, duplicate]);

        write.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain("line.dies-draw (" + typeof(DiesDrawFamily).FullName).And.Contain("line.zz-fixture (");
    }

    // ── the spell ability (#5990): one writer, as for an ability ───────────

    private sealed class SpellClaimant(Func<SpellDef, AbilitySourceCall?> write) : IAbilitySourceWriter
    {
        public AbilitySourceCall? TryWriteSpell(SpellDef spell, string cardName) => write(spell);
    }

    private static readonly SpellDef DrawOne = new(Seq<Majik.Core.Targeting.TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(1)));

    private static AbilitySource.Candidate WritesSpell(string id, Type type, string call = "Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)))") =>
        new(id, type, new SpellClaimant(_ => new AbilitySourceCall(call)));

    [Fact]
    public void TheOneWriterThatClaimsTheSpell_IsTheOneThatWrites_WhateverTheDecoysAroundIt()
    {
        var decoyA = Decoy("line.a", typeof(FixtureFamilyA));
        var winner = WritesSpell("line.b", typeof(FixtureFamilyB));
        var decoyC = Decoy("line.c", typeof(FixtureFamilyC));

        foreach (var order in new[] { new[] { decoyA, winner, decoyC }, [winner, decoyA, decoyC], [decoyA, decoyC, winner] })
            AbilitySource.WriteSpell("Zz Fixture", DrawOne, order).Call.Should().StartWith("Spell(static _ => { }");
    }

    [Theory]
    [InlineData("Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)))")]
    [InlineData("Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(2)))")]
    public void TwoWritersOfTheSpell_AreAnError_NamingBoth_InAStableOrder_EvenIfTheyWriteTheSameBytes(string second)
    {
        var a = WritesSpell("line.a", typeof(FixtureFamilyA));
        var b = WritesSpell("line.b", typeof(FixtureFamilyB), second);

        var forward = () => AbilitySource.WriteSpell("Zz Fixture", DrawOne, [a, b]);
        var backward = () => AbilitySource.WriteSpell("Zz Fixture", DrawOne, [b, a]);

        var message = forward.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain("Zz Fixture").And.Contain("the spell").And.Contain("written by more than one family")
            .And.Contain("line.a (" + typeof(FixtureFamilyA).FullName + ") and line.b (" + typeof(FixtureFamilyB).FullName + ")");
        backward.Should().Throw<InvalidOperationException>().Which.Message.Should().Be(message);
    }

    [Fact]
    public void ASpellNoWriterClaims_IsAnError_NamingTheCardAndTheSpell()
    {
        var write = () => AbilitySource.WriteSpell("Zz Fixture", DrawOne, [Decoy("line.a", typeof(FixtureFamilyA)), WritesMarker("line.b", typeof(FixtureFamilyB))]);

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("Zz Fixture").And.Contain("no family writes the spell").And.Contain("Draw");
    }

    [Fact]
    public void AWriterOfAbilitiesAlone_NeverClaimsASpell_AndAWriterOfASpellAlone_NeverClaimsAnAbility()
    {
        var abilityWriter = WritesMarker("line.a", typeof(FixtureFamilyA));
        var spellWriter = WritesSpell("line.b", typeof(FixtureFamilyB));

        AbilitySource.WriteSpell("Zz Fixture", DrawOne, [abilityWriter, spellWriter]).Call.Should().StartWith("Spell(");
        Write(Marker, abilityWriter, spellWriter).Call.Should().Be("WithKeyword(\"Flying\")");
    }

    [Theory]
    [InlineData("")]
    [InlineData(".Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)))")]
    public void AnEmptyOrMalformedSpellCall_IsAnError_NamingTheWriter(string call)
    {
        var write = () => AbilitySource.WriteSpell("Zz Fixture", DrawOne, [WritesSpell("line.a", typeof(FixtureFamilyA), call)]);

        write.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("line.a").And.Contain("the spell");
    }

    [Fact]
    public void ASpellOnTheFace_IsWrittenAfterItsAbilities_AndItsNamespacesAreImportedOnce()
    {
        var card = Hand(Marker);
        var spell = new SpellClaimant(_ => AbilitySourceCall.Needing("Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)))", "Majik.Core.Targeting", "Majik.Core.Targeting"));
        var withSpell = card with { Definition = CardDefinition.Sorcery("Zz Fixture Hand", "{1}").WithAbility(Marker).WithSpell(DrawOne).Build() };

        var text = DefinitionSource.Write(withSpell, [WritesMarker("line.c", typeof(FixtureFamilyC)), new("line.s", typeof(FixtureFamilyB), spell)]);

        text.Should().Contain("CardDefinition.Sorcery(CardName, \"{1}\")\n        .WithKeyword(\"Flying\")\n        .Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)));\n")
            .And.Contain("using Majik.Core.Definitions;\nusing Majik.Core.Targeting;\n\n");
        text.Split("using Majik.Core.Targeting;").Should().HaveCount(2);
    }

    [Fact]
    public void AFaceWithNoSpell_IsAskedNoSpellWriter()
    {
        var asked = 0;
        var counting = new SpellClaimant(_ => { asked++; return null; });

        _ = DefinitionSource.Write(Hand(Marker), [WritesMarker("line.c", typeof(FixtureFamilyC)), new("line.s", typeof(FixtureFamilyB), counting)]);

        asked.Should().Be(0);
    }
}
