using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5i — planeswalkers with 0 loyalty die.</summary>
public sealed class PlaneswalkerDeathCheck : IStateBasedActionCheck
{
    public string Name => "PlaneswalkerDeath";

    public void Find(SbaContext ctx)
    {
        // CR 704.5i: use the effective loyalty body, including a transformed planeswalker.
        foreach (var walker in ctx.Permanents)
            if (walker.Zone == ZoneType.Battlefield && walker.IsLoyaltyDead())
                ctx.Add(new SendToGraveyard(new(walker), $"Planeswalker {walker.Name} died"));
    }
}
