using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Effects;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #5212: "look at the top cards of a library, then put them back in any
/// order" is an order (CR 401.4), not a scry (CR 701.22). Every such effect
/// asks the one shared question, <c>EffectQuestions.ReorderTopAsync</c>
/// (<c>ChooseOrder</c>, reason <c>ReorderLibrary</c>); none asks a scry and
/// folds a bottom pile back on top.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ReorderOnlyEffectsGuardTests
{
    private static readonly Regex Reorder = new("then put them back in any order|put them back in any order, then", RegexOptions.IgnoreCase);

    // The legacy factories still use the shared order question. Generated cards say so in their effect data.
    private static readonly string[] Legacy = ["Sensei's Divining Top"];

    [Fact]
    public void EveryImplementedReorderOnlyCard_UsesTheSharedQuestion()
    {
        var names = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(c => ImplementedCardNames.Contains(c.Name))
            .Where(c => c.OracleText is { } text && Reorder.IsMatch(text))
            .Select(c => c.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        names.Where(name => NamedCardFactory.DeclaredDefinitionOf(name) is null).Should().Equal(Legacy);
        foreach (var name in names.Except(Legacy))
            Reorders(NamedCardFactory.RequireDefinition(name)).Should().HaveCount(
                Reorder.Matches(EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!).Count, name);
    }

    private static IEnumerable<EffectDef.ReorderLibraryTop> Reorders(CardDefinition definition)
    {
        return definition.Faces.SelectMany(face => face.Abilities.OfType<TriggeredAbilityDef>().Select(frame => frame.Effect)
            .Concat(face.Abilities.OfType<ActivatedAbilityDef>().Select(frame => frame.Effect))
            .Concat(face.Spell is { } spell ? [spell.Effect] : [])).SelectMany(Steps)
            .OfType<EffectDef.ReorderLibraryTop>().Where(look => look is { LeaveOrder: false, Pick: null });

        static IEnumerable<EffectDef> Steps(EffectDef effect) => effect switch
        {
            EffectDef.Sequence sequence => sequence.Steps,
            _ => [effect],
        };
    }

    [Fact]
    public void ADecodedScryCannotSatisfyAReorder()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Index")!;
        var card = DefinitionGenerator.Generate(row).Card!;
        var wrong = CardDefinition.Sorcery(row.Name, row.ManaCost!)
            .Spell(static _ => { }, new EffectDef.LibraryLook(LibraryOperation.Scry, new QuantityDef.Fixed(5)))
            .Build();
        CardDefinition Decode(CardDefinition declaration) => DefinitionText.Read(
            DefinitionText.Write(card.ClassName, declaration), card.ClassName, row.Name);

        Reorders(Decode(card.Definition)).Should().ContainSingle();
        Reorders(Decode(wrong)).Should().BeEmpty();
    }

    [Fact]
    public void ACodeSiteThatAsksTheReorder_AsksNoScry()
    {
        var core = Path.Combine(RepoRoot(), "Majik.Core");
        var asksScry = new Regex(@"ScryAsync\(|ScryDecision|ChooseScryDecision|ScryAction\.Apply\(|DecisionReason\.Scry");
        var sep = Path.DirectorySeparatorChar;

        // The effect around each call: the 25 lines before it.
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"))
                     .Where(f => !f.EndsWith("EffectQuestions.cs", StringComparison.Ordinal)))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("ReorderTopAsync")) continue;
                var window = string.Join(Environment.NewLine, lines.Skip(Math.Max(0, i - 25)).Take(26));
                if (asksScry.IsMatch(window))
                    offenders.Add($"{Path.GetRelativePath(core, file).Replace(sep, '/')}:{i + 1}");
            }
        }

        offenders.Should().BeEmpty("a reorder-only effect is no scry (CR 701.22): it asks an order and bottoms nothing");
    }

    [Fact]
    public void TheReorderQuestion_IsAnOrder_NotAScry()
    {
        var decision = typeof(Majik.Core.Decisions.DecisionReason);
        Enum.GetNames(decision).Should().Contain("ReorderLibrary");
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "Majik.Core", "Decisions", "EffectQuestions.cs"));
        var body = source[source.IndexOf("ReorderTopAsync(", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("return order ?? [];", StringComparison.Ordinal)];
        body.Should().Contain("ChooseOrder<ICard>").And.NotContain("Separate(").And.NotContain("DecisionReason.Scry");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found");
    }
}
