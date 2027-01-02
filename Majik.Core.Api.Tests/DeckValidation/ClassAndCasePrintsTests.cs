using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Tokens;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>#5540. Every Class and Case of the pool builds from its printed definition with the characteristics
/// and the sections the card data prints (CR 717, 720). Every printed line is in the section it is printed in;
/// one the grammar cannot read is on the card as unread and refuses it; none is dropped.</summary>
[Trait("Category", "Guard")]
public sealed partial class ClassAndCasePrintsTests(ITestOutputHelper output)
{
    // The card data's own words, read here without the engine's line splitter.
    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex Reminder();

    [GeneratedRegex(@"^((?:\{[^}]+\})+): Level (\d)$")]
    private static partial Regex LevelBar();

    [Fact]
    public void EveryClassAndCaseBuildsItsPrintedSections()
    {
        using var game = new TestGame();
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Print.Faces.Any(f => f.Printed.Subtypes.Contains(CardSubtype.Class)
                || f.Printed.Subtypes.Contains(CardSubtype.Case))).ToArray();
        rows.Count(row => row.Layout == "class").Should().BeGreaterThanOrEqualTo(34);
        rows.Count(row => row.Layout == "case").Should().BeGreaterThanOrEqualTo(13);

        var wrong = new List<string>();
        var (lines, read, bars, conditions, becomes, whole) = (0, 0, 0, 0, 0, 0);
        foreach (var row in rows.OrderBy(r => r.Name, StringComparer.Ordinal))
        {
            void Check(bool holds, string what)
            {
                if (!holds) wrong.Add($"{row.Name}: {what}");
            }

            try
            {
                var card = (Permanent)DefinitionBuild.Build(row.Print, game.Alice);
                var structure = PrintedStructure.Compare(row, card, game.Alice);
                wrong.AddRange(structure.Differences.Select(d => $"{row.Name}: {d}"));
                wrong.AddRange(structure.FacesNotBuilt.Select(f => $"{row.Name}: no face {f}"));

                var face = card.PrintedDefinition!.Faces.Single();
                // A card with a written definition has no printed lines on it: its sections are those of the printed reading,
                // which the generated definition guard compares with what is written.
                if (face.Abilities.OfType<FrameDef>().Any(f => f.SourceParagraph is null && f is not ClassLevelDef))
                    face = PrintedClassAndCaseFaces.Read(new CardDefinition(row.Name, row.Print.Layout,
                        Seq.Of(new FaceDef(face.Printed, default)))).Faces.Single();
                Check(card.PrintedDefinition.Layout == row.Print.Layout, "layout differs");
                var printed = face.Printed.OracleText!.Split('\n')
                    .Select(l => Reminder().Replace(l, "").Trim()).Where(l => l.Length > 0).ToArray();
                // The definition's lines, each with the section it is in: "" is the top section.
                var data = new List<(string Section, string Line, FrameDef Frame)>();
                foreach (var frame in face.Abilities.OfType<FrameDef>())
                {
                    switch (frame)
                    {
                        case ClassLevelDef level:
                            data.Add(($"{level.Level}", $"{level.Cost.Cost}: Level {level.Level}", level));
                            data.AddRange(level.Abilities.Select(a => ($"{level.Level}", a.SourceParagraph!.Value.Text, a)));
                            break;
                        case CaseSolvedDef solved:
                            data.AddRange(solved.Abilities.Select(a => ("Solved", a.SourceParagraph!.Value.Text, a)));
                            break;
                        case CaseToSolveDef toSolve:
                            data.Add(("To solve", toSolve.Text, toSolve));
                            break;
                        default:
                            data.Add(("", frame.SourceParagraph!.Value.Text, frame));
                            break;
                    }
                }

                var section = "";
                var expected = new List<(string Section, string Line)>();
                foreach (var line in printed)
                {
                    if (LevelBar().Match(line) is { Success: true } bar) section = bar.Groups[2].Value;
                    expected.Add((line.StartsWith("To solve — ", StringComparison.Ordinal) ? "To solve"
                        : line.StartsWith("Solved — ", StringComparison.Ordinal) ? "Solved" : section, line));
                }
                Check(data.Select(d => (d.Section, d.Line)).SequenceEqual(expected), "sections differ");

                if (row.Layout == "class")
                {
                    Check(data.Select(d => d.Frame.SourceParagraph!.Value.Number).SequenceEqual(Enumerable.Range(1, printed.Length)),
                        "source paragraph numbers differ");
                    var levels = face.Abilities.OfType<ClassLevelDef>().ToArray();
                    Check(levels.Select(l => l.Level).SequenceEqual([2, 3]), "levels differ");
                    var state = card.ClassState!;
                    Check(state.CurrentLevel == 1 && state.MaxLevel == 3, "level state differs");
                    Check(levels.All(l => state.CostFor(l.Level).ToString() == Majik.Core.ValueObjects.ManaCost.Parse(l.Cost.Cost).ToString()),
                        "level costs differ");
                    var levelUps = card.Abilities.OfType<ActivatedAbility>().Where(a => a.IsSorcerySpeed).ToArray();
                    Check(levelUps.Length == 2 && levelUps.Count(a => a.CanActivateNow()) == 1, "level-up abilities differ");
                    bars += levels.Length;
                }
                else
                {
                    Check(face.Abilities.OfType<CaseToSolveDef>().Count() == 1
                        && face.Abilities.OfType<CaseSolvedDef>().Count() == 1, "not one condition and one solved section");
                    conditions += face.Abilities.OfType<CaseToSolveDef>().Count(c => c.Condition is not null);
                    Check(!card.IsSolved, "built solved");
                }

                var abilities = data.Where(d => d.Frame is not ClassLevelDef).ToArray();
                var triggers = abilities.Where(d => d.Frame is TriggeredAbilityDef).ToArray();
                if (row.Name == "Alchemist's Talent")
                {
                    Check(triggers is [{ Section: "", Frame: TriggeredAbilityDef
                    {
                        When: TriggerDef.EntersSelf { PrintedReference: "this Class" },
                        Effect: EffectDef.CreatePredefinedTokens
                        {
                            Count: QuantityDef.Fixed { Value: 2 }, Tapped: true, Investigate: false,
                        } tokens,
                        SourceParagraph: { Number: 1 },
                    } }, { Section: "3", Frame: TriggeredAbilityDef
                    {
                        When: TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: null },
                        If: ConditionDef.TreasureManaSpentOnTriggeringSpell,
                        Effect: EffectDef.DealDamage
                        {
                            Players: DamagedPlayers.Opponents, Amount: QuantityDef.TriggeringSpellManaValue,
                        },
                        SourceParagraph: { Number: 5 },
                    } }] && tokens.Token == PredefinedToken.Treasure, "printed Treasure triggers differ");
                }
                else if (row.Name == "Warlock Class")
                {
                    Check(triggers is [{ Section: "", Frame: TriggeredAbilityDef
                    {
                        When: TriggerDef.YourStep { Step: StepStateType.End },
                        If: not null,
                        Effect: EffectDef.LoseLife { Who: LifeLosers.EachOpponent, Amount: QuantityDef.Fixed { Value: 1 } },
                        SourceParagraph: { Number: 1 },
                    } }, { Section: "3", Frame: TriggeredAbilityDef
                    {
                        When: TriggerDef.YourStep { Step: StepStateType.End },
                        If: null,
                        Effect: EffectDef.LoseLife
                        {
                            Who: LifeLosers.EachOpponent,
                            Amount: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.RecipientsLifeLost },
                        },
                        SourceParagraph: { Number: 5 },
                    } }], "printed end-step triggers differ");
                }
                else
                {
                    var expectedTriggers = row.Name switch
                    {
                        "Artificer Class" => ("3", 5, StepStateType.End, typeof(EffectDef.CreateTokenCopies), false),
                        "Hunter's Talent" => ("3", 5, StepStateType.End, typeof(EffectDef.Draw), true),
                        "Innkeeper's Talent" => ("", 1, StepStateType.BeginningOfCombat, typeof(EffectDef.PutCounters), false),
                        _ => default,
                    };
                    if (expectedTriggers.Item4 is null)
                        Check(triggers.Length == 0, "unexpected newly read section trigger");
                    else
                    {
                        var (triggerSection, paragraph, step, effect, conditional) = expectedTriggers;
                        Check(triggers is [{ Section: var actualSection, Frame: TriggeredAbilityDef
                        {
                            When: TriggerDef.YourStep triggerStep,
                            SourceParagraph: { Number: var actualParagraph },
                        } trigger }] && actualSection == triggerSection && actualParagraph == paragraph
                            && triggerStep.Step == step && trigger.Effect.GetType() == effect && (trigger.If is not null) == conditional,
                            "printed step trigger differs");
                    }
                }
                var unread = abilities.Count(d => d.Frame is UnreadSectionLineDef or CaseToSolveDef { Condition: null });
                lines += abilities.Length;
                read += abilities.Length - unread;
                becomes += abilities.Count(d => d.Frame is BecomesClassLevelDef);
                Check(card.AbilitiesOfEveryFace.OfType<UnreadSectionLine>().Count() == unread, "unread lines differ");
                if (unread == 0) whole++;
                else Check(!CardImplementation.IsImplementedInFull(card, out _), "an unread line did not refuse the card");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                wrong.Add($"{row.Name}: {e.GetType().Name}: {e.Message}");
            }
        }

        output.WriteLine($"{rows.Length} cards, {bars} level bars, {lines} ability and condition lines, {read} read "
            + $"({conditions} solve conditions, {becomes} \"becomes level\" triggers), {whole} cards with every line read");
        var withFactory = rows.Where(row => ImplementedCardNames.HasRealFactory(row.Name))
            .Select(row => row.Name).Order(StringComparer.Ordinal).ToArray();
        output.WriteLine($"with a factory ({withFactory.Length}): {string.Join("; ", withFactory)}");
        foreach (var name in withFactory)
        {
            var built = (Card)game.Game.CreateCard(game.Alice, name);
            output.WriteLine($"  {name}: {(CardImplementation.IsImplementedInFull(built, out var why) ? "playable" : why)}");
        }
        wrong.Should().BeEmpty();
    }

    /// <summary>CR 720.3a. A Case solves one way, through its "To solve" ability.</summary>
    [Fact]
    public void OnlyTheToSolveAbilitySolvesAPermanent()
    {
        var engine = Path.Combine(RepoRoot(), "Majik.Core");
        Directory.EnumerateFiles(engine, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains(".Solve()", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Should().Equal("CaseSectionDefs.cs");
    }

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
