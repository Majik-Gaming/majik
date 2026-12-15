using Majik.Core.Definitions;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in AsEntersChoiceDef (#6085, PR B).</summary>
internal static class AsEntersChoiceDefCases
{
    internal sealed class AsEntersChoiceDefCase : FrameCase<AsEntersChoiceDef>
    {
        protected override AsEntersChoiceDef Make() => Choice();

        protected override Shown<BuiltAbility> Built(AsEntersChoiceDef frame) =>
            Shown<BuiltAbility>.Nothing("an as-enters choice is one replacement effect and no ability (CR 614.12)");

        protected override Shown<CopySighting> OnACopy(AsEntersChoiceDef frame) =>
            Shown<CopySighting>.Nothing("the replacement it registers is counted by Replacements");

        protected override int Replacements(AsEntersChoiceDef frame) => 1;
    }
}
