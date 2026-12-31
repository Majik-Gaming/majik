using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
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
        0, 0,
        Subtypes: ImmutableArray.Create(CardSubtype.Phyrexian, CardSubtype.Germ),
        Colors: ImmutableArray.Create(ManaColor.Black));

    private static readonly TokenFactory.TokenSpec Rebel = new(
        2, 2, Subtypes: ImmutableArray.Create(CardSubtype.Rebel),
        Colors: ImmutableArray.Create(ManaColor.Red));

    private static readonly TokenFactory.TokenSpec Hero = new(
        1, 1, Subtypes: ImmutableArray.Create(CardSubtype.Hero));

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
        await AttachToOneOfAsync(ctx, equipment, entrants.Entrants).ConfigureAwait(false);
    }

    /// <summary>
    /// Rules 301.5c, 701.3a. Attaches <paramref name="equipment"/> to one of the
    /// tokens an instruction just made (a doubler makes more than one, and
    /// the Equipment's controller picks), if it is still the Equipment that
    /// triggered (CR 400.7). The triggered ability's controller answers an optional
    /// offer (CR 603.3a, 603.5) before the Equipment's controller chooses a bearer.
    /// </summary>
    internal static async ValueTask AttachToOneOfAsync(ResolutionContext ctx, Permanent equipment,
        IReadOnlyList<TokenFactory.TokenEntrant> entrants, Player? mayAsk = null)
    {
        if (entrants.Count == 0 || !StillEquipment(ctx, equipment)) return;

        var (first, candidates) = LegalEntrants(equipment, entrants);
        if (first is not { } bearer) return;
        // CR 603.5. With nobody to ask, the offer is taken.
        if (mayAsk is not null && ctx.DecisionsOf(mayAsk) is { } permission)
        {
            var intent = (candidates is null ? AttachmentWorth.Move(mayAsk, equipment, bearer.Card)
                : AttachmentWorth.Best(mayAsk, equipment, candidates.Keys.ToArray(), alreadyLegal: true).Gain) > 0
                    ? BotIntent.Buff : BotIntent.BenefitsOpponent;
            if (!await permission.MayAsync(mayAsk, ctx.Game, $"{equipment.Name}: attach this Equipment to the token?",
                intent, equipment.Name, ctx.Ct).ConfigureAwait(false)) return;
            if (!StillEquipment(ctx, equipment)) return;
            (first, candidates) = LegalEntrants(equipment, entrants);
            if (first is not { } stillLegal) return;
            bearer = stillLegal;
        }

        if (candidates is null)
        {
            if (bearer.Card.Ref == bearer.Object) AttachmentMove.Try(ctx, equipment, bearer.Card);
            return;
        }

        if (equipment.Controller is not { } chooser || ctx.DecisionsOf(chooser) is not { } decisions) return;
        var available = candidates.Keys.ToArray();
        // The shared public valuation supplies the default pick for both bots. Every legal entrant stays offered.
        var best = AttachmentWorth.Best(chooser, equipment, available, alreadyLegal: true).Bearer;
        if (best is not null)
        {
            var index = Array.IndexOf(available, best);
            (available[0], available[index]) = (available[index], available[0]);
        }
        var chosen = await decisions.FromBattlefieldAsync(chooser, available, BotIntent.Buff, ctx.Ct).ConfigureAwait(false);
        if (StillEquipment(ctx, equipment) && chosen is Permanent picked
            && candidates.TryGetValue(picked, out var reference) && picked.Ref == reference)
            AttachmentMove.Try(ctx, equipment, picked);
    }

    private static (TokenFactory.TokenEntrant? First, Dictionary<ICard, ObjectRef>? Candidates) LegalEntrants(
        Permanent equipment, IReadOnlyList<TokenFactory.TokenEntrant> entrants)
    {
        TokenFactory.TokenEntrant? first = null;
        Dictionary<ICard, ObjectRef>? candidates = null;
        foreach (var entry in entrants)
        {
            if (!LegalBearer(equipment, entry)) continue;
            if (first is not { } previous)
                first = entry;
            else
            {
                candidates ??= new() { [previous.Card] = previous.Object };
                candidates.Add(entry.Card, entry.Object);
            }
        }
        return (first, candidates);
    }

    private static bool StillEquipment(ResolutionContext ctx, Permanent equipment) =>
        ctx.SourceIsStillThatPermanent(equipment) && CurrentCharacteristics.HasSubtype(equipment, CardSubtype.Equipment);

    private static bool LegalBearer(Permanent equipment, TokenFactory.TokenEntrant entrant) =>
        entrant.Card.Ref == entrant.Object && AttachmentLegalityCheck.IsLegalEquipmentBearer(equipment, entrant.Card);
}
