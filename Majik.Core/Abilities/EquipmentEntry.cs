using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Rules.Sba.Checks;
using Majik.Core.Tokens;
using Majik.Core.Simulation;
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

    internal static TriggeredAbility Build(Permanent source, Player controller, string keyword,
        TokenFactory.TokenSpec token, TriggerIdentity? restored = null) =>
        new(restored, source, controller, Triggers.OnEnterBattlefieldSelf(source),
            effects: [new Effect(keyword, ctx => CreateAndAttachAsync(ctx, token))],
            activeZones: [ZoneType.Battlefield])
        {
            KeywordName = keyword,
            Program = PrintedToken(keyword) == token ? TriggerProgram.OfKeyword(keyword) : null,
        };

    internal static async ValueTask CreateAndAttachAsync(ResolutionContext ctx, TokenFactory.TokenSpec token)
    {
        if (ctx.Source is not { } equipment) return;
        // Rule 113.7a, 603.3a. Creation uses the firing's controller even after the source leaves.
        var entrants = await TokenFactory.CreateEntrantsAsync(token, ctx.You(equipment), ctx).ConfigureAwait(false);
        // Rule 701.3, 701.7. The Equipment's current controller makes the untargeted choice.
        await AttachToOneOfAsync(ctx, equipment, entrants, equipment.Controller).ConfigureAwait(false);
    }

    /// <summary>
    /// Rules 301.5c, 701.3a. Attaches <paramref name="equipment"/> to one of the
    /// tokens an instruction just made (a doubler makes more than one, and
    /// <paramref name="chooser"/> picks), if it is still the Equipment that
    /// triggered (CR 400.7). <paramref name="may"/> is the "you may" question,
    /// asked of <paramref name="chooser"/> first; null when the attaching is
    /// not optional.
    /// </summary>
    internal static async ValueTask AttachToOneOfAsync(ResolutionContext ctx, Permanent equipment,
        IReadOnlyList<TokenFactory.TokenEntrant> entrants, Player? chooser, string? may = null)
    {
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
        var decisions = chooser is null ? null : ctx.DecisionsOf(chooser);
        // CR 603.5. With nobody to ask, the offer is taken.
        if (may is not null && decisions is not null
            && !await decisions.MayAsync(chooser!, ctx.Game, may, BotIntent.Buff, equipment.Name, ctx.Ct).ConfigureAwait(false))
            return;

        var chosen = (ICard)bearer.Card;
        if (candidates is not null)
        {
            if (decisions is null) return;
            chosen = await decisions.FromBattlefieldAsync(chooser!, candidates, BotIntent.Buff, ctx.Ct).ConfigureAwait(false);
        }

        // The seat was asked: the Equipment and the token are read again.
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
