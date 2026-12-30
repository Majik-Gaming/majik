using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game.Activating;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Proposals;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Rules;

namespace Majik.Core.Game.Offering;

/// <summary>
/// CR 117.1 — what the player with priority could do now is what the dry run
/// of the stages completes. The offer has no legality of its own: a way to
/// act is put to the steps a real one runs, asking nobody and changing
/// nothing. Casts with the same view of the board share one mana read.
/// </summary>
internal sealed class OfferDryRun
{
    private readonly GameContext _ctx;
    private readonly Player _self;
    private readonly PaymentContext _payer;

    /// <param name="self">The player asked about, when not <c>ctx.Self</c>.</param>
    /// <param name="mana">An optional forecast after an earlier payment, for a bot considering its next cast.</param>
    public OfferDryRun(GameContext ctx, ContinuousEffectsService? layers, Player? self = null, ManaAvailability? mana = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        _ctx = ctx;
        _self = self ?? ctx.Self;
        _payer = layers is null ? PaymentContext.For(_self) : new PaymentContext(_self, layers, _self.Bus);
        Mana = mana ?? new ManaAvailability(_payer);
    }

    /// <summary>The mana the player could make now.</summary>
    public ManaAvailability Mana { get; }

    /// <summary>CR 307.1 / 117.1a — the player's own main phase, empty stack.</summary>
    public bool SorceryWindow => ActivationLegality.SorceryWindow(_ctx, _self);

    /// <summary>CR 305.1 / 305.2 — why the land can't be played now, or null.</summary>
    public string? WhyNotPlayLand(ICard land) => LandPlay.WhyNot(land, _ctx);

    /// <summary>CR 117.1b / 602.2 — why the ability can't be activated now, in
    /// the words the offer shows, or null: every activation stage run dry.</summary>
    public string? WhyNotActivate(IActivatedAbility ability) => WhyNot(Activatable.Of(ability));

    /// <inheritdoc cref="WhyNotActivate(IActivatedAbility)"/>
    public string? WhyNotActivate(LoyaltyAbility ability) => WhyNot(Activatable.Of(ability));

    internal bool HasImmediateMana(ICard card) => Mana.HasImmediateAbility(card);

    internal bool CanActivateMana(ICard card, IManaAbility ability) => Mana.AllowsImmediately(card, ability);

    internal IReadOnlyList<IManaAbility> ImmediateMana(ICard card) => Mana.ImmediateAbilities(card);

    private string? WhyNot(Activatable what) =>
        ProposalPipeline.DryRun(
            ActivationPipeline.Stages,
            new ActivationProposal { Activator = _self, What = what, Payer = _payer },
            new ActivationDryContext(_ctx, Mana)).Refused;

    /// <summary>CR 601.2b, 601.2h — show the costs of the exact proposal that passed the dry run.
    /// A face, flashback or permission can supply its own additional costs.</summary>
    public CastOption? Offer(CastOption option) => Offer(option, null, out _);

    internal CastOption? Offer(CastOption option, EffectCast? effect, out string? why)
    {
        why = WhyNotCast(option.Card, option.Alternative, option.Additional, out var proposal, option.BackFace == true,
            effect, libraryHaste: option.LibraryHaste, zonePermissionId: option.ZonePermissionId);
        if (why is not null) return null;
        if (proposal is null) return option;
        // A cast without an optional price while an effect resolves keeps the words and the price the effect gave it.
        if (effect is not null && !option.HasOptionalPrice) return option;
        if (effect is not null && proposal.Total is { } total)
            option = option with { ManaCost = total.Mana,
                Label = $"{option.Label} (total {CastOptions.Braces(total.Mana)})" };
        return option.WithCosts(proposal);
    }

    /// <summary>
    /// CR 601.2 — why this way of casting <paramref name="card"/> can't be
    /// completed now, or null. Suspend is a special action and the back land
    /// face of a modal double-faced card a land play; each is judged as what
    /// it is.
    /// </summary>
    /// <param name="backFace">The back face of a modal double-faced card (CR 712.3).</param>
    /// <param name="byEffect">The effect that would cast it while it resolves
    /// (CR 608.2g); null: a cast with priority.</param>
    public string? WhyNotCast(
        ICard card, IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional, bool backFace = false,
        EffectCast? byEffect = null, bool? libraryHaste = null) =>
        WhyNotCast(card, alternative, additional, out _, backFace, byEffect, libraryHaste);

    /// <summary>Judge the same cast stages under a permission an instruction would create. The forecast
    /// never installs the permission and cannot be used to commit a cast.</summary>
    internal CastProposal? Inspect(CastOption option, bool forecastPermission = false) =>
        WhyNotCast(option.Card, option.Alternative, option.Additional, out var proposal, option.BackFace == true,
            zonePermissionId: option.ZonePermissionId,
            forecastPermission: forecastPermission
                ? new PermittedCast(option.Card, option.Zone, option.Id, option.Alternative?.PermissionCost) : null) is null
            ? proposal : null;

    private string? WhyNotCast(
        ICard card, IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional,
        out CastProposal? proposal, bool backFace, EffectCast? byEffect = null, bool? libraryHaste = null,
        string? zonePermissionId = null, PermittedCast? forecastPermission = null)
    {
        proposal = null;
        // #4156 — a face the engine does not implement is not offered.
        if ((byEffect is null || _ctx.RefusesUnimplementedCards)
            && !CardImplementation.IsFacePlayable(card, backFace, out var notImplemented))
        {
            return notImplemented;
        }

        MdfcFace? back = null;
        if (backFace)
        {
            back = (card as Card)?.MdfcState?.CastableBackFace;
            if (back is null) return $"{card.Name} has no back face to cast (CR 712.3).";
            if (back.IsLand) return LandPlay.WhyNot(card, _ctx, backFace: true);
        }

        // CR 601.3e / 709.3a / 716.3b — judged on the characteristics of the
        // spell as it would be cast.
        var face = back is null ? CastFaces.For(card, alternative) : back.SpellFace;
        using var asCast = card is Card concrete && (face is not null || concrete.IsExiledFaceDown)
            ? concrete.ReadAsFace(face) : null;
        var mana = asCast is not null || card is Card { IsInspectingExiledFaceForPlay: true } ? Mana.ReadAgain() : Mana;

        if (CastDefinitions.Of(card, _self, alternative, back, _ctx) is not { } definition)
        {
            return SpellSupport.NotSupportedMessage(card);
        }

        if (alternative is SuspendAlternativeCost suspend)
        {
            return SuspendFromHand.WhyNot(card, _self, suspend, _ctx, mana);
        }

        var result = CastPipeline.Inspect(
            new CastProposal
            {
                Caster = _self,
                Card = card,
                Definition = definition,
                Alternative = alternative,
                LibraryHaste = libraryHaste,
                ZonePermissionId = zonePermissionId,
                Offered = additional ?? Array.Empty<IAdditionalCost>(),
                WithPriority = byEffect is null,
                WhileResolving = byEffect is not null,
                RevealedLibraryObject = byEffect?.RevealedLibraryObject,
                WithoutPayingManaCost = byEffect is { WithoutPayingManaCost: true },
                PriceFromEffect = byEffect?.Price,
            },
            new CastDryContext(_ctx, mana, back is null ? null : face), forecastPermission);
        proposal = result.Proposal;
        return result.Refused;
    }
}
