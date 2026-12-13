using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Rules.Sba.Checks;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>Rules 702.92a, 702.163a, 702.182a. The Equipment enters, creates a token, and attaches itself to a bearer.</summary>
internal static class EquipmentEntry
{
    internal const string LivingWeapon = "Living weapon";
    internal const string ForMirrodin = "For Mirrodin!";
    internal const string JobSelect = "Job select";

    // CR 111.4: these tokens take their names from their creature subtypes.
    internal static readonly TokenFactory.TokenSpec PhyrexianGerm = new(
        "Phyrexian Germ Token", 0, 0,
        Subtypes: ImmutableArray.Create(CardSubtype.Phyrexian, CardSubtype.Germ),
        Colors: ImmutableArray.Create(ManaColor.Black));

    private static readonly TokenFactory.TokenSpec Rebel = new(
        "Rebel Token", 2, 2, Subtypes: ImmutableArray.Create(CardSubtype.Rebel),
        Colors: ImmutableArray.Create(ManaColor.Red));

    private static readonly TokenFactory.TokenSpec Hero = new(
        "Hero Token", 1, 1, Subtypes: ImmutableArray.Create(CardSubtype.Hero));

    internal static TokenFactory.TokenSpec? PrintedToken(string keyword) => keyword switch
    {
        LivingWeapon => PhyrexianGerm,
        ForMirrodin => Rebel,
        JobSelect => Hero,
        _ => null,
    };

    internal static TriggeredAbility Build(Permanent source, Player controller, string keyword, TokenFactory.TokenSpec token) =>
        new(source, controller, Triggers.OnEnterBattlefieldSelf(source),
            effects: [new Effect(keyword, ctx => CreateAndAttachAsync(ctx, token))],
            activeZones: [ZoneType.Battlefield]) { KeywordName = keyword };

    internal static async ValueTask CreateAndAttachAsync(ResolutionContext ctx, TokenFactory.TokenSpec token)
    {
        if (ctx.Source is not { } equipment) return;
        // Rule 113.7a, 603.3a. Creation uses the firing's controller even after the source leaves.
        var entrants = await TokenFactory.CreateEntrantsAsync(token, ctx.You(equipment), ctx).ConfigureAwait(false);
        if (entrants.Count == 0 || !StillEquipment(ctx, equipment)) return;

        TokenFactory.TokenEntrant? first = null;
        List<ICard>? candidates = null;
        foreach (var entry in entrants)
        {
            if (!LegalBearer(equipment, entry)) continue;
            if (first is not { } previous)
                first = entry;
            else
            {
                candidates ??= [previous.Card];
                candidates.Add(entry.Card);
            }
        }

        if (first is not { } bearer) return;
        if (candidates is null)
        {
            equipment.AttachTo(bearer.Card);
            return;
        }

        // Rule 701.3, 701.7. The Equipment's current controller makes this untargeted choice.
        if (equipment.Controller is not { } chooser || ctx.DecisionsOf(chooser) is not { } decisions) return;
        var chosen = await decisions.FromBattlefieldAsync(chooser, candidates, BotIntent.Buff, ctx.Ct).ConfigureAwait(false);
        if (!StillEquipment(ctx, equipment)) return;
        foreach (var entry in entrants)
        {
            if (!ReferenceEquals(entry.Card, chosen) || !LegalBearer(equipment, entry)) continue;
            equipment.AttachTo(entry.Card);
            return;
        }
    }

    private static bool StillEquipment(ResolutionContext ctx, Permanent equipment) =>
        ctx.SourceIsStillThatPermanent(equipment) && CurrentTypes.HasSubtype(equipment, CardSubtype.Equipment);

    private static bool LegalBearer(Permanent equipment, TokenFactory.TokenEntrant entrant) =>
        entrant.Card.Ref == entrant.Object && AttachmentLegalityCheck.IsLegalEquipmentBearer(equipment, entrant.Card);
}
