using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The untyped view of a <see cref="FrameCase{T}"/> the sweeps use.</summary>
internal interface IFrameCase
{
    Shown<BuiltAbility> BuiltFor(FrameDef frame);

    Shown<CopySighting> OnACopyFor(FrameDef frame);

    int ReplacementsFor(FrameDef frame);
    int CopyReplacementsFor(FrameDef frame);
}

/// <summary>
/// The example of a frame, with what a card built from it holds and what a copy of that card shows (#6085, PR B). A frame is
/// covered by this class, not by a plain <see cref="RecordCase{T}"/>: the guard fails the second. The sweeps over the pool
/// (<c>DefinitionFrameBuildGuardTests</c>, <c>CopiedDefinitionCardsGuardTests</c>) read the expectations of each frame they meet.
/// <para>The expectations are made from the frame record alone, never by building one: a case that calls <c>Bind</c>, <c>Materialize</c>
/// or the build would prove the code with itself.</para>
/// </summary>
internal abstract class FrameCase<T> : RecordCase<T>, IFrameCase where T : FrameDef
{
    /// <summary>The abilities a built card holds for this frame, in order (CR 603.1, 611.3a, 702).</summary>
    protected abstract Shown<BuiltAbility> Built(T frame);

    /// <summary>What a copy of the card shows for this frame, as values of readings (CR 707.2).</summary>
    protected abstract Shown<CopySighting> OnACopy(T frame);

    /// <summary>The replacement effects this frame registers. Checked exactly, so a wrong 0 fails.</summary>
    protected virtual int Replacements(T frame) => 0;

    // A standing replacement is installed when a copy reaches the battlefield, after a deck build would count it.
    protected virtual int CopyReplacements(T frame) => Replacements(frame);

    Shown<BuiltAbility> IFrameCase.BuiltFor(FrameDef frame) => Built((T)frame);

    Shown<CopySighting> IFrameCase.OnACopyFor(FrameDef frame) => OnACopy((T)frame);

    int IFrameCase.ReplacementsFor(FrameDef frame) => Replacements((T)frame);
    int IFrameCase.CopyReplacementsFor(FrameDef frame) => CopyReplacements((T)frame);
}

/// <summary>A frame no generated definition has yet: nothing is said about what it builds or shows, and a sweep that meets
/// one fails until its case says it (change the base to <see cref="FrameCase{T}"/>).</summary>
internal abstract class NoGeneratedCardYetFrameCase<T> : FrameCase<T> where T : FrameDef
{
    protected virtual string Why => "no generated definition has this frame yet";

    protected sealed override Shown<BuiltAbility> Built(T frame) => Shown<BuiltAbility>.NoGeneratedCardYet(Why);

    protected sealed override Shown<CopySighting> OnACopy(T frame) => Shown<CopySighting>.NoGeneratedCardYet(Why);
}
