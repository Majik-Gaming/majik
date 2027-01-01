using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 106.4, 106.6 — "Spend this mana only to cast <paramref name="Spells"/> spells" and what else it names.
/// <paramref name="AbilitiesOf"/> is "or activate abilities of" such sources: permanents (CR 109.2), or with
/// <paramref name="AnySource"/> sources in any zone ("abilities of artifact sources"). <paramref name="AnyAbility"/> is
/// "or activate an ability". <paramref name="Words"/> are the printed words after "to", for what the mana is shown with;
/// without them the line is "a [type] creature spell" or "[type] spells or activate abilities of [type]s".</summary>
public sealed record SpendOnlyDef(CostSpellFilter Spells, CostSpellFilter? AbilitiesOf = null, bool AnyAbility = false,
    bool AnySource = false, string? Words = null);

/// <summary>CR 106.1b, 605.3b, 608.2h. Add the counted amount of one printed type, or of one chosen color
/// when <paramref name="Type"/> is null. The amount must be stable or projectable during payment.</summary>
public sealed record CountedTapManaDef(QuantityDef Amount, ManaColor? Type = null, ManaDuration Lasts = ManaDuration.Step) : IDefinitionData;

/// <summary>CR 605.3b, 608.2h. A fixed bundle made instead of the printed base output if the condition holds after costs.</summary>
public sealed record AlternateTapManaDef(ConditionDef If, string Output) : IDefinitionData;

