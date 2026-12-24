using Majik.Core.Effects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// CR 613.7c — generic "creatures you control get +P/+T" anthem. Differs
/// from <see cref="Majik.Core.Effects.PtEffects.Lord"/> in that there is no subtype filter:
/// every creature the source's controller controls (excluding the source
/// itself if it happens to be a creature) is affected. Used by Heartless
/// Summoning (-1/-1) and conceptually fits Glorious Anthem / Honor of the
/// Pure / Crusade-shaped cards.
///
/// <para>While the source is on the battlefield, every creature controlled
/// by the source's controller (excluding the source itself) receives the
/// P/T delta. <see cref="IsActive"/> short-circuits when the source leaves
/// the battlefield (CR 614), so the bonus lifts on LTB.</para>
/// </summary>
public sealed class ControllerCreatureAnthemEffect : StaticAbilityEffect
{
    private readonly Permanent _source;
    private readonly int _power;
    private readonly int _toughness;
    private readonly bool _includeSelf;
    internal bool UsesChosenColor { get; init; }
    private readonly Majik.Core.ValueObjects.ManaColor? _requiredColor;
    private readonly System.Func<Majik.Core.ValueObjects.ManaColor?>? _colorProvider;
    private readonly ContinuousEffectDef _paymentFootprint;
    private static readonly PaymentCharacteristicRead PrintedColor = new(CharacteristicSet.Colors | CharacteristicSet.ManaCost);

    /// <summary>
    /// Construct an anthem.
    /// </summary>
    /// <param name="source">The permanent generating the effect (typically
    /// the enchantment).</param>
    /// <param name="power">P delta (negative for penalties like Heartless
    /// Summoning's -1/-1).</param>
    /// <param name="toughness">T delta.</param>
    /// <param name="includeSelf">If the source IS a creature, whether to
    /// apply the bonus to itself. Defaults to false (Glorious Anthem
    /// shape — though it's an enchantment so the question is moot).</param>
    /// <param name="requiredColor">Optional FIXED colour gate (CR 105 / CR 613.7c).
    /// When non-null, only creatures whose printed colour set
    /// (<see cref="Majik.Core.Cards.CardColors.GetColors"/>) contains this
    /// colour are affected — the "White creatures you control get +1/+1"
    /// (Honor of the Pure / Crusade) shape. Printed colour is used rather
    /// than effective colour because GetEffectiveColors re-enters the layer
    /// service and would recurse during layer evaluation. Null keeps the
    /// all-creatures behaviour (Glorious Anthem / Heartless Summoning).</param>
    /// <param name="colorProvider">Optional DYNAMIC colour gate (CR 614.12) —
    /// the "creatures you control OF THE CHOSEN COLOR get +N/+M" shape
    /// (Heraldic Banner). When supplied it is consulted at every layer
    /// evaluation so the live chosen colour (stamped onto the source's
    /// <see cref="Majik.Core.CardData.ColorChoice"/> holder as it entered)
    /// drives membership; a null return from the provider means "no colour
    /// chosen yet → restrict to nothing". When supplied it takes precedence
    /// over <paramref name="requiredColor"/> (it reflects the resolved
    /// decision). Like the fixed gate it reads PRINTED colour
    /// (<see cref="Majik.Core.Cards.CardColors.GetColors"/>) to avoid
    /// re-entering the layer service.</param>
    public ControllerCreatureAnthemEffect(
        Permanent source,
        int power,
        int toughness,
        bool includeSelf = false,
        Majik.Core.ValueObjects.ManaColor? requiredColor = null,
        System.Func<Majik.Core.ValueObjects.ManaColor?>? colorProvider = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _power = power;
        _toughness = toughness;
        _includeSelf = includeSelf;
        _requiredColor = requiredColor;
        _colorProvider = colorProvider;
        var affected = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;
        if (!includeSelf) affected &= ObjectFilter.Other;
        _paymentFootprint = ContinuousEffectDef.Of(Selector.Permanents(affected),
            new LayerPart.PtModify(PtFormula.Of(power, toughness)));
    }

    public override Layer Layer => Layer.PT_Modify;
    internal override ContinuousEffectDef PaymentFootprint => _paymentFootprint;

    // CR 607.2d, 613.7c. The linked or printed color gate is fixed for the object.
    internal override PaymentCharacteristicRead? PaymentRead =>
        UsesChosenColor || _colorProvider is null ? PrintedColor : null;

    /// <summary>CR 613.1g — the permanent generating this effect.</summary>
    public override Permanent? Source => _source;

    public override bool IsActive() =>
        _source.Zone == Majik.Core.Zones.ZoneType.Battlefield;

    public override bool AppliesTo(Creature creature) => AppliesTo((Permanent)creature);

    // #4056: a crewed Vehicle is a creature without being the Creature class.
    public override bool AppliesTo(Permanent creature)
    {
        if (creature.Zone != Majik.Core.Zones.ZoneType.Battlefield) return false;
        if (!IsCreatureForLaterLayer(creature)) return false;
        if (!ReferenceEquals(creature.Controller, _source.Controller)) return false;
        if (!_includeSelf && ReferenceEquals(creature, _source)) return false;
        // CR 105 / CR 613.7c — optional colour gate ("White creatures you
        // control"). Use the printed/static colour derivation
        // (CardColors.GetColors) rather than GetEffectiveColors() here: the
        // latter re-enters the layer service (Compute → AppliesTo →
        // GetEffectiveColors) and would recurse infinitely while the layers
        // are mid-evaluation. Reading printed colour avoids the cycle.
        // Deferred (v1 gap): a Layer-5 colour changer (e.g. a creature turned
        // white) is not reflected by this gate. Null means no restriction.
        //
        // CR 614.12 — the DYNAMIC colour gate (Heraldic Banner's "of the chosen
        // color") wins when supplied: it reads the live chosen colour each
        // evaluation. A null provider result means no colour has been chosen
        // yet, so the anthem restricts to nothing (no creature qualifies).
        var gateColor = UsesChosenColor ? ColorChoice.LinkedColorAt(_source, GainedAt) : _colorProvider != null ? _colorProvider() : _requiredColor;
        if ((UsesChosenColor || _colorProvider != null) && gateColor == null)
        {
            return false;
        }
        if (gateColor != null
            && !Majik.Core.Cards.CardColors.GetColors(creature).Contains(gateColor.Value))
        {
            return false;
        }
        return true;
    }

    public override void Apply(CreatureCharacteristics chars)
    {
        chars.Power += _power;
        chars.Toughness += _toughness;
    }

    /// <summary>
    /// Sim-only: reconstruct an identical <see cref="ControllerCreatureAnthemEffect"/>
    /// bound to <paramref name="clonedSource"/> for the search-sandbox clone.
    /// All filtering reads clonedSource.Controller live (correctly remapped).
    /// preserves: _power, _toughness, _includeSelf, _requiredColor, _colorProvider; source → clonedSource.
    /// The dynamic _colorProvider closure is shared by reference — it reads the
    /// per-card ColorChoice holder, which is stable across the sim clone (the
    /// chosen colour is fixed once the permanent has entered, CR 614.12).
    /// </summary>
    internal override ContinuousEffect? CloneForSim(
        Permanent clonedSource,
        System.Func<System.Collections.Generic.IReadOnlyList<Majik.Core.Players.Player>>? clonedPlayers)
        => new ControllerCreatureAnthemEffect(
            source:        clonedSource,
            power:         _power,
            toughness:     _toughness,
            includeSelf:   _includeSelf,
            requiredColor: _requiredColor,
            colorProvider: _colorProvider) { UsesChosenColor = UsesChosenColor };
}
