using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TemporaryCreatureEntryCopyDefCase : FrameCase<TemporaryCreatureEntryCopyDef>
{
    protected override TemporaryCreatureEntryCopyDef Make() => new("Fixture Mirror", new AbilityDef.Keyword("Haste"));

    protected override Shown<BuiltAbility> Built(TemporaryCreatureEntryCopyDef frame) =>
        Shown<BuiltAbility>.Nothing("the copy starts through a replacement");

    protected override Shown<CopySighting> OnACopy(TemporaryCreatureEntryCopyDef frame) =>
        Shown<CopySighting>.Nothing("the copied replacement is counted by Replacements");

    protected override int Replacements(TemporaryCreatureEntryCopyDef frame) => 1;
}
