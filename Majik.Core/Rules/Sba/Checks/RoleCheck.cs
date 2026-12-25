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

    public ValueTask<bool> ExecuteAsync(SbaContext ctx) => ValueTask.FromResult(Execute(ctx));

    private static bool Execute(SbaContext ctx)
    {
        var older = ctx.Permanents
            .Where(p => p.Zone == ZoneType.Battlefield && p.AttachedTo is not null && p.Controller is not null
                && CurrentTypes.HasSubtype(p, CardSubtype.Role))
            .GroupBy(p => (Host: p.AttachedTo!, Controller: p.Controller!))
            .Where(roles => roles.Count() > 1)
            // CR 613.7 — the one with the most recent timestamp stays.
            .SelectMany(roles => roles.OrderBy(r => r.Timestamp).SkipLast(1))
            .ToList();

        foreach (var role in older)
        {
            role.Unattach();
            AttachmentLegalityCheck.MoveAuraToGraveyard(
                ctx, role, "its controller has a newer Role on the same permanent");
        }
        return older.Count > 0;
    }
}
