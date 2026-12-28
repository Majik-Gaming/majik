using System.Reflection;
using System.Reflection.Emit;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Tests.Definitions.Cases;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// #6085, PR B — the two comparisons of <see cref="FrameExpectations"/> fail when what a card holds, or what a copy shows, is not what
/// the frame cases say. Each mutation is a planted case (a private type nested here: <see cref="DefinitionCases.Discover"/> leaves this
/// class out) or a changed card, run on a real card of the pool or on a fixture, and each is the failure of one check.
/// </summary>
[Trait("Category", "Guard")]
public sealed class DefinitionFrameCaseTests
{
    private const BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly CardDefinition Firebreather = CardDefinition.Creature("Fixture Firebreather", "{2}{R}", 2, 2)
        .WithKeyword("Defender")
        .Activated(static c => c.Mana("{R}"), static t => { },
            EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(0)));

    private static IReadOnlyDictionary<Type, RecordCase> With(params RecordCase[] planted)
    {
        var map = DefinitionCases.All.ToDictionary(c => c.Key, c => c.Value);
        foreach (var one in planted) map[one.Example().GetType()] = one;
        return map;
    }

    private static string PoolCardWith<TFrame>() where TFrame : FrameDef =>
        NamedCardFactory.GeneratedDefinitionNames.Order(StringComparer.Ordinal).First(name =>
            NamedCardFactory.DefinitionOf(name)!.Faces[0].Abilities.OfType<TFrame>().Any()
            && NamedCardFactory.DefinitionOf(name)!.Faces[0].Printed.Types[0] is not (Majik.Core.Cards.Types.CardType.Instant or Majik.Core.Cards.Types.CardType.Sorcery));

    private static (Card Card, int Replacements) Build(TestGame game, string name)
    {
        var before = game.Services.Replacements.Count;
        var card = (Card)game.Game.CreateCard(game.Alice, name);
        return (card, game.Services.Replacements.Count - before);
    }

    private static (Permanent Copy, int Replacements) TokenCopyOf(TestGame game, string name)
    {
        var source = (Permanent)game.Place(game.Alice, name);
        var before = game.Services.Replacements.Count;
        var token = TokenFactory.CreateCopies(source, game.Alice, 1, game.Services.Zones).Single();
        return (token, game.Services.Replacements.Count - before);
    }

    // ---- a case that says nothing, or says it as a plain record, fails ----

    [Fact]
    public void OfWithNoPart_Throws_AndSoDoesAnEmptyReason()
    {
        ((Action)(() => Shown<BuiltAbility>.Of())).Should().Throw<ArgumentException>();
        ((Action)(() => Shown<BuiltAbility>.Nothing(" "))).Should().Throw<ArgumentException>();
        ((Action)(() => Shown<CopySighting>.NoGeneratedCardYet(""))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AFrameCoveredByAPlainRecordCase_IsReported_NamingBothTypes()
    {
        var found = FrameExpectations.NotFrameCases([typeof(EquipDef)], With(new PlainEquip()));

        found.Should().ContainSingle().Which.Should().Contain("EquipDef").And.Contain(nameof(PlainEquip)).And.Contain("what a built card holds");
        FrameExpectations.NotFrameCases([typeof(EquipDef)], DefinitionCases.All).Should().BeEmpty();
    }

    // ---- what a built card holds ----

    [Fact]
    public void ACardBuiltFromItsDefinition_HoldsWhatItsCasesSay()
    {
        using var game = new TestGame();
        var card = (Card)DefinitionBuild.Build(Firebreather, game.Alice);

        FrameExpectations.BuildProblems(Firebreather.Name, Firebreather.Faces[0], card, 0, DefinitionCases.All).Should().BeEmpty();
    }

    [Fact]
    public void BuildProblems_OneAbilityTooMany_IsFound()
    {
        using var game = new TestGame();
        var card = (Card)DefinitionBuild.Build(Firebreather, game.Alice);

        FrameExpectations.BuildProblems("x", Firebreather.Faces[0], card, 0, With(new ActivationShownTwice())).Should()
            .ContainSingle(p => p.Contains("expected ActivatedAbility") && p.Contains("the card has none"));
    }

    [Fact]
    public void BuildProblems_AnAbilityNobodyDeclared_IsFound()
    {
        using var game = new TestGame();
        var card = (Card)DefinitionBuild.Build(Firebreather, game.Alice);

        FrameExpectations.BuildProblems("x", Firebreather.Faces[0], card, 0, With(new ActivationShownAsNothing())).Should()
            .ContainSingle(p => p.Contains("no part of its definition accounts for"));
    }

    [Fact]
    public void BuildProblems_TheWrongOrder_IsFound()
    {
        using var game = new TestGame();
        var card = (Card)DefinitionBuild.Build(Firebreather, game.Alice);
        var face = Firebreather.Faces[0];
        var reversed = new FaceDef(face.Printed, new Seq<AbilityDef>(face.Abilities.Reverse()), face.Spell);

        FrameExpectations.BuildProblems("x", reversed, card, 0, DefinitionCases.All).Should().HaveCount(2, "the keyword and the activation swap places");
    }

    [Fact]
    public void BuildProblems_AWrongReplacementCount_IsFound_InBothDirections()
    {
        using var game = new TestGame();
        var card = (Card)DefinitionBuild.Build(Firebreather, game.Alice);

        FrameExpectations.BuildProblems("x", Firebreather.Faces[0], card, 1, DefinitionCases.All).Should().ContainSingle(p => p.Contains("0 replacement"));
        FrameExpectations.BuildProblems("x", Firebreather.Faces[0], card, 0, With(new ActivationWithAReplacement())).Should().ContainSingle(p => p.Contains("1 replacement"));
    }

    [Fact]
    public void BuildProblems_AFrameWithNoCase_IsFound()
    {
        using var game = new TestGame();
        var card = (Card)DefinitionBuild.Build(Firebreather, game.Alice);
        var without = DefinitionCases.All.Where(c => c.Key != typeof(ActivatedAbilityDef)).ToDictionary(c => c.Key, c => c.Value);

        FrameExpectations.BuildProblems("x", Firebreather.Faces[0], card, 0, without).Should().Contain(p => p.Contains("ActivatedAbilityDef has no frame case"));
    }

    [Fact]
    public void BuildProblems_AFrameMarkedAsOnNoGeneratedCardYet_IsFoundOnACardThatHasIt()
    {
        using var game = new TestGame();
        var card = (Card)DefinitionBuild.Build(Firebreather, game.Alice);

        FrameExpectations.BuildProblems("x", Firebreather.Faces[0], card, 0, With(new UnbuiltActivation())).Should()
            .Contain(p => p.Contains("marked as on no generated card yet"));
    }

    [Fact]
    public void ACatalogFrameMarkerIsCheckedOnAHiddenFace()
    {
        var front = CardDefinition.Creature("Fixture Front", "{G}", 1, 1).Build().Faces[0];
        var stored = new CardDefinition("Fixture Front // Fixture Firebreather", Layout.Transform, Seq.Of(front, Firebreather.Faces[0]));
        var key = DefinitionGenerator.ClassName(stored.Name);
        var definition = DefinitionText.Read(DefinitionText.Write(key, stored), key, stored.Name);

        FrameExpectations.OtherFaceCaseProblems(definition, DefinitionCases.All).Should().BeEmpty();
        FrameExpectations.OtherFaceCaseProblems(definition, With(new UnbuiltActivation())).Should()
            .ContainSingle(problem => problem.Contains("ActivatedAbilityDef on Fixture Firebreather is marked as on no generated card yet"));
        FrameExpectations.OtherFaceCaseProblems(definition, With().Where(entry => entry.Key != typeof(ActivatedAbilityDef))
            .ToDictionary()).Should().ContainSingle(problem => problem.Contains("ActivatedAbilityDef on Fixture Firebreather has no frame case"));
    }

    [Fact]
    public void BuildProblems_TheSameKeywordOnTheCard_NeedsNoCase()
    {
        // A keyword and a static ability are no frame: the sweep itself says what they build.
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Fixture Keyworder", "{1}", 1, 1).WithKeyword("Flying").WithKeyword("Defender").Build();
        var card = (Card)DefinitionBuild.Build(definition, game.Alice);

        FrameExpectations.BuildProblems("x", definition.Faces[0], card, 0, With()).Should().BeEmpty();
        var swapped = new FaceDef(definition.Faces[0].Printed, new Seq<AbilityDef>(definition.Faces[0].Abilities.Reverse()), definition.Faces[0].Spell);
        FrameExpectations.BuildProblems("x", swapped, card, 0, With()).Should().HaveCount(2);
    }

    // ---- reach ----

    [Fact]
    public void ACaseNoCardReaches_IsFound_AndOneMarkedOnNoGeneratedCardYetIsNot()
    {
        var reached = new HashSet<Type> { typeof(ActivatedAbilityDef) };

        var built = FrameExpectations.Unreached(DefinitionCases.All, reached, onACopy: false);
        built.Should().Contain(p => p.StartsWith("EquipDef:"));
        // An unread line has no generated card and never will: the generator refuses it.
        built.Should().NotContain(p => p.StartsWith("ActivatedAbilityDef:")).And.NotContain(p => p.StartsWith("UnreadSectionLineDef:"));
        FrameExpectations.Unreached(DefinitionCases.All, reached, onACopy: true).Should().Contain(p => p.StartsWith("EquipDef:"));
    }

    // ---- what a copy shows ----

    [Fact]
    public void ACopy_ShowsWhatItsCasesSay_ForATokenAndForAPermanentThatBecomesOne()
    {
        foreach (var frame in new[] { PoolCardWith<ActivatedAbilityDef>(), PoolCardWith<EquipDef>(), PoolCardWith<StaticKeywordGrant>(),
                     PoolCardWith<TriggeredAbilityDef>(), PoolCardWith<CostModifierDef>() })
        {
            using var game = new TestGame();
            var face = NamedCardFactory.DefinitionOf(frame)!.Faces[0];
            var (token, replacements) = TokenCopyOf(game, frame);
            FrameExpectations.CopyProblems(frame, face, token, replacements, DefinitionCases.All).Should().BeEmpty(frame);

            var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            var source = (Permanent)game.Place(game.Alice, frame);
            var before = game.Services.Replacements.Count;
            CopyEffects.RegisterCopy(game.Services.Effects, target, source);
            game.Services.Effects.SyncAbilityGrants();
            FrameExpectations.CopyProblems(frame, face, target, game.Services.Replacements.Count - before, DefinitionCases.All).Should().BeEmpty(frame);
        }
    }

    [Fact]
    public void CopyProblems_ALiveGrantUnregisteredAfterCopying_IsFound()
    {
        // CR 611.3a: the copy's grant lasts as long as the copy does.
        var name = PoolCardWith<StaticKeywordGrant>();
        using var game = new TestGame();
        var (token, replacements) = TokenCopyOf(game, name);
        var grants = token.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(e => ReferenceEquals(e.Anchor, token) && e.Layer == Layer.Abilities).ToList();
        grants.Should().NotBeEmpty();
        foreach (var grant in grants) game.Services.Effects.Unregister(grant);

        FrameExpectations.CopyProblems(name, NamedCardFactory.DefinitionOf(name)!.Faces[0], token, replacements, DefinitionCases.All)
            .Should().ContainSingle(p => p.Contains("its live grants of abilities"));
    }

    [Fact]
    public void CopyProblems_AnExtraUnmarkedTriggerInTheCopy_IsFound()
    {
        var name = PoolCardWith<TriggeredAbilityDef>();
        using var game = new TestGame();
        var (token, replacements) = TokenCopyOf(game, name);
        var extra = new TriggeredAbility(token, game.Alice, Triggers.OnEnterBattlefieldSelf(token));
        token.AddAbility(extra);
        token.Abilities.Should().NotContain(extra, "the winning copy covers an attached trigger outside its copied text");
        var copied = CopyGifts.Latest(game.Services.Effects, token)!.Copy!;
        copied.Add(extra);
        token.Abilities.Should().Contain(extra);

        FrameExpectations.CopyProblems(name, NamedCardFactory.DefinitionOf(name)!.Faces[0], token, replacements, DefinitionCases.All)
            .Should().ContainSingle(p => p.Contains("its own triggered abilities"));
    }

    [Fact]
    public void CopyProblems_AnAbilityWhoseSourceIsTheOriginal_IsNotTheCopysOwn()
    {
        // CR 707.2: the copy has abilities of its own, bound to it.
        var name = PoolCardWith<ActivatedAbilityDef>();
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, name);
        var impostor = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        foreach (var ability in original.Abilities.OfType<ActivatedAbility>()) impostor.AddAbility(ability);

        FrameExpectations.CopyProblems(name, NamedCardFactory.DefinitionOf(name)!.Faces[0], impostor, 0, DefinitionCases.All)
            .Should().ContainSingle(p => p.Contains("its own activated abilities"));
    }

    [Fact]
    public void CopyProblems_TheSameActivatedAbilityTwice_IsFound()
    {
        // A count of at least one passed this; the values read are exact.
        var name = PoolCardWith<ActivatedAbilityDef>();
        using var game = new TestGame();
        var (token, replacements) = TokenCopyOf(game, name);

        FrameExpectations.CopyProblems(name, NamedCardFactory.DefinitionOf(name)!.Faces[0], token, replacements, With(new ActivationShownTwice()))
            .Should().ContainSingle(p => p.Contains("its own activated abilities"));
    }

    [Fact]
    public void CopyProblems_TwoFrameTypesThatShareAReadingContributeInPrintedOrder()
    {
        var activation = Example<ActivatedAbilityDef>();
        var printed = Example<PrintedTransformCreatureFaces.PrintedActivation>();
        var definition = CardDefinition.Creature("Fixture Two Activations", "{G}", 1, 1)
            .WithAbility(activation).WithAbility(printed).Build();
        using var game = new TestGame();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var copy = TokenFactory.CreateCopies((Permanent)source, game.Alice).Single();
        var face = definition.Faces[0];
        var reversed = new FaceDef(face.Printed, new Seq<AbilityDef>(face.Abilities.Reverse()), face.Spell);

        FrameExpectations.CopyProblems(source.Name, face, copy, 0, DefinitionCases.All).Should().BeEmpty();
        FrameExpectations.CopyProblems(source.Name, reversed, copy, 0, DefinitionCases.All)
            .Should().ContainSingle(p => p.Contains("its own activated abilities"));
    }

    [Fact]
    public void CopyProblems_AnEquipCopyHasOneEquipAbilityWithThePrintedCost_AndTheKeyword()
    {
        var name = PoolCardWith<EquipDef>();
        var face = NamedCardFactory.DefinitionOf(name)!.Faces[0];
        using var game = new TestGame();
        var (token, replacements) = TokenCopyOf(game, name);

        FrameExpectations.CopyProblems(name, face, token, replacements, DefinitionCases.All).Should().BeEmpty();
        FrameExpectations.CopyProblems(name, face, token, replacements, With(new EquipWithAWrongCost())).Should()
            .ContainSingle(p => p.Contains("its own equip abilities"));
    }

    [Fact]
    public void CopyProblems_AFrameMarkedAsOnNoGeneratedCardYet_AndAWrongReplacementCount_AreFound()
    {
        var name = PoolCardWith<ActivatedAbilityDef>();
        var face = NamedCardFactory.DefinitionOf(name)!.Faces[0];
        using var game = new TestGame();
        var (token, replacements) = TokenCopyOf(game, name);

        FrameExpectations.CopyProblems(name, face, token, replacements, With(new UnbuiltActivation())).Should().Contain(p => p.Contains("marked as on no generated card yet"));
        FrameExpectations.CopyProblems(name, face, token, replacements + 1, DefinitionCases.All).Should().ContainSingle(p => p.Contains("replacement"));
    }

    [Fact]
    public void CopyProblems_AReadingNoFrameOfTheFaceUses_IsNotChecked()
    {
        // A copy may have more than the face prints (a trigger a granted ability brings): only a reading a frame uses is exact.
        var name = PoolCardWith<StaticKeywordGrant>();
        using var game = new TestGame();
        var (token, replacements) = TokenCopyOf(game, name);
        token.AddAbility(new ManaAbility(token, game.Alice, ManaCost.Parse("{G}")));

        FrameExpectations.CopyProblems(name, NamedCardFactory.DefinitionOf(name)!.Faces[0], token, replacements, DefinitionCases.All).Should().BeEmpty();
    }

    // ---- a case says what a frame shows, never by building it ----

    [Theory]
    [InlineData("frame.Bind(card, owner)")]
    [InlineData(@"frame.\u0042ind(card, owner)")]
    [InlineData("frame.Materialize(context)")]
    [InlineData("frame.Render()")]
    [InlineData("DefinitionBuild.Build(definition, owner)")]
    [InlineData("NamedCardFactory.Create(name, owner)")]
    [InlineData("game.CreateCard(owner, name)")]
    [InlineData("TokenFactory.CreateCopies(source, owner)")]
    [InlineData("#if NET10_0\nframe.Bind(card, owner);\n#endif")]
    [InlineData("KeywordTriggers /* build the trigger */ .Build(name, card, owner)")]
    [InlineData("frame.Build(card, owner)")]
    [InlineData("Action build = frame.Materialize;")]
    [InlineData("Inspect(\"https://example.invalid\", frame.Bind(card, owner))")]
    public void ACaseFileThatBuildsWhatItProves_IsFound(string source) =>
        BuildReferences(source).Should().NotBeEmpty();

    [Fact]
    public void ACaseFileCanDescribeTheBuildAndConstructDefinitionData() =>
        BuildReferences("""
            // Bind and Render would build the example.
            /* DefinitionBuild.Build is forbidden here. */
            Say("https://example.invalid/Materialize", frame.Cost, KeywordTriggers.Has(name));
            var definition = CardDefinition.Creature("Render", "{G}", 1, 1).Build();
            """).Should().BeEmpty();

    [Fact]
    public void CaseFilesReadDefinitionsAndCopiesWithoutBuildingThem()
    {
        var directory = Path.Combine(Ratchet.RepoRoot(), "Majik.Core.Tests", "Definitions", "Cases");
        var found = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => BuildReferences(File.ReadAllText(file))
                .Select(reference => $"{Path.GetRelativePath(directory, file)}:{reference}")).ToList();

        found.Should().BeEmpty("a case reads the frame record; building it to compare with the build proves the code with itself");
    }

    [Fact]
    public void CasesCannotBuildThroughATestHelper()
    {
        var helper = typeof(DefinitionFrameCaseTests).GetMethod(nameof(CallBuildHelper), DeclaredMembers)!;
        BuildCalls([helper]).Should().ContainSingle(call => call.Contains("DefinitionBuild.Build"));

        var cases = DefinitionCases.All.Values.Select(record => record.GetType()).Distinct();
        BuildCalls(cases.SelectMany(type => type.GetMethods(DeclaredMembers).Cast<MethodBase>()
            .Concat(type.GetConstructors(DeclaredMembers)))).Should().BeEmpty();
    }

    private static object CallBuildHelper(TestGame game) => BuildHelper(Firebreather, game.Alice);

    private static object BuildHelper(CardDefinition definition, Majik.Core.Players.Player owner) =>
        DefinitionBuild.Build(definition, owner);

    private static IEnumerable<string> BuildCalls(IEnumerable<MethodBase> roots)
    {
        var pending = new Stack<MethodBase>(roots);
        var visited = new HashSet<MethodBase>();
        while (pending.TryPop(out var method))
        {
            if (!visited.Add(method)) continue;
            foreach (var (instruction, token) in CompiledCode.Instructions(method))
            {
                // Method references cover calls, constructors and delegates, including lambdas in CopyReading.
                if (instruction.OperandType != OperandType.InlineMethod
                    || method.Module.ResolveMethod(token, method.DeclaringType?.GetGenericArguments(),
                        (method as MethodInfo)?.GetGenericArguments())
                        is not { DeclaringType: { } type } called)
                    continue;

                if (type.Assembly == typeof(DefinitionFrameCaseTests).Assembly)
                    pending.Push(called);
                else if (type == typeof(TestGame) || type.Assembly == typeof(FrameDef).Assembly
                    && (IsRuntimeBuilder(type.Name) || called.Name is "Bind" or "Materialize" or "Render" or "CreateCard"
                        || called.Name == "Build" && (type == typeof(KeywordTriggers) || typeof(FrameDef).IsAssignableFrom(type))))
                    yield return $"{method.DeclaringType?.Name}.{method.Name} calls {type.Name}.{called.Name}";
            }
        }
    }

    private static bool IsRuntimeBuilder(string name) =>
        name is "DefinitionBuild" or "DeckCardBuilder" or "NamedCardFactory" or "ScryfallCardFactory" or "TokenFactory" or "CopiedFace";

    private static IEnumerable<string> BuildReferences(string source, int lineOffset = 0)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = tree.GetRoot();
        foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var identifier = name.Identifier.ValueText;
            var expression = name.Parent is MemberAccessExpressionSyntax member && member.Name == name ? member : (ExpressionSyntax)name;
            // Definition builders use parameterless Build to finish a data record. Runtime builders
            // take a card, owner or context. Also reject references that capture their method group.
            if (identifier is "Bind" or "Materialize" or "Render" or "CreateCard" or "TestGame" || IsRuntimeBuilder(identifier)
                || identifier == "Build" && expression.Parent is not InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0 }
                || identifier == "KeywordTriggers" && name.Ancestors().OfType<UsingDirectiveSyntax>().Any())
                yield return $"{lineOffset + tree.GetLineSpan(name.Span).StartLinePosition.Line + 1}: {identifier}";
        }

        foreach (var branch in root.DescendantTrivia().Where(trivia => trivia.RawKind == (int)SyntaxKind.DisabledTextTrivia))
            foreach (var reference in BuildReferences(branch.ToFullString(), lineOffset + tree.GetLineSpan(branch.Span).StartLinePosition.Line))
                yield return reference;
    }

    // ---- planted cases ----

    private static T Example<T>() where T : FrameDef => (T)DefinitionCases.All[typeof(T)].Example();

    private sealed class PlainEquip : RecordCase<EquipDef>
    {
        protected override EquipDef Make() => Example<EquipDef>();
    }

    private abstract class PlantedActivation : FrameCase<ActivatedAbilityDef>
    {
        protected override ActivatedAbilityDef Make() => Example<ActivatedAbilityDef>();

        protected override Shown<BuiltAbility> Built(ActivatedAbilityDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame));

        protected override Shown<CopySighting> OnACopy(ActivatedAbilityDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame));
    }

    private sealed class ActivationShownTwice : PlantedActivation
    {
        protected override Shown<BuiltAbility> Built(ActivatedAbilityDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame),
                BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame));

        protected override Shown<CopySighting> OnACopy(ActivatedAbilityDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame, frame));
    }

    private sealed class ActivationShownAsNothing : PlantedActivation
    {
        protected override Shown<BuiltAbility> Built(ActivatedAbilityDef frame) => Shown<BuiltAbility>.Nothing("planted");
    }

    private sealed class ActivationWithAReplacement : PlantedActivation
    {
        protected override int Replacements(ActivatedAbilityDef frame) => 1;
    }

    private sealed class UnbuiltActivation : NoGeneratedCardYetFrameCase<ActivatedAbilityDef>
    {
        protected override ActivatedAbilityDef Make() => Example<ActivatedAbilityDef>();
    }

    private sealed class EquipWithAWrongCost : FrameCase<EquipDef>
    {
        private static readonly CopyReading Equips = new("its own equip abilities",
            (copy, _) => copy.Abilities.OfType<EquipActivatedAbility>().Select(ability => (object?)ability.EquipCost));

        protected override EquipDef Make() => Example<EquipDef>();

        protected override Shown<BuiltAbility> Built(EquipDef frame) => Shown<BuiltAbility>.Nothing("planted");

        protected override Shown<CopySighting> OnACopy(EquipDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(Equips, ManaCost.Parse("{9}")));
    }
}
