using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5aa, 702.179a — controlling a permanent with start your engines! starts your speed.</summary>
public sealed class StartYourEnginesCheck : IStateBasedActionCheck
{
    public string Name => SpeedRules.Start;

    public void Find(SbaContext ctx)
    {
        HashSet<Player>? starters = null;
        foreach (var permanent in ctx.Permanents)
        {
            if (permanent.Controller is not { Speed: 0, HasLost: false } controller
                || !SpeedRules.HasStartAbility(permanent)) continue;
            if ((starters ??= []).Add(controller)) ctx.Add(new StartSpeed(controller));
        }
    }
}
