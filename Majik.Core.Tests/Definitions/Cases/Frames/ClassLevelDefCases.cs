using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in ClassLevelDef (#6085, PR B).</summary>
internal static class ClassLevelDefCases
{
    internal sealed class ClassLevelDefCase : FrameCase<ClassLevelDef>
    {
        private static object? Shown(ActivatedAbility ability) => (ability.Label, ability.IsSorcerySpeed);

        private static readonly CopyReading LevelUps = new("its level-up abilities",
            (copy, _) => copy.Abilities.OfType<ActivatedAbility>().Where(a => ReferenceEquals(a.Source, copy)).Select(Shown));

        private static readonly CopyReading LevelBars = new("its level bars",
            (copy, _) => Enumerable.Range(2, (copy.ClassState?.MaxLevel ?? 1) - 1)
                .Select(level => (object?)(level, copy.ClassState!.CostFor(level).ToString())));

        private static (string, bool) LevelUp(ClassLevelDef frame) => ($"{frame.Cost.Cost}: Level {frame.Level}", true);

        protected override ClassLevelDef Make() => new ClassLevelDef(2, new CostDef.Mana("{1}{R}"),
            Seq.Of<FrameDef>(new UnreadSectionLineDef("You have no maximum hand size.")));

        // CR 716.2a: a new Class is level 1, so of the bar it has only the level-up ability, at sorcery speed.
        protected override Shown<BuiltAbility> Built(ClassLevelDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<ActivatedAbility>(Shown, LevelUp(frame)));

        protected override Shown<CopySighting> OnACopy(ClassLevelDef frame) => Shown<CopySighting>.Of(
            new CopySighting(LevelUps, LevelUp(frame)),
            new CopySighting(LevelBars, (frame.Level, ManaCost.Parse(frame.Cost.Cost).ToString())));
    }

    internal sealed class BecomesClassLevelDefCase : NoGeneratedCardYetFrameCase<BecomesClassLevelDef>
    {
        protected override BecomesClassLevelDef Make() => new BecomesClassLevelDef(2, "When this Class becomes level 2, target creature gains flying until end of turn.",
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));
    }
}
