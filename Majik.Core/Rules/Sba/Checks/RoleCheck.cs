using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>
/// CR 303.7a, 704.5z. Group Roles on each permanent by controller. Keep the
/// newest Role in each group and send the older ones to their owners' graveyards.
/// </summary>
public sealed class RoleCheck : IStateBasedActionCheck
{
    public string Name => "Roles";

    public void Find(SbaContext ctx)
    {
        List<Permanent>? found = null;
        var permanents = ctx.Permanents;
        for (var i = 0; i < permanents.Count; i++)
        {
            var permanent = permanents[i];
            if (!permanent.IsPresentOnBattlefield || permanent.AttachedTo is null || permanent.Controller is null
                || !CurrentCharacteristics.HasSubtype(permanent, CardSubtype.Role)) continue;
            found ??= [];
            found.Add(permanent);
        }
        if (found is not { Count: > 1 }) return;

        var older = found.GroupBy(p => (Host: p.AttachedTo!, Controller: p.Controller!))
            // CR 613.7 — the one with the most recent timestamp stays.
            .SelectMany(roles => roles.OrderBy(r => r.Timestamp).SkipLast(1));

        foreach (var role in older)
        {
            AttachmentLegalityCheck.FindAuraDeparture(
                ctx, role, "its controller has a newer Role on the same permanent");
        }
    }
}
