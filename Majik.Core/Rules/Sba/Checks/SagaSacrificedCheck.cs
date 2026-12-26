using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5s — Saga with all chapters complete → sacrifice.</summary>
public sealed class SagaSacrificedCheck : IStateBasedActionCheck
{
    public string Name => "SagaSacrificed";

    public void Find(SbaContext ctx)
    {
        foreach (var perm in ctx.Permanents)
            if (perm.Zone == ZoneType.Battlefield && perm.SagaState?.ShouldBeSacrificed() == true)
                ctx.Add(new SendToGraveyard(new(perm), $"Saga {perm.Name} sacrificed — final chapter complete", Sacrifice: true));
    }
}
