using Majik.Core.Abilities;
using Majik.Core.CardData.Sagas;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in ChapterDef (#6085, PR B).</summary>
internal static class ChapterDefCases
{
    internal sealed class ChapterDefCase : FrameCase<ChapterDef>
    {
        protected override ChapterDef Make() => new ChapterDef(Seq.Of(1, 2),
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));

        // CR 715.2, 715.2c: one chapter ability for each number of the line, whose program is the line and the number.
        private static object? ChapterOf(TriggeredAbility ability) =>
            ability.Program is TriggerProgram.ChapterProgram program ? (program.Chapter, program.Number) : null;

        private static readonly CopyReading OwnChapterAbilities = new("its own chapter abilities",
            (copy, _) => copy.Abilities.OfType<TriggeredAbility>()
                .Where(ability => ability.Condition is SagaChapter && ReferenceEquals(ability.Source, copy))
                .Select(ChapterOf));

        protected override Shown<BuiltAbility> Built(ChapterDef frame) => Shown<BuiltAbility>.Of(
            [.. frame.Chapters.Select(number => BuiltAbility.Of<TriggeredAbility>(ChapterOf, (frame, number)))]);

        protected override Shown<CopySighting> OnACopy(ChapterDef frame) => Shown<CopySighting>.Of(
            new CopySighting(OwnChapterAbilities, [.. frame.Chapters.Select(number => (object?)(frame, number))]));
    }

    internal sealed class ReadAheadDefCase : FrameCase<ReadAheadDef>
    {
        protected override ReadAheadDef Make() => new ReadAheadDef();

        private static readonly CopyReading OwnReadAhead = new("its read ahead",
            (copy, _) => copy.Abilities.OfType<ReadAhead>().Select(_ => (object?)"read ahead"));

        // CR 702.155a.
        protected override Shown<BuiltAbility> Built(ReadAheadDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<ReadAhead>());

        protected override Shown<CopySighting> OnACopy(ReadAheadDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(OwnReadAhead, "read ahead"));
    }
}
