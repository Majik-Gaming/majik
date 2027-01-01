using Majik.Core.CardData.Adventures;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game.Offering;

/// <summary>
/// One way to cast one card (CR 601.2b: the player announces which
/// alternative cost, if any, they will pay). Carries the engine objects the
/// cast needs.
/// </summary>
internal sealed record CastOption(
    string Id,
    ICard Card,
    ZoneType Zone,
    string Kind,
    ManaCost ManaCost,
    string Label,
    IAlternativeCost? Alternative,
    IReadOnlyList<IAdditionalCost>? Additional,
    bool? BackFace = null)
{
    internal bool? LibraryHaste { get; init; }
    internal string? ZonePermissionId { get; init; }
    internal int PermissionLife { get; init; }
    internal bool PricedPermission { get; init; }

    internal bool SpendsOtherPermanents { get; init; }
    internal bool HasOptionalPrice => Additional?.Any(cost => cost is OptionalCastPayment or KickerPayment) == true;

    // Keep the face and additional-cost kinds already used by replay. A
    // permission-backed cast at the mana cost or a newly offered alternative
    // identifies its source zone; the label describes the choice of cost.
    internal string OfferedKind => (ZonePermissionId, Zone, Kind) switch
    {
        (null, _, _) => Kind,
        (_, _, _) when Alternative is PrintedAlternativeCost { Spec.Keyword: not (null or AlternativePriceKeyword.Spectacle) } => Kind,
        (_, _, CastOptions.BackFaceKind or CastOptions.AdventureKind or CastOptions.SplitHalfKind
            or CastOptions.KickedKind or CastOptions.OffspringKind or CastOptions.MorphKind) => Kind,
        (not null, ZoneType.Exile, _) => CastOptions.FromExileKind,
        (not null, ZoneType.Graveyard, _) => CastOptions.FromGraveyardKind,
        _ => Kind,
    };

    // CR 601.2b, 601.2h. Convoke and improvise are ways to pay mana that the player chooses
    // later, not costs the cast option commits them to. Harmonize likewise asks before tapping.
    internal CastOption WithCosts(CastProposal proposal)
    {
        var option = proposal.PayableOfferPrice is { } manaPrice ? this with { ManaCost = manaPrice } : this;
        string? label = null;
        foreach (var part in proposal.Additional)
            if (part.SpendsOtherPermanent(Card)) Add(part);
        if (proposal.Alternative?.PermissionCost is { } price && price.SpendsOtherPermanent(Card))
            Add(price);
        return label is null ? option : option with { SpendsOtherPermanents = true, Label = label };

        void Add(ICastCost cost)
        {
            // A printed alternative, flashback or grant can already say what goes.
            label ??= Label;
            var text = string.IsNullOrWhiteSpace(cost.Description) ? "Uses another permanent" : cost.Description;
            if (!label.Contains(text, StringComparison.OrdinalIgnoreCase))
                label += $" — {char.ToUpperInvariant(text[0])}{text[1..]}";
            // A lone sacrifice is paid without a picker. Name only a visible permanent, and
            // never look in the hand or choose an object on the player's behalf (CR 701.21a).
            var caster = proposal.Caster;
            var candidate = cost switch
            {
                IChooseCostOption => null,
                IObjectSelectionCost selected => selected.Selection.LoneSacrifice(caster),
                ISacrificeChoiceCost { SacrificeCount: 1 } sacrifice =>
                    sacrifice.EligiblePermanents(caster) is [var one] ? one : null,
                PrintedAlternativeCost { Spec.Parts: [{ FromHand: false, Count: 1 }] } alternative =>
                    alternative.Eligible(0, Card, caster) is [var one] ? one : null,
                _ => null,
            };
            if (candidate is Permanent { IsFaceDown: false } only && !text.Contains(only.Name, StringComparison.Ordinal))
                label += $" ({only.Name})";
        }
    }

    internal FaceSelection? SelectedFace => Alternative is FaceDownCastCost ? null : BackFace switch
    {
        true => FaceSelection.Back,
        false => FaceSelection.Front,
        null => CastFaces.For(Card, Alternative)?.Selection,
    };
}