/// <summary>
/// CR 605.1a, 106.1, 602.1. A printed mana ability with a tap, a mana price, a sacrifice, or a combination of those.
/// One entry of <paramref name="Outputs"/> is all the mana one activation makes ("{C}{G}" is made together).
/// More than one entry is a choice, one <see cref="ManaAbility"/> each in printed order.
/// <paramref name="Price"/> is the mana paid to activate the ability.
/// <paramref name="DamageToController"/> is damage from the source during resolution
/// (CR 120, 605.3b). The definition families support a mana price or a damage rider on a line. With a
/// <paramref name="Set"/> the line is "{T}: Add one mana of …" of a set read from the game (<see cref="OutputSetMana"/>,
/// CR 106.7): it prints no mana of its own, so <paramref name="Outputs"/> is empty, and it has no price,
/// damage rider or spending restriction.
/// A <paramref name="Rider"/> is what happens when the mana the line adds is spent (CR 106.6a): each unit it makes
/// carries it. <paramref name="SpendOnly"/> restricts what the produced mana may be spent on
/// (<see cref="SpendOnlyDef"/>, CR 106.4).
/// <paramref name="Counted"/> has its own output and reads the amount as the ability resolves.
/// <paramref name="DoubleOutputIf"/> doubles a single selected color after paying the tap cost (CR 605.3b, 608.2h).
/// <paramref name="Alternate"/> replaces a fixed bundle at that same point.
/// <paramref name="ActivationCondition"/> is read immediately before paying the tap cost (CR 602.5b, 605.3a).
/// <paramref name="HoldsSource"/> is "this land doesn't untap during your next untap step", after the mana (CR 502.3).
/// <paramref name="SacrificeSelf"/> adds "Sacrifice this permanent" to the cost (CR 701.21).
/// <paramref name="Tap"/> says whether {T} is part of that cost.
/// <paramref name="OnceEachTurn"/> shares one activation limit across the printed line's outputs (CR 602.5b).
/// <paramref name="MaterialCost"/> is the part of the cost that is not mana or {T}: tapping or sacrificing chosen
/// permanents (CR 602.2b, 701.21a, 701.26a), "Pay N life" (CR 119.4) or "Pay {E}" (CR 107.14).
/// <paramref name="ChosenColor"/> is "{T}: Add one mana of the chosen color", the color chosen as the permanent entered
/// (CR 106.5, 607.2d): it prints no mana of its own.
/// </summary>
public sealed record TapManaDef(Seq<string> Outputs, CostDef.Mana? Price = null, int DamageToController = 0,
    ManaOutputSet? Set = null, ManaRiderDef? Rider = null, SpendOnlyDef? SpendOnly = null,
    ConditionDef? ActivationCondition = null, ConditionDef.YouControl? DoubleOutputIf = null,
    bool SacrificeSelf = false, bool HoldsSource = false, CountedTapManaDef? Counted = null, bool Tap = true,
    bool OnceEachTurn = false, CostDef? MaterialCost = null, bool ChosenColor = false, bool Exert = false,
    AlternateTapManaDef? Alternate = null) : FrameDef
{
    internal override PaymentSight PaymentSight => PaymentSight.Activated;

    internal override bool CanCopyAsException => IsPlainTap && !SacrificeSelf;

    /// <summary>Whether the cost is {T}, or {T} and sacrificing the source, and the outputs are plain mana: what a
    /// static ability can grant to other permanents.</summary>
    internal bool IsPlainTap => Tap && IsPlainMana;

    internal bool IsPlainMana => IsFixedOutput && Price is null && MaterialCost is null && !OnceEachTurn;
    private bool IsFixedOutput => Outputs.Count > 0 && DamageToController == 0 && Set is null
        && Rider is null && SpendOnly is null && ActivationCondition is null && DoubleOutputIf is null && Counted is null
        && !HoldsSource && !Exert && Alternate is null;

    /// <summary>One granted or quoted ability per output of a plain mana frame.</summary>
    internal ManaAbility Plain(Permanent bearer, Player controller, ManaCost mana, Func<bool>? canActivate) =>
        !SacrificeSelf ? new ManaAbility(bearer, controller, mana, canActivate)
            : new ManaAbility(bearer, controller, mana,
                canActivate ?? ManaRead.Cost(() => bearer.IsPresentOnBattlefield),
                _ => ManaAbilityCosts.SacrificeSource(bearer), tapsAsCost: Tap)
            {
                CostSacrificesOrDiscards = true,
                CostSacrificesOnlyItsSource = true,
            };

    internal override IEnumerable<LinkDef> Reads =>
        ChosenColor ? [new LinkDef.Chosen(ChoiceSlot.Color)]
        : SpendOnly?.Spells is CostSpellFilter.CreatureOfChosenType ? [new LinkDef.Chosen(ChoiceSlot.CreatureType)] : [];

    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(DamageToController);
        if (Alternate is not null && (this != new TapManaDef(Outputs, Alternate: Alternate)
                || Outputs.Count != 1 || context.Card is not Permanent))
            throw new InvalidOperationException("Alternate mana requires one fixed base output and only a tap cost.");
        if (ChosenColor)
        {
            if (this != new TapManaDef(default, ChosenColor: true) || context.Card is not Permanent chooser)
                throw new InvalidOperationException("Mana of the chosen color is a plain tap ability of a permanent.");
            var choice = CardData.ColorChoice.Of(chooser) ?? CardData.ColorChoice.Declare(chooser);
            context.Add(new ChosenColorManaAbility(chooser, context.Owner, choice, doubled: false));
            return;
        }

        if (Exert && (this is not { Tap: true, Price: not null, Outputs.Count: > 0, MaterialCost: null, Set: null, Counted: null,
                SacrificeSelf: false, HoldsSource: false, OnceEachTurn: false, DamageToController: 0,
                ActivationCondition: null, DoubleOutputIf: null } || context.Card is not Permanent))
            throw new InvalidOperationException("Exerting for mana requires a fixed output with a mana and tap cost.");
        if (MaterialCost is { } material)
        {
            var resource = material is CostDef.Life { Amount: > 0 } or CostDef.Energy;
            // A price in life or energy takes what a plain line takes: a restriction and a rider of its mana.
            var output = resource ? Outputs.Count > 0 && Tap && DamageToController == 0 && Set is null && ActivationCondition is null
                && DoubleOutputIf is null && Counted is null && !HoldsSource : IsFixedOutput;
            if (!resource && material is not (CostDef.Sacrifice { Group: null } or CostDef.TapPermanents { ChoosesX: false, PowerCounts: false })
                || !output || Price is not null || SacrificeSelf || OnceEachTurn || context.Card is not Permanent source)
                throw new InvalidOperationException("A material mana cost requires a fixed output and a fixed cost.");
            foreach (var ability in MaterialAbilities(source, context.Owner, material)) context.Add(ability);
            return;
        }
        if (Price is not null && DamageToController != 0)
            throw new InvalidOperationException("A tap mana frame cannot combine a mana price and a damage rider.");

        if (HoldsSource && (Price is not null || DamageToController != 0 || Set is not null || Rider is not null || SpendOnly is not null
            || ActivationCondition is not null || DoubleOutputIf is not null || SacrificeSelf || context.Card is not Permanent))
            throw new InvalidOperationException("A held source mana frame makes plain mana on a permanent.");

        if (!Tap && Price is null && !SacrificeSelf)
            throw new InvalidOperationException("Mana without a tap cost requires mana or a sacrifice to activate.");
        if ((SacrificeSelf || !Tap || OnceEachTurn) && (!IsFixedOutput || context.Card is not Permanent))
            throw new InvalidOperationException("Tapless, sacrifice and turn-limited mana require fixed output on a permanent.");

        if (Counted is { } counted)
        {
            // A mana price is paid before the count is read, so only a count of the board, which a payment can foresee.
            if (Outputs.Count != 0 || Set is not null || DoubleOutputIf is not null || ActivationCondition is not null
                || Price is not null && ManaRead.BattlefieldCount(counted.Amount) is null
                || DamageToController != 0 || context.Card is not Permanent source)
                throw new InvalidOperationException("Counted tap mana requires a permanent, a tap cost and no other output or activation condition.");

            ManaRead.ValidateTapCount(counted.Amount);
            if (counted.Type is < ManaColor.White or > ManaColor.Colorless || !Enum.IsDefined(counted.Lasts))
                throw new InvalidOperationException("Counted tap mana requires a printed mana type or one chosen color, and a supported duration.");

            ManaColor[] types = counted.Type is { } type
                ? [type] : [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];
            var restriction = SpendOnly is { } only ? SpendRestriction.For(only, source) : null;
            var rider = Rider?.Build(source);
            foreach (var color in types)
                context.Add(BuildCounted(source, context.Owner, counted, color, restriction, rider));
            return;
        }

        if (Set is not null)
        {
            if (Outputs.Count > 0 || Price is not null || DamageToController != 0 || SpendOnly is not null
                || ActivationCondition is not null || DoubleOutputIf is not null)
                throw new InvalidOperationException("A tap mana frame of a set cannot carry a printed output, price, damage rider, spending restriction, activation condition or conditional output.");
            foreach (var ability in OutputSetMana.Abilities((Permanent)context.Card, context.Owner, Set, Rider)) context.Add(ability);
            return;
        }

        var abilities = SacrificeSelf || !Tap || OnceEachTurn
            ? FixedCostAbilities((Permanent)context.Card, context.Owner)
            : OrdinaryFixedAbilities(context.Card, context.Owner);
        foreach (var ability in abilities) context.Add(ability);
    }

    private ManaAbility BuildCounted(Permanent source, Player owner, CountedTapManaDef counted,
        ManaColor type, SpendRestriction? restriction, ManaRider? rider) =>
        new(source, owner, ManaRead.CountedTapOutput(source, counted.Amount, type), restriction, counted.Lasts,
            Price is null ? null : ManaAbilityCosts.PayMana(ManaCost.Parse(Price.Cost)))
        {
            Rider = rider,
            RebuildFor = (copy, you) => BuildCounted(copy, you, counted, type, restriction, Rider?.Build(copy)),
        };

    internal IEnumerable<ManaAbility> FixedAbilities(ICard source, Player controller) =>
        MaterialCost is { } material ? MaterialAbilities((Permanent)source, controller, material)
        : OnceEachTurn || Price is not null && (!Tap || SacrificeSelf)
            ? FixedCostAbilities((Permanent)source, controller)
            : OrdinaryFixedAbilities(source, controller);

    private IEnumerable<ManaAbility> MaterialAbilities(Permanent source, Player controller, CostDef material)
    {
        var pay = MaterialPayer(source, controller, material);
        return Outputs.Select(output => BuildMaterial(source, controller, ManaCost.Parse(output), material, pay));
    }

    private Action<Player> MaterialPayer(Permanent source, Player controller, CostDef material)
    {
        // CR 119.4, 107.14: paid and refused by the one payer of each, as a printed line bound from text is.
        if (material is CostDef.Life life) return ManaAbilityCosts.PayLife(life.Amount);
        if (material is CostDef.Energy energy) return ManaAbilityCosts.PayEnergy(energy.Amount);
        var pay = ManaAbilityCosts.Pays(material.Bind(new CostContext(source, controller) { TapsSource = Tap }));
        return material is CostDef.TapPermanents tap
            ? ManaAbilityCosts.Declared(new ManaAbilityCost(Other: $"Taps {tap.Object}", OnlyTaps: true), pay)
            : pay;
    }

    private ManaAbility BuildMaterial(Permanent source, Player controller, ManaCost mana, CostDef material, Action<Player> pay)
    {
        var ability = new ManaAbility(source, controller, mana,
            ManaRead.Cost(() => source.IsPresentOnBattlefield && (!Tap || !source.IsTapped)), pay, tapsAsCost: Tap)
        {
            SacrificeChoiceCost = ManaAbilityCosts.DeclaredFor(pay)?.Component as ISacrificeChoiceCost,
            Rider = Rider?.Build(source),
            RebuildFor = (copy, you) => BuildMaterial(copy, you, mana, material, MaterialPayer(copy, you, material)),
        };
        if (SpendOnly is { } only) ability.RestrictSpending(SpendRestriction.For(only, source));
        return ability;
    }

    private IEnumerable<ManaAbility> OrdinaryFixedAbilities(ICard source, Player controller)
    {
        if (Alternate is { } alternate)
        {
            var (first, second) = alternate.If switch
            {
                ConditionDef.YouControl control => (control.Filter, (ObjectFilter?)null),
                ConditionDef.YouControlBoth both => (both.First, both.Second),
                _ => throw new InvalidOperationException("This alternate mana condition has no projected read."),
            };
            yield return new ManaAbility(new PostCostManaOutput((Permanent)source, first,
                ManaCost.Parse(Outputs[0]), ManaCost.Parse(alternate.Output), second), controller);
            yield break;
        }
        if (DoubleOutputIf is { } doubleOutput)
        {
            if (ActivationCondition is not null || Price is not null || DamageToController != 0 || Rider is not null || SpendOnly is not null
                || source is not Permanent permanent || Outputs.Count == 0 || Outputs.Distinct().Count() != Outputs.Count
                || Outputs.Any(output => output is not ("{W}" or "{U}" or "{B}" or "{R}" or "{G}")))
                throw new InvalidOperationException("Conditional doubled output requires distinct choices of a single colored mana and only a tap cost.");
            foreach (var color in Outputs)
                yield return new ManaAbility(new PostCostManaOutput(permanent, doubleOutput.Filter, ManaCost.Parse(color),
                    ManaCost.Parse(color + color)), controller);
            yield break;
        }
        var price = Price is null ? null : ManaCost.Parse(Price.Cost);
        var damage = DamageToController > 0 ? ManaAbilityCosts.DealsDamage(DamageToController) : null;
        var canActivate = ActivationCondition switch
        {
            null => null,
            ConditionDef.SourceEnteredThisTurn condition => ManaRead.RecentEntry((Permanent)source, condition),
            ConditionDef.EntryOrControl condition => ManaRead.RecentEntry((Permanent)source, condition.Entry, condition.Control),
            ConditionDef.YouControl condition => ManaRead.Controls((Permanent)source, condition.Filter),
            ConditionDef.YouControlAtLeast condition =>
                ManaRead.Controls((Permanent)source, condition.Filter, condition.Count),
            _ => throw new InvalidOperationException("This activation condition has no projected tap-mana read."),
        };
        var rider = Rider?.Build((Permanent)source);
        var restriction = SpendOnly is { } only ? SpendRestriction.For(only, source) : null;
        foreach (var output in Outputs)
        {
            var mana = ManaCost.Parse(output);
            var ability = SacrificeSelf ? Plain((Permanent)source, controller, mana, canActivate)
                : Exert ? BuildExerted((Permanent)source, controller, mana, price!)
                : price is not null ? ManaAbility.ForManaAndTap((Permanent)source, controller, mana, price, canActivate)
                : damage is not null ? new ManaAbility(source, controller, mana, canActivate, damage)
                : HoldsSource ? new ManaAbility(source, controller, mana, canActivate, ManaAbilityCosts.HoldsItsSource())
                : new ManaAbility(source, controller, mana, canActivate);
            ability.Rider = rider;
            if (restriction is not null) ability.RestrictSpending(restriction);
            yield return ability;
        }
    }

    private ManaAbility BuildExerted(Permanent source, Player controller, ManaCost output, ManaCost price) =>
        new(source, controller, output, canActivateCheck: null, additionalCostPayer: ManaAbilityCosts.ExertsSource(source, price))
        {
            Rider = Rider?.Build(source),
            RebuildFor = (copy, you) => BuildExerted(copy, you, output, price),
        };

    private IEnumerable<ManaAbility> FixedCostAbilities(Permanent source, Player controller)
    {
        var price = Price is null ? null : ManaCost.Parse(Price.Cost);
        Action<Player> pay = SacrificeSelf
            ? ManaAbilityCosts.PayManaAndSacrificeSource(price, source)
            : price is null ? _ => { } : ManaAbilityCosts.PayMana(price);
        var canActivate = ManaRead.Cost(() => source.IsPresentOnBattlefield && (!Tap || !source.IsTapped));
        var turnLimit = OnceEachTurn
            ? SourceParagraph is { } paragraph ? $"{paragraph.Number}: {paragraph.Text}"
                : $"{Price?.Cost};{Tap};{SacrificeSelf}: {string.Join(" or ", Outputs)}"
            : null;
        foreach (var output in Outputs)
            yield return new ManaAbility(source, controller, ManaCost.Parse(output), canActivate, pay, tapsAsCost: Tap)
            {
                CostSacrificesOrDiscards = SacrificeSelf,
                CostSacrificesOnlyItsSource = SacrificeSelf,
                OnceEachTurnLine = turnLimit,
            };
    }

}
