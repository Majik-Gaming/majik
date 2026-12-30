using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>
/// The two comparisons of #6085 (PR B), as pure functions of a definition's face, what was made from it and the case map, so that the
/// guard's own tests hand them planted cases. Each returns what is wrong, empty when nothing is.
/// <list type="bullet">
/// <item><see cref="BuildProblems"/>: the whole ability list of a built card equals, in order, the parts of the printed abilities
/// joined in printed order (a keyword and an <see cref="AbilityDef.Static"/> are no frame, so their parts are here), then the
/// intrinsic mana abilities (CR 305.6); the replacement count is exact.</item>
/// <item><see cref="CopyProblems"/>: for each reading a frame of the face uses, the values read off the copy equal all frames' values
/// for it, joined in printed order (CR 707.2); the replacement count is exact. A reading no frame uses is not checked: a copy of a
/// card may correctly have more than the face prints.</item>
/// </list>
/// </summary>
internal static class FrameExpectations
{
    internal static IReadOnlyList<string> BuildProblems(
        string name, FaceDef face, Card built, int replacementsMade, IReadOnlyDictionary<Type, RecordCase> cases, ISet<Type>? reached = null)
    {
        var problems = new List<string>();
        var expected = new List<BuiltAbility>();
        var replacements = built is Permanent ? face.Abilities.Count(IsSunburst) : 0;
        foreach (var ability in face.Abilities)
        {
            switch (ability)
            {
                case AbilityDef.Keyword keyword:
                    expected.Add(BuiltAbility.Of<KeywordAbility>(k => k.Keyword, keyword.Name));
                    // CR 603.1: a keyword that is a triggered ability is that ability too, once for each keyword line.
                    if (KeywordTriggers.Has(keyword.Name) || keyword is
                        { Value: null, Name: StormHelper.Keyword or CascadeHelper.Keyword or Demonstrate.Keyword
                            or EquipmentEntry.LivingWeapon or EquipmentEntry.ForMirrodin or EquipmentEntry.JobSelect })
                        expected.Add(BuiltAbility.Of<TriggeredAbility>(t => t.KeywordName, keyword.Name));
                    break;
                case AbilityDef.Static:
                    // CR 611.3a: a static ability has its own removable ability.
                    expected.Add(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
                    break;
                case FrameDef frame:
                    if (CaseOf(name, frame, cases, problems) is not { } found) break;
                    reached?.Add(frame.GetType());
                    replacements += ReachClassSection(name, frame, cases, problems, reached, onCopy: false);
                    var shown = found.BuiltFor(frame);
                    if (shown.IsNoGeneratedCardYet) problems.Add($"{name}: {frame.GetType().Name} is marked as on no generated card yet, and this card has it: say what it builds");
                    foreach (var part in shown.Parts)
                        if (part != CyclingDefCase.FamilyMarker || !expected.Contains(part))
                            expected.Add(part);
                    replacements += found.ReplacementsFor(frame);
                    break;
                default:
                    problems.Add($"{name}: {ability.GetType().Name} is no keyword, static ability or frame: nothing says what it builds");
                    break;
            }
        }

        // CR 305.6: a land also has the mana ability of each basic land type it prints.
        expected.AddRange(IntrinsicMana(face).Select(mana => BuiltAbility.Of<ManaAbility>(a => a.ManaGenerated.ToBraceString(), mana)));

        var actual = built.Abilities;
        for (var i = 0; i < Math.Max(actual.Count, expected.Count); i++)
        {
            if (i >= actual.Count) problems.Add($"{name}: ability {i}: expected {expected[i].Describe()}, the card has none");
            else if (i >= expected.Count) problems.Add($"{name}: ability {i}: the card has {BuiltAbility.Describe(actual[i], [])} that no part of its definition accounts for");
            else if (!expected[i].Matches(actual[i]))
                problems.Add($"{name}: ability {i}: expected {expected[i].Describe()}, built {BuiltAbility.Describe(actual[i], expected)}");
        }

        if (replacementsMade != replacements)
            problems.Add($"{name}: its frames register {replacements} replacement(s), the build made {replacementsMade}");
        return problems;
    }

    /// <summary>Check whether any frame on another printed face is missing or marked as absent from generated cards.</summary>
    internal static IEnumerable<string> OtherFaceCaseProblems(CardDefinition card, IReadOnlyDictionary<Type, RecordCase> cases)
    {
        foreach (var face in card.Faces.Skip(1))
        foreach (var frame in face.Abilities.OfType<FrameDef>())
        {
            if (!cases.TryGetValue(frame.GetType(), out var record) || record is not IFrameCase frameCase)
                yield return $"{card.Name}: {frame.GetType().Name} on {face.Printed.Name} has no frame case";
            else if (frameCase.BuiltFor(frame).IsNoGeneratedCardYet || frameCase.OnACopyFor(frame).IsNoGeneratedCardYet)
                yield return $"{card.Name}: {frame.GetType().Name} on {face.Printed.Name} is marked as on no generated card yet";
        }
    }

    // CR 702.44a, 614.1c: the one keyword that is no frame and registers a replacement, on the card and on a copy of it.
    private static bool IsSunburst(AbilityDef ability) => ability is AbilityDef.Keyword { Name: SunburstFactory.Keyword, Value: null };

    internal static IReadOnlyList<string> CopyProblems(
        string what, FaceDef face, Permanent copy, int replacementsMade, IReadOnlyDictionary<Type, RecordCase> cases, ISet<Type>? reached = null)
    {
        var problems = new List<string>();
        var wanted = new List<(CopyReading Reading, List<object?> Values)>();
        var replacements = face.Abilities.Count(IsSunburst);
        foreach (var ability in face.Abilities)
        {
            // CR 702.1, 707.2: a keyword that defines a frame contributes that frame in printed order.
            var frame = ability switch
            {
                FrameDef printed => printed,
                AbilityDef.Keyword keyword => KeywordTriggers.FrameOf(keyword.Name),
                _ => null,
            };
            if (frame is null || CaseOf(what, frame, cases, problems) is not { } found) continue;
            reached?.Add(frame.GetType());
            replacements += ReachClassSection(what, frame, cases, problems, reached, onCopy: true);
            var shown = found.OnACopyFor(frame);
            if (shown.IsNoGeneratedCardYet) problems.Add($"{what}: {frame.GetType().Name} is marked as on no generated card yet, and this card has it: say what a copy shows");
            replacements += found.CopyReplacementsFor(frame);
            foreach (var sighting in shown.Parts)
            {
                var entry = wanted.FindIndex(w => ReferenceEquals(w.Reading, sighting.Where));
                if (entry < 0)
                {
                    wanted.Add((sighting.Where, []));
                    entry = wanted.Count - 1;
                }

                wanted[entry].Values.AddRange(sighting.Values);
            }
        }

        foreach (var (reading, values) in wanted)
        {
            var expected = reading.EachOnce ? values.Distinct(SameComparer.Instance).ToList() : values;
            expected.AddRange(reading.AlsoOnTheCopy(face));
            var read = reading.Read(copy, face).ToList();
            if (!expected.SequenceEqual(read, SameComparer.Instance))
                problems.Add($"{what}: {reading.Name}: expected [{string.Join("; ", expected.Select(Show))}], the copy has [{string.Join("; ", read.Select(Show))}]");
        }

        if (replacementsMade != replacements)
            problems.Add($"{what}: its frames register {replacements} replacement(s), the copy made {replacementsMade}");
        return problems;
    }

    // A new Class is level one. Reach its nested cases for the inventory, but only an open
    // section contributes visible abilities. The Class games play its later levels (CR 717.2a).
    private static int ReachClassSection(string name, FrameDef frame, IReadOnlyDictionary<Type, RecordCase> cases,
        List<string> problems, ISet<Type>? reached, bool onCopy)
    {
        if (frame is not ClassLevelDef level) return 0;
        var replacements = 0;
        foreach (var nested in level.Abilities)
        {
            if (CaseOf(name, nested, cases, problems) is not { } found) continue;
            reached?.Add(nested.GetType());
            if (found.BuiltFor(nested).IsNoGeneratedCardYet || found.OnACopyFor(nested).IsNoGeneratedCardYet)
                problems.Add($"{name}: {nested.GetType().Name} is present in a Class section but marked as absent from generated cards.");
            replacements += onCopy ? found.CopyReplacementsFor(nested) : found.ReplacementsFor(nested);
        }
        return replacements;
    }

    /// <summary>Each frame type of <paramref name="frames"/> whose case is not a <see cref="FrameCase{T}"/>: it has an example but
    /// does not say what a card and a copy show.</summary>
    internal static IReadOnlyList<string> NotFrameCases(IEnumerable<Type> frames, IReadOnlyDictionary<Type, RecordCase> cases) =>
        frames.Where(frame => cases.TryGetValue(frame, out var found) && found is not IFrameCase)
            .Select(frame => $"{frame.FullName} is a frame, and {cases[frame].GetType().FullName} is a plain RecordCase: derive from FrameCase<{frame.Name}> " +
                "(or NoGeneratedCardYetFrameCase) and say what a built card holds and what a copy shows (Cases/FrameCase.cs)")
            .Order(StringComparer.Ordinal).ToList();

    /// <summary>The frame cases that say something (are not <see cref="Shown{T}.IsNoGeneratedCardYet"/>) about a built card
    /// (<paramref name="onACopy"/> false) or a copy (true), and that no card of the sweep had.</summary>
    internal static IReadOnlyList<string> Unreached(IReadOnlyDictionary<Type, RecordCase> cases, ISet<Type> reached, bool onACopy) =>
        cases.Where(c => c.Value is IFrameCase)
            .Where(c =>
            {
                var frame = (FrameDef)c.Value.Example();
                var found = (IFrameCase)c.Value;
                return !(onACopy ? found.OnACopyFor(frame).IsNoGeneratedCardYet : found.BuiltFor(frame).IsNoGeneratedCardYet) && !reached.Contains(c.Key);
            })
            .Select(c => $"{c.Key.Name}: its case says what {(onACopy ? "a copy shows" : "a built card holds")}, and no generated definition card " +
                $"{(onACopy ? "was copied" : "was built")} with it")
            .Order(StringComparer.Ordinal).ToList();

    /// <summary>The intrinsic mana abilities a land of this face has (CR 305.6), as brace strings.</summary>
    internal static IEnumerable<string> IntrinsicMana(FaceDef face) =>
        face.Printed.Types.Contains(CardType.Land)
            ? face.Printed.Subtypes.Where(Majik.Core.Rules.Domain.BasicLandTypes.Contains).Distinct()
                .Select(t => $"{{{BasicLandManaColors.Map[t]}}}")
            : [];

    /// <summary>Two values are the same when they are equal, and a frame, a definition that is a copy's own, when they are one
    /// instance.</summary>
    internal static bool Same(object? a, object? b) =>
        ReferenceEquals(a, b) || (a is not FrameDef && Equals(a, b));

    internal static string Show(object? value)
    {
        var text = value?.ToString() ?? "null";
        return text.Length > 90 ? text[..90] + "..." : text;
    }

    private static IFrameCase? CaseOf(string what, FrameDef frame, IReadOnlyDictionary<Type, RecordCase> cases, List<string> problems)
    {
        if (cases.TryGetValue(frame.GetType(), out var found) && found is IFrameCase frameCase) return frameCase;
        problems.Add($"{what}: {frame.GetType().Name} has no frame case: add a FrameCase<{frame.GetType().Name}> saying what a card and a copy show");
        return null;
    }

    private sealed class SameComparer : IEqualityComparer<object?>
    {
        internal static readonly SameComparer Instance = new();

        public new bool Equals(object? a, object? b) => Same(a, b);

        public int GetHashCode(object? value) => value is FrameDef ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value) : value?.GetHashCode() ?? 0;
    }
}