/// <summary>
/// Enumerates the ways a player could cast each card, before feasibility
/// (timing, cost, targets: <see cref="OfferDryRun"/> filters). The one list of
/// them: the priority offer reads it, and so does a cast an effect makes while
/// it resolves (<see cref="WhileResolving"/>; CR 608.2g, #5211). Ids are unique per card and stable across replays (they name a
/// way, plus the pitched card's id for a pitch cost).
/// </summary>
internal static class CastOptions
{
    public const string NormalKind = "Normal";
    public const string MorphKind = "Morph";
    public const string FlashbackKind = "Flashback";
    public const string PitchKind = "Pitch";
    /// <summary>CR 118.9 — cast for the card's printed "You may [cost] rather
    /// than pay this spell's mana cost". One option; what the cost takes
    /// (cards from hand, permanents) is asked as the spell is cast.</summary>
    public const string AlternativeKind = "Alternative";
    public const string AlternativeId = "alternative";
    public const string FromExileKind = "FromExile";
    /// <summary>CR 601.3 — cast from a graveyard because an effect allows
    /// it.</summary>
    public const string FromGraveyardKind = "FromGraveyard";
    /// <summary>CR 118.9 — cast from the top of the library by paying what the
    /// permission asks instead of the mana cost. A library-top cast for the
    /// card's own costs has the same kinds as from the hand.</summary>
    public const string FromLibraryTopKind = "FromLibraryTop";
    /// <summary>The back face of a modal double-faced card in hand: a land
    /// face is played, a spell face is cast.</summary>
    public const string BackFaceKind = "BackFace";
    /// <summary>CR 702.62a — suspend the card from hand (exile it with time
    /// counters); a special action, not a cast (CR 116.2f).</summary>
    public const string SuspendKind = "Suspend";
    public const string SuspendId = "suspend";
    /// <summary>CR 702.33 — cast with the kicker paid.</summary>
    public const string KickedKind = "Kicked";
    /// <summary>CR 702.74 — cast for the evoke cost.</summary>
    public const string EvokeKind = "Evoke";
    /// <summary>CR 702.109 — cast for the dash cost.</summary>
    public const string DashKind = "Dash";
    /// <summary>CR 702.152 — cast for the blitz cost.</summary>
    public const string BlitzKind = "Blitz";
    /// <summary>CR 702.185 — cast for the warp cost.</summary>
    public const string WarpKind = "Warp";
    /// <summary>CR 702.137 — cast for the spectacle cost.</summary>
    public const string SpectacleKind = "Spectacle";
    /// <summary>One half of a split card (CR 709.3).</summary>
    public const string SplitHalfKind = "SplitHalf";
    /// <summary>Both halves of a split card with fuse (CR 702.102).</summary>
    public const string FuseKind = "Fuse";
    /// <summary>An adventurer card's adventure (CR 716.3).</summary>
    public const string AdventureKind = "Adventure";

    /// <summary>CR 702.138 — cast from the graveyard for the escape cost.</summary>
    public const string EscapeKind = "Escape";
    public const string EscapeId = "escape";
    /// <summary>An escape cost an effect gives the card (Underworld Breach).</summary>
    public const string GrantedEscapeId = "escape-granted";

    /// <summary>CR 702.180 — cast from the graveyard for the harmonize cost;
    /// the creature to tap is asked as the spell is cast.</summary>
    public const string HarmonizeKind = "Harmonize";
    public const string HarmonizeId = "harmonize";

    public const string NormalId = "normal";
    public const string FlashbackId = "flashback";
    public const string StaticFlashbackId = "flashback-static";
    public const string GrantedFlashbackId = "flashback-granted";
    /// <summary>A free flashback an effect gives a card that was also given one
    /// at its mana cost (CR 702.34, 601.2b: the caster chooses).</summary>
    public const string GrantedFreeFlashbackId = "flashback-granted-free";
    public const string FromExileId = PlayPermissions.ExileWayId;
    public const string BackFaceId = "back-face";
    public const string SplitLeftId = "split-left";
    public const string SplitRightId = "split-right";
    public const string FuseId = "fuse";
    public const string AdventureId = "adventure";
    public const string PitchIdPrefix = "pitch:";
    public const string KickedId = "kicked";
    internal const string OffspringKind = "Offspring";
    internal const string OffspringIdSuffix = "-offspring:";

    public const string SpectacleId = "spectacle";

    /// <summary>Brace form ("{2}{R}"); "{0}" for a cost of no mana.</summary>
    public static string Braces(ManaCost cost) =>
        cost.ToBraceString() is { Length: > 0 } braced ? braced : "{0}";

    private static string LowerFirst(string text) =>
        text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    /// <param name="only">Read the ways of this one card and no other, for a caller that asks about one card of a
    /// full hand; null: every card's, the land plays with them.</param>
    public static IEnumerable<CastOption> Candidates(Player self, GameContext ctx, ICard? only = null)
    {
        foreach (var card in self.Zones.Hand.GetCards())
        {
            if (only is not null && !ReferenceEquals(card, only)) continue;
            if (FaceDownCastCost.Of(card) is { } faceDown && WithTotalCost(FaceDown(card, faceDown), self, ctx) is { } morph)
                yield return morph;
            if (OnlyPlaysAsLand(card)) continue;
            foreach (var option in FromHand(card, self, ctx))
            {
                if (WithTotalCost(option, self, ctx) is { } priced) yield return priced;
                foreach (var way in ExtraVariants(option))
                    if (WithTotalCost(way, self, ctx) is { } paid) yield return paid;
            }
        }
        foreach (var card in self.Zones.Graveyard.GetCards())
        {
            if (only is not null && !ReferenceEquals(card, only)) continue;
            foreach (var option in FromGraveyard(card, self, ctx))
            {
                if (WithTotalCost(option, self, ctx) is { } priced) yield return priced;
                foreach (var way in ExtraVariants(option))
                    if (WithTotalCost(way, self, ctx) is { } paid) yield return paid;
            }
        }
        if (only is null && ctx.LandPlayAvailable)
            foreach (var card in PlayPermissions.Lands(self, ctx.AllPlayers, ctx.ActivePlayer, backFace: true))
                yield return BackLand(card, ((Card)card).MdfcState!.CastableBackFace!.Name, $" {FromZone(card.Zone)}");

        foreach (var option in Permitted(self, ctx))
        {
            if (only is not null && !ReferenceEquals(option.Card, only)) continue;
            if (WithTotalCost(option, self, ctx) is { } priced) yield return priced;
            foreach (var way in ExtraVariants(option))
                if (WithTotalCost(way, self, ctx) is { } paid) yield return paid;
        }
    }

    /// <summary>
    /// CR 608.2g / 601.2b — the ways to cast <paramref name="card"/> while an
    /// effect resolves: the card's own, as from the hand, less what is not a
    /// cast there (suspend, a land face). Fuse is available only from the hand
    /// (CR 702.102a). A cast without paying the mana cost takes no other
    /// alternative cost (CR 118.9a): what is left is the choice of face and the
    /// additional costs, each for <paramref name="free"/>.
    /// </summary>
    /// <param name="free">The price of a cast without paying the mana cost;
    /// null: the card's costs are paid.</param>
    internal static IEnumerable<CastOption> WhileResolving(
        ICard card, Player self, GameContext ctx, CastFromExileAlternativeCost? free)
    {
        if (free is null && FaceDownCastCost.Of(card) is { } faceDown) yield return FaceDown(card, faceDown);
        if (OnlyPlaysAsLand(card)) yield break;
        foreach (var option in FromHand(card, self, ctx))
        {
            if (option.Kind == SuspendKind || option.Kind == FuseKind && card.Zone != ZoneType.Hand) continue;
            if (option.Kind is BackFaceKind && card is Card { MdfcState.CastableBackFace.IsLand: true }) continue;
            if (free is null)
            {
                yield return option;
                continue;
            }
            var price = option.Alternative switch
            {
                null => free,
                RoomDoorCastCost door => door with { WithoutPayingManaCost = true },
                SplitCardCastCost half => new SplitCardCastCost(half.Spec, half.Fused) { WithoutPayingManaCost = true },
                AdventureAlternativeCost { Spec: { } adventure } =>
                    (IAlternativeCost)new AdventureAlternativeCost(adventure) { WithoutPayingManaCost = true },
                _ => null,
            };
            if (price is not null)
            {
                yield return option with { Alternative = price };
            }
        }
    }

    // All routes announce their optional costs here (CR 118.9d, 601.2b).
    internal static IEnumerable<CastOption> Variants(CastOption option)
    {
        yield return option;
        foreach (var paid in ExtraVariants(option)) yield return paid;
    }

    internal static IEnumerable<CastOption> ExtraVariants(CastOption option)
    {
        if (option.Card is not Card { PrintedKickers.IsEmpty: false }
            || option.Kind is SuspendKind or MorphKind or SplitHalfKind or FuseKind
            || option.BackFace == true || option.Alternative is IFaceCastCost or FaceDownCastCost)
            return OtherVariants(option);
        return WithKickerVariants(option);
    }

    private static IEnumerable<CastOption> WithKickerVariants(CastOption option)
    {
        foreach (var extra in OtherVariants(option)) yield return extra;
        foreach (var kicked in KickerVariants.Expand(option))
        {
            yield return kicked;
            foreach (var extra in OtherVariants(kicked)) yield return extra;
        }
    }

    private static IEnumerable<CastOption> OtherVariants(CastOption option)
    {
        var offspring = OffspringVariants(option);
        if (option.Kind is SuspendKind or MorphKind
            || option.Card is not Card card || option.Alternative is FaceDownCastCost) return offspring;

        var face = OptionalCastPriceDef.FaceOf(card, option.SelectedFace);
        return face is not null && OptionalCastPriceDef.Of(face) is { } price
            ? PaidVariants(option, card, offspring, price, face.Spell?.Effect as EffectDef.Modal) : offspring;
    }

    private static IEnumerable<CastOption> PaidVariants(CastOption option, Card card, IEnumerable<CastOption> offspring,
        OptionalCastPriceDef price, EffectDef.Modal? modal)
    {
        foreach (var way in offspring) yield return way;
        var max = price.Kind == OptionalPriceKind.Escalate && modal is not null ? modal.Max - 1 : 1;
        for (var times = 1; times <= max; times++)
        {
            var payment = new OptionalCastPayment(card.Ref, price, times);
            var kind = price.Kind.ToString();
            var id = kind.ToLowerInvariant();
            var label = payment.Description;
            if (price.Kind == OptionalPriceKind.Escalate)
            {
                id += "-" + (times + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                label += $" for {times + 1} modes";
            }
            yield return option with
            {
                Id = Suffix(option.Id, id), Kind = kind, Label = $"{option.Label}, {label}",
                Additional = [.. option.Additional ?? [], payment],
            };
        }

        static string Suffix(string id, string suffix) =>
            id.EndsWith(PlayPermissions.TopHasteWaySuffix, StringComparison.Ordinal)
                ? $"{id[..^PlayPermissions.TopHasteWaySuffix.Length]}-{suffix}{PlayPermissions.TopHasteWaySuffix}"
                : $"{id}-{suffix}";
    }

    // CR 118.8, 118.9d and 702.175b. A caster may select each linked payment once,
    // in combination with the other announced costs of this way to cast.
    private static IEnumerable<CastOption> OffspringVariants(CastOption option)
    {
        var printed = PrintedCastCosts.Offspring(option.Card);
        return printed.IsEmpty || option.BackFace == true
            || option.Kind is SuspendKind or SplitHalfKind or FuseKind
            || option.Alternative is FaceDownCastCost or AdventureAlternativeCost or CastConvertedCost
            ? Array.Empty<CastOption>()
            : OffspringSelections(option, printed);
    }

    private static IEnumerable<CastOption> OffspringSelections(CastOption option,
        System.Collections.Immutable.ImmutableArray<OffspringPayment> printed)
    {
        var choices = new List<CastOption> { option };
        foreach (var payment in printed)
        {
            var count = choices.Count;
            var cost = payment.OfferFor(option.Card);
            var label = $"Offspring {Braces(cost.Cost)}";
            if (printed.Length > 1) label += $" (instance {payment.Instance + 1})";
            for (var i = 0; i < count; i++)
            {
                var prefix = choices[i];
                var first = i == 0;
                var haste = prefix.Id.EndsWith(PlayPermissions.TopHasteWaySuffix, StringComparison.Ordinal);
                var id = haste ? prefix.Id[..^PlayPermissions.TopHasteWaySuffix.Length] : prefix.Id;
                var paid = prefix with
                {
                    Id = id + (first ? OffspringIdSuffix : ",") + payment.Instance.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + (haste ? PlayPermissions.TopHasteWaySuffix : ""),
                    Kind = OffspringKind,
                    Label = $"{prefix.Label}, {label}",
                    Additional = [.. prefix.Additional ?? [], cost],
                };
                choices.Add(paid);
                yield return paid;
            }
        }
    }

    /// <summary>CR 118.9 — the one way an effect that names its own price casts
    /// <paramref name="card"/> (madness, CR 702.35a).</summary>
    internal static CastOption ForPrice(ICard card, IAlternativeCost price) =>
        new("cast-for-price", card, card.Zone, AlternativeKind, price.AlternativeManaCost,
            $"Cast {card.Name} for {price.Description}", price, Additional: null);

    /// <summary>CR 712.8a — the one way to cast <paramref name="card"/> transformed: its back
    /// face, if it is a transforming double-faced card.</summary>
    internal static IEnumerable<CastOption> Transformed(ICard card)
    {
        if (card is not Card { PrintedDefinition: { Layout: Definitions.Layout.Transform, Faces.Count: 2 } print }) yield break;
        var way = new CastTransformedCost(print);
        yield return new CastOption("cast-transformed", card, card.Zone, AlternativeKind, way.AlternativeManaCost,
            way.Description, way, Additional: null);
    }

    /// <summary>
    /// CR 601.3 — the casts an effect permits from outside the hand
    /// (<see cref="PlayPermissions.Casts"/>): the top of the library, a
    /// graveyard, exile.
    /// </summary>
    internal static IEnumerable<CastOption> Permitted(Player self, GameContext ctx) =>
        PlayPermissions.Casts(self, ctx.AllPlayers, ctx.ActivePlayer, ctx.TurnNumber)
            .SelectMany(permitted => From(permitted, self, ctx));

    private static IEnumerable<CastOption> From(PermittedCast permitted, Player self, GameContext ctx)
    {
        var card = permitted.Card;
        if (FaceDownCastCost.CanUse(permitted) && FaceDownCastCost.Of(card) is { } faceDown)
        {
            yield return FaceDown(card, faceDown with { Grant = permitted }) with
            { ZonePermissionId = permitted.Id };
        }
        if (permitted.Cost is null)
        {
            if (OnlyPlaysAsLand(card)) yield break;
            // The card's own costs, as from the hand (CR 118.9a), faces included:
            // an adventure (CR 716.3), a split card's half (CR 709.3) and a
            // modal double-faced card's back spell face (CR 712.6) are cast
            // from any zone the card may be. Whether a permission's filter
            // lets the spell be cast as that face is CastFrom's question
            // (CR 601.3e), asked by the dry run. Suspend is not a cast, and
            // fuse is the hand's alone (CR 702.102a).
            var from = FromZone(permitted.Zone);
            foreach (var option in FromHand(card, self, ctx))
            {
                if (option.Kind is SuspendKind or FuseKind) continue;
                if (option.Kind is BackFaceKind && card is Card { MdfcState.CastableBackFace.IsLand: true }) continue;
                if (permitted.NotItsInset && option.Alternative is AdventureAlternativeCost) continue;

                // Keep the existing command ids for casts of the card's faces and its kicker.
                var zoneId = permitted.Zone is ZoneType.Exile or ZoneType.Graveyard;
                var id = !zoneId ? option.Id
                    : option.Id == NormalId ? permitted.Id : $"{permitted.Id}-{option.Id}";
                var label = Sourced(option, from);
                if (zoneId && option.Kind == NormalKind)
                    label += $" for {Braces(option.ManaCost)}";
                var life = permitted.GraveyardTerms?.LifeCost ?? 0;
                var rider = permitted.GraveyardTerms switch
                {
                    { PaysPrintedCost: true } when card is Card { PrintedGraveyardCastCost: { } printed } => $" and {printed}",
                    { AdditionalCost: { } added } => $" and {added().Description}",
                    _ => "",
                };
                yield return option with
                {
                    Id = permitted.GrantsCastHaste ? id + PlayPermissions.TopHasteWaySuffix : id,
                    Zone = permitted.Zone,
                    Label = label + (permitted.GrantsCastHaste ? " with haste" : "")
                        + (life > 0 ? $" and pay {life} life" : "") + rider,
                    LibraryHaste = permitted.Zone == ZoneType.Library ? permitted.GrantsCastHaste : null,
                    ZonePermissionId = permitted.Id,
                    PermissionLife = life,
                };
            }
            yield break;
        }

        if (OnlyPlaysAsLand(card)) yield break;
        // A permission with a price of its own offers each spell of the card at
        // that price for it (CR 709.3, 712.6, 716.3, 716.3a): which a filter
        // lets be cast is CastFrom's question (CR 601.3e), asked by the dry run.
        foreach (var way in FromHand(card, self, ctx))
        {
            if (!IsSpellOfTheCard(way, card)) continue;
            if (way.Alternative is AdventureAlternativeCost && permitted.NotItsInset) continue;
            foreach (var option in Priced(permitted, way, self)) yield return option;
        }
    }

    // One spell of a card, cast under a priced permission.
    private static IEnumerable<CastOption> Priced(PermittedCast permitted, CastOption way, Player self)
    {
        var card = permitted.Card;
        var face = way.BackFace == true ? CastFaces.BackFace(card, self) : CastFaces.For(card, way.Alternative);
        IAlternativeCost price;
        using (face is not null && card is Card concrete ? concrete.ReadAsFace(face) : null)
            price = permitted.PriceNow?.Invoke() ?? permitted.Cost!;
        var cost = ForSpell(way.Alternative, price);

        // The card's own spell, or the face of a split card, inset or back face.
        var own = way.Kind == NormalKind && way.BackFace != true;
        var mana = cost.AlternativeManaCost;
        var name = own ? card.Name : face?.Name ?? card.Name;
        var (kind, label) = permitted.Zone switch
        {
            // A keyword's price is told by the keyword's own kind and words, in whatever zone it is paid.
            _ when price is PrintedAlternativeCost { Spec: var spec } && TurnCastPrice.Of(spec.Keyword) is { } row
                => (row.Kind, $"Cast {name} {FromZone(permitted.Zone)}: {row.OfferPrice(spec)}"),
            ZoneType.Library => (FromLibraryTopKind,
                $"Cast {name} from the top of your library: {LowerFirst(price.Description)}"),
            ZoneType.Graveyard => (FromGraveyardKind,
                $"Cast {name} from the graveyard for {Braces(mana)}"
                + (price is MayhemAlternativeCost ? " (Mayhem)" : "")
                + (price is GraveyardCastAlternativeCost { LifeCost: > 0 and var life } ? $" and pay {life} life" : "")
                // CR 118.8 — the card's own "by … in addition to".
                + (price is GraveyardCastAlternativeCost { AdditionalCost: { } added }
                    ? $" and {added().Description}" : "")
                + (price is GraveyardCastAlternativeCost { PaysPrintedCost: true }
                    && card is Card { PrintedGraveyardCastCost: { Length: > 0 } printed } ? $" and {printed}" : "")),
            _ => (FromExileKind, $"Cast {name} from exile for {Braces(mana)}"),
        };
        var id = own ? permitted.Id : $"{permitted.Id}-{way.Id}";
        var option = new CastOption(id, card, permitted.Zone, own ? kind : way.Kind, mana, label, cost,
            Additional: null, way.BackFace) { ZonePermissionId = permitted.Id, PricedPermission = true };
        yield return option;
    }

    /// <summary>
    /// CR 601.2f — the option's cost is the total the mana prompt asks for and
    /// the payment pays: <see cref="CostReduction.TotalCost"/>, the same call
    /// the cast dispatchers make, from the option's base (the mana cost, a
    /// face's cost, or the alternative cost) plus a kicker, with increases,
    /// reductions and minimums (issue 3779). A land face is played, not cast,
    /// and keeps no cost. Null when the cost cannot be computed (the option is
    /// then not offered).
    /// </summary>
    private static CastOption? WithTotalCost(CastOption option, Player self, GameContext ctx)
    {
        if (option is { Kind: BackFaceKind, ManaCost.IsZero: true } && option.Card is Card { MdfcState.CastableBackFace.IsLand: true })
            return option;
        try
        {
            return option with { ManaCost = TotalCostOf(option, self, ctx) };
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>CR 601.2f — the total cost of <paramref name="option"/> with
    /// <paramref name="x"/> announced (null: X not yet counted).</summary>
    internal static ManaCost TotalCostOf(CastOption option, Player self, GameContext ctx, int? x = null)
    {
        // CR 601.2a, 601.2f: permission was read with the card on top. The total is set after it leaves.
        using var projected = option.Card is Card { Zone: ZoneType.Library, HeldBy: Zone { Type: ZoneType.Library } library }
            ? library.ReadWithout(option.Card)
            : null;
        var face = option.BackFace == true ? CastFaces.BackFace(option.Card, self) : CastFaces.For(option.Card, option.Alternative);
        using var exiledCast = option.Card is Card { IsExiledFaceDown: true } exiled ? exiled.ReadAsFace(face) : null;
        // A printed "or pay {N}" cost paid with mana is in the total (#4014).
        var printed = option.Alternative is FaceDownCastCost
            ? null
            : ctx.SpellDefinitions?.Invoke(option.Card, self)?.AdditionalCosts;
        return CostReduction.TotalCost(option.Card, self, ctx.AllPlayers, option.Alternative,
            PrintedCostMana.With(option.Additional, printed),
            face: face,
            xValue: x, activePlayer: ctx.ActivePlayer);
    }

    private static CastOption FaceDown(ICard card, FaceDownCastCost cost) =>
        new(cost.OptionId, card, cost.Grant?.Zone ?? ZoneType.Hand, MorphKind, cost.AlternativeManaCost,
            $"Cast {card.Name} face down (Morph)", cost, Additional: null);

    private static CastOption InsetWay(ICard card, AdventureSpec inset) =>
        new(AdventureId, card, ZoneType.Hand, AdventureKind, inset.ManaCost,
            $"Cast {inset.Name} ({(inset.Kind == InsetKind.Omen ? "omen" : "adventure")})",
            new AdventureAlternativeCost(inset), Additional: null);

    private static bool OnlyPlaysAsLand(ICard card) => CurrentCharacteristics.HasType(card, CardType.Land)
        && card is not Card { MdfcState.CanCastEitherFace: true }
        // CR 716.3 — a land with an inset is also cast, as that inset.
        && card is not Card { AdventureSpec: not null };

    private static string FromZone(ZoneType zone) => zone switch
    {
        ZoneType.Exile => "from exile",
        ZoneType.Graveyard => "from the graveyard",
        ZoneType.Command => "from the command zone",
        _ => "from the top of your library",
    };

    // The zone goes before a cost told in words ("Cast Fireblast from exile: sacrifice two Mountains ..."),
    // so that it reads as where the card is and not as part of the cost.
    private static string Sourced(CastOption option, string from) =>
        option.Kind == PitchKind ? $"Cast {option.Card.Name} {from}: {LowerFirst(option.Label)}"
        : option.Label.IndexOf($"{option.Card.Name}: ", StringComparison.Ordinal) is >= 0 and var at
            ? option.Label.Insert(at + option.Card.Name.Length, $" {from}")
        : $"{option.Label} {from}";

    private static CastOption BackLand(ICard card, string name, string from = "") =>
        new(BackFaceId, card, card.Zone, BackFaceKind, ManaCost.Zero,
            $"Play {name} (land){from}", Alternative: null, Additional: null, BackFace: true);

    private static IEnumerable<CastOption> FromHand(ICard card, Player self, GameContext ctx)
    {
        var printed = card is Card concrete ? concrete.ManaCostValue : ManaCost.Zero;

        // A modal double-faced card offers each face: the front face cast for
        // its own cost, and the back face, played as a land or cast for its
        // cost. The choice travels with the option, so no face prompt follows.
        if (card is Card { MdfcState: { CanCastEitherFace: true, CastableBackFace: { } back } })
        {
            if (!CurrentCharacteristics.HasType(card, CardType.Land))
                yield return new CastOption(NormalId, card, ZoneType.Hand, NormalKind, printed,
                    $"Cast {card.Name}", Alternative: null, Additional: null, BackFace: false);
            yield return back.IsLand
                ? BackLand(card, back.Name)
                : new CastOption(BackFaceId, card, ZoneType.Hand, BackFaceKind, ManaCost.Parse(back.ManaCost),
                    $"Cast {back.Name}", Alternative: null, Additional: null, BackFace: true);
            yield break;
        }

        // CR 305.9, 716.3 — a land is played, never cast: only its inset is.
        if (card is Card { AdventureSpec: { } landInset } && CurrentCharacteristics.HasType(card, CardType.Land))
        {
            yield return InsetWay(card, landInset);
            yield break;
        }

        // Rule 709.5. Offer doors only on the Room whose executable faces were built.
        if (card is Card room && Definitions.SelectedFaces.Physical(room) is { IsRoom: true } faces)
        {
            for (int ordinal = 0; ordinal < faces.Definition.Faces.Count; ordinal++)
            {
                if (faces.Definition.Faces[ordinal].Abilities.Count == 0) continue;
                var door = new RoomDoorCastCost(faces.Definition, ordinal);
                yield return new CastOption(ordinal == 0 ? SplitLeftId : SplitRightId, card, ZoneType.Hand,
                    SplitHalfKind, door.AlternativeManaCost, door.Description, door, Additional: null);
            }
            yield break;
        }

        // CR 709.3 — a split card offers each half: the left half is the
        // card's printed spell, the right half (and, with fuse, both halves,
        // CR 702.102) is cast for its own cost. The half travels with the
        // option, so no prompt asks which half.
        // Rule 702.127a. Reading a pair's faces does not supply its cast route.
        if (SplitCards.For(card) is { } split && CastFaces.HasSplitCastRoute(split, card))
        {
            yield return new CastOption(SplitLeftId, card, ZoneType.Hand, SplitHalfKind, split.Left.Cost,
                $"Cast {split.Left.Name}", Alternative: null, Additional: null);
            yield return new CastOption(SplitRightId, card, ZoneType.Hand, SplitHalfKind, split.Right.Cost,
                $"Cast {split.Right.Name}", new SplitCardCastCost(split, fused: false), Additional: null);
            if (card.Zone == ZoneType.Hand && CastFaces.HasFuseCastRoute(split, card))
            {
                yield return new CastOption(FuseId, card, ZoneType.Hand, FuseKind, split.FusedCost,
                    $"Cast {split.Left.Name} and {split.Right.Name} (fused)", new SplitCardCastCost(split, fused: true), Additional: null);
            }
            yield break;
        }

        yield return new CastOption(NormalId, card, ZoneType.Hand, NormalKind, printed,
            $"Cast {card.Name}", Alternative: null, Additional: null);

        // CR 601.2b, 702.74a, 702.109a. A keyword's price; the cast stages check what opens it when it is proposed.
        if (TurnCastPrice.For(card, ctx.AllPlayers, ctx.TurnState) is { } price
            && TurnCastPrice.Of(price.Spec.Keyword) is { } row
            && (!row.HandOnly || card.Zone == ZoneType.Hand))
        {
            foreach (var option in KeywordWays(card, self, row, price)) yield return option;
        }

        if (CastConvertedCost.Of(card) is { } converted)
        {
            yield return new CastOption("cast-converted", card, ZoneType.Hand, AlternativeKind, converted.AlternativeManaCost,
                $"Cast {converted.FaceName} for {Braces(converted.AlternativeManaCost)} (More Than Meets the Eye)",
                converted, Additional: null);
        }

        // CR 716.3 — an adventurer card may be cast as its adventure. When the
        // adventure resolves the card is exiled, and the adventure's caster (CR 716.3d) may cast the
        // creature from exile (offered there as a cast from exile).
        if (card is Card { AdventureSpec: { } adventure })
        {
            yield return InsetWay(card, adventure);
        }

        // CR 702.62a — suspend: rather than cast it, pay the suspend cost and
        // exile it with N time counters (a special action, CR 116.2f).
        if (PrintedCastCosts.Suspend(card) is { } suspend)
        {
            var counters = suspend.TimeCounters == 1 ? "1 time counter" : $"{suspend.TimeCounters} time counters";
            yield return new CastOption(SuspendId, card, ZoneType.Hand, SuspendKind, suspend.AlternativeManaCost,
                $"Suspend {card.Name} for {Braces(suspend.AlternativeManaCost)} ({counters})", suspend, Additional: null);
        }

        // CR 118.9 / 601.2b — the card's printed "You may [cost] rather than
        // pay this spell's mana cost": one option, and the cast asks what the
        // cost takes (the cards exiled or discarded, the permanents returned or
        // sacrificed). A Force names its card in the offer: one option per card
        // that could be exiled.
        if (PrintedCastCosts.Alternative(card) is not { } alternative) yield break;
        if (alternative.Spec.NamedPart is not { } named)
        {
            yield return new CastOption(AlternativeId, card, ZoneType.Hand, AlternativeKind, alternative.AlternativeManaCost,
                $"Cast {card.Name}: {LowerFirst(alternative.Description)}", alternative, Additional: null);
            yield break;
        }
        var lifePaid = alternative.Spec.Life > 0 ? $" and pay {alternative.Spec.Life} life" : "";
        foreach (var other in self.Zones.Hand.GetCards())
        {
            if (ReferenceEquals(other, card) || !named.Filter.Matches(other)) continue;
            yield return new CastOption(PitchIdPrefix + other.InstanceId, card, ZoneType.Hand, PitchKind,
                alternative.AlternativeManaCost, $"Exile {other.Name} from your hand{lifePaid} rather than pay {card.Name}'s mana cost",
                new PrintedAlternativeCost(alternative.Spec, other), Additional: null);
        }
    }

    // One way for a price. A price that exiles a card is one way per card that could be exiled, so the label names it
    // (CR 601.2b).
    private static IEnumerable<CastOption> KeywordWays(ICard card, Player self, TurnCastPrice row, PrintedAlternativeCost price)
    {
        var mana = price.AlternativeManaCost;
        if (price.Spec.NamedPart is { } named)
        {
            foreach (var other in self.Zones.Hand.GetCards())
            {
                if (ReferenceEquals(other, card) || !named.Filter.Matches(other)) continue;
                yield return new CastOption($"{row.Id}:{other.InstanceId}", card, ZoneType.Hand, row.Kind, mana,
                    $"{row.Kind} {card.Name}: exile {other.Name} from your hand",
                    new PrintedAlternativeCost(price.Spec, other), Additional: null);
            }
            yield break;
        }
        var life = price.Spec.Life > 0 ? $" and pay {price.Spec.Life} life" : "";
        yield return new CastOption(row.Id, card, ZoneType.Hand, row.Kind, mana,
            row.Keyword == AlternativePriceKeyword.Evoke ? $"Evoke {card.Name} for {Braces(mana)}"
            : price.Spec.Parts.Count == 0 ? $"Cast {card.Name} for its {row.Id} cost {Braces(mana)}{life}"
                : $"Cast {card.Name}: {row.OfferPrice(price.Spec)}", price, Additional: null);
    }

    internal static IEnumerable<CastOption> FromGraveyard(ICard card, Player self, GameContext ctx)
    {
        if (card is not Card concrete) yield break;

        // CR 702.34a — printed flashback. A cost of it that is not mana
        // ("sacrifice a Mountain") is added as the spell is cast (601.2b), and
        // the dry run says whether it can be paid. A flashback whose cost has a
        // part the engine cannot charge is never offered (it is reported when
        // the deck is built).
        if (PrintedCastCosts.Flashback(concrete) is { } printed)
        {
            yield return new CastOption(FlashbackId, card, ZoneType.Graveyard, FlashbackKind, printed.ManaCost,
                $"Flashback — {printed.RawCostText}",
                new FlashbackAlternativeCost(printed.ManaCost) { Origin = FlashbackOrigin.Printed }, Additional: null);
        }

        // CR 702.180a — harmonize. The creature to tap is chosen as the spell
        // is cast, so the option shows the cost before any tap.
        if (PrintedCastCosts.Harmonize(concrete) is { } harmonize)
        {
            yield return new CastOption(HarmonizeId, card, ZoneType.Graveyard, HarmonizeKind, harmonize,
                $"Harmonize {card.Name} for {Braces(harmonize)} (tap a creature to pay less)",
                new HarmonizeAlternativeCost(harmonize), Additional: null);
        }

        // CR 702.138a — escape: cast from the graveyard for the escape cost,
        // which exiles other cards of the graveyard. The player chooses those
        // cards as the spell is cast (the cost asks, like every cost that
        // exiles graveyard cards), so one option covers every choice.
        foreach (var (byEffect, escape) in PrintedCastCosts.Escapes(card))
        {
            if (byEffect) continue;
            yield return new CastOption(EscapeId, card, ZoneType.Graveyard, EscapeKind,
                escape.AlternativeManaCost, EscapeLabel(card.Name, escape), escape, Additional: null);
        }

        foreach (var option in GrantedBase(concrete, self, ctx, forecastOwnManaGrant: false)) yield return option;
    }

    private static string EscapeLabel(string name, EscapeAlternativeCost escape)
    {
        var others = escape.ExileFromGraveyardCount == 1 ? "another card" : $"{escape.ExileFromGraveyardCount} other cards";
        return $"Escape {name} for {Braces(escape.AlternativeManaCost)}: exile {others} from your graveyard";
    }

    /// <summary>
    /// The casts a flashback or escape an effect gave <paramref name="card"/>
    /// allows from the graveyard: each spell the card can be, priced for that
    /// spell (CR 702.34a, 702.138a, 709.3, 712.6, 716.3a). The one pricing of a
    /// granted cast: the offer and the bot's probes both read it. Fuse is the
    /// hand's alone (CR 702.102a).
    /// </summary>
    internal static IEnumerable<CastOption> Granted(Card card, Player self, GameContext ctx, bool forecastOwnManaGrant = false) =>
        OptionalCastPriceDef.FaceOf(card) is { } face && OptionalCastPriceDef.Of(face) is not null
            ? GrantedBase(card, self, ctx, forecastOwnManaGrant).SelectMany(Variants)
            : GrantedBase(card, self, ctx, forecastOwnManaGrant);

    private static IEnumerable<CastOption> GrantedBase(Card card, Player self, GameContext ctx, bool forecastOwnManaGrant)
    {
        var liveFlashback = ContinuousEffectsService.HasStaticFlashbackProvider(self);
        if ((!forecastOwnManaGrant && !liveFlashback && card is
                { RuntimeFlashbackChargesItsManaCost: false, RuntimeFreeFlashback: false, RuntimeEscapeExileCount: null })
            || OnlyPlaysAsLand(card))
        {
            return [];
        }
        var options = new List<CastOption>();
        foreach (var way in FromHand(card, self, ctx))
        {
            if (!IsSpellOfTheCard(way, card)) continue;
            var face = way.BackFace == true ? CastFaces.BackFace(card, self) : CastFaces.For(card, way.Alternative);
            using var asCast = face is null ? null : card.ReadAsFace(face);
            var own = way.Kind == NormalKind && way.BackFace != true;
            var faceName = own ? null : face?.Name;
            foreach (var (id, kind, label, price) in GrantedPrices(card, faceName, liveFlashback, forecastOwnManaGrant))
            {
                // CR 702.34a — the judge's own reading of this price. One that
                // can't be paid (CR 118.6) is listed: the dry run refuses it.
                if (!CastCosts.IsOwnGraveyardWay(card, self, price, forecastOwnManaGrant)) continue;
                var cost = ForSpell(way.Alternative, price);
                var option = new CastOption(own ? id : $"{id}-{way.Id}", card, ZoneType.Graveyard, kind,
                    cost.AlternativeManaCost, label, cost, Additional: null, way.BackFace);
                options.Add(option);
            }
        }
        return options;
    }

    // The granted prices of the spell the card reads as now.
    private static IEnumerable<(string Id, string Kind, string Label, IAlternativeCost Price)> GrantedPrices(
        Card card, string? faceName, bool liveFlashback, bool forecastOwnManaGrant)
    {
        if (!forecastOwnManaGrant)
            foreach (var (byEffect, escape) in PrintedCastCosts.Escapes(card))
                if (byEffect) yield return (GrantedEscapeId, EscapeKind, EscapeLabel(faceName ?? card.Name, escape), escape);
        var spell = faceName is null ? "" : $" {faceName}";
        // With a free grant, a pay-zero grant is equivalent, and the free grant also works for a card with no mana cost.
        var paid = forecastOwnManaGrant || card.RuntimeFlashbackChargesItsManaCost
            && (!card.RuntimeFreeFlashback || !card.ManaCostValue.IsZero);
        if (paid)
        {
            var mana = card.ManaCostValue;
            yield return (GrantedFlashbackId, FlashbackKind, $"Flashback{spell} {Braces(mana)}",
                new FlashbackAlternativeCost(mana) { Origin = FlashbackOrigin.TemporaryMana });
        }
        if (forecastOwnManaGrant) yield break;
        if (card.RuntimeFreeFlashback)
        {
            // Keep the historical ID when a free grant is the card's only temporary flashback.
            var id = paid ? GrantedFreeFlashbackId : GrantedFlashbackId;
            yield return (id, FlashbackKind, $"Flashback{spell} without paying its mana cost",
                new FlashbackAlternativeCost(ManaCost.Zero) { Origin = FlashbackOrigin.TemporaryFree });
        }
        // CR 702.34a, 118.9a. A temporary grant at the mana cost gives this same cast, so it is offered once.
        if (liveFlashback && !card.RuntimeFlashbackChargesItsManaCost)
        {
            var mana = card.ManaCostValue;
            yield return (StaticFlashbackId, FlashbackKind, $"Flashback{spell} {Braces(mana)}",
                new FlashbackAlternativeCost(mana) { Origin = FlashbackOrigin.Static });
        }
    }

    // CR 709.3, 712.6, 716.3 — the spells a card can be; suspend, a land face,
    // fuse and the costs of a hand cast are not.
    private static bool IsSpellOfTheCard(CastOption way, ICard card) =>
        way.Kind is NormalKind or SplitHalfKind or AdventureKind or BackFaceKind
        && !(way.Kind == BackFaceKind && card is Card { MdfcState.CastableBackFace.IsLand: true });

    // A price for one spell of a card: a face's own cost carries the price as
    // its permission's cost.
    private static IAlternativeCost ForSpell(IAlternativeCost? spell, IAlternativeCost price) => spell switch
    {
        AdventureAlternativeCost { Spec: { } spec } => new AdventureAlternativeCost(spec) { Permission = price },
        SplitCardCastCost half => new SplitCardCastCost(half.Spec, half.Fused) { Permission = price },
        RoomDoorCastCost door => door with { Permission = price },
        _ => price,
    };
}
