using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The case of the shared tap-for-mana frame (#5894).</summary>
internal sealed class TapManaDefCase : FrameCase<TapManaDef>
{
    protected override TapManaDef Make() => new TapManaDef(Seq.Of("{C}{C}"), new CostDef.Mana("{1}"));

    internal override IEnumerable<object> Different() =>
    [
        new TapManaDef(Seq.Of("{C}{C}")),
        new TapManaDef(Seq.Of("{C}{C}"), new CostDef.Mana("{2}")),
        new TapManaDef(Seq.Of("{C}{C}"), new CostDef.Mana("{1}"),
            SpendOnly: new SpendOnlyDef(CostSpellFilter.CreatureOfSubtype(CardSubtype.Dragon))),
        new TapManaDef(Seq.Of("{W}", "{B}"), DamageToController: 1),
        new TapManaDef(Seq.Of("{C}{C}"), SacrificeSelf: true),
        new TapManaDef(Seq.Of("{B}{B}"), MaterialCost: new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 1, "a creature")),
        new TapManaDef(Seq.Of("{G}{G}{G}"), Tap: false, MaterialCost: new CostDef.TapPermanents(3, "Elves")),
        new TapManaDef(Seq.Of("{B}"), new CostDef.Mana("{R}"), Tap: false),
        new TapManaDef(Seq.Of("{B}"), new CostDef.Mana("{R}"), Tap: false, OnceEachTurn: true),
        new TapManaDef(Seq.Of("{R}{R}"), new CostDef.Mana("{R}"),
            Rider: new ManaRiderDef.HasteForCreatureSubtype(), Exert: true),
        new TapManaDef(Seq.Of("{R}{R}{R}"), new CostDef.Mana("{R}"), SacrificeSelf: true, Tap: false),
        new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}"),
            DoubleOutputIf: new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4))),
        new TapManaDef(Seq.Of("{C}"), Alternate: new(new ConditionDef.YouControlBoth(
            ObjectFilter.Is(CardSubtype.Mine), ObjectFilter.Is(CardSubtype.Tower)), "{C}{C}")),
        new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn())),
        new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn(), ManaColor.Green)),
        new TapManaDef(Seq.Of("{C}{C}"), new CostDef.Mana("{1}"),
            ActivationCondition: new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4))),
        new TapManaDef(Seq.Of("{C}{C}"), ActivationCondition: new ConditionDef.YouControlAtLeast(5, ObjectFilter.Is(CardType.Land))),
        new TapManaDef(Seq.Of("{C}{C}"), ActivationCondition: new ConditionDef.YouControlAtLeast(4, ObjectFilter.Is(CardType.Land))),
        new TapManaDef(Seq.Of("{R}", "{W}"), MaterialCost: new CostDef.Life(1)),
        new TapManaDef(Seq.Of("{R}", "{W}"), MaterialCost: new CostDef.Life(2)),
        new TapManaDef(Seq.Of("{R}"), MaterialCost: new CostDef.Energy(1)),
        new TapManaDef(Seq.Of("{G}"), SpendOnly: new SpendOnlyDef(new CostSpellFilter.Type(CardType.Artifact),
            Words: "cast artifact spells")),
        new TapManaDef(Seq.Of("{G}"), MaterialCost: new CostDef.Life(1), SpendOnly: new SpendOnlyDef(
            new CostSpellFilter.Supertype(CardSupertype.Legendary), Words: "cast a legendary spell"),
            Rider: new ManaRiderDef.SpellCantBeCountered()),
        new TapManaDef(default, new CostDef.Mana("{2}"), Counted: new(new QuantityDef.InView(
            Majik.Core.Layers.Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardType.Creature)))), ManaColor.Black)),
        new TapManaDef(default, Set: new ManaOutputSet.CouldProduce(ReflectedLands.OpponentControls, ColorsOnly: true)),
        new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity()),
        new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity(), Rider: new ManaRiderDef.ScryWhenCreatureSharesType(1)),
        new TapManaDef(default, ChosenColor: true),
    ];

    private static string Shown(ManaAbility ability)
    {
        // A counted output is read when the mana is made (CR 605.3a), so what a preview happens to count is not compared.
        var made = ability.HasCountedTapOutput ? "{0}" : ability.ManaGenerated.ToBraceString();
        return ability.ExtraCost switch
        {
            { Mana: { } price } => price.ToBraceString() + ":" + (ability.CostSacrificesOnlyItsSource ? "sacrificing: " : "")
                + made,
            _ when ability.PostCostOutput is RecentEntrantPowerTapOutput recent => Recent(recent.Type, recent.Amount),
            _ when ability.CostSacrificesOnlyItsSource => $"sacrificing: {made}",
            { Component: { } cost } => $"{cost.Description}: {made}",
            { DamageToController: > 0 and var damage } => $"{made}, deals {damage} damage",
            { Life: > 0 and var life } => $"pay {life} life: {made}",
            { Energy: > 0 and var energy } => $"pay {energy} energy: {made}",
            _ => made,
        };
    }

    // CR 605.1a: one mana ability for each output; a land's own basic types add theirs (CR 305.6, listed by the sweep).
    private static readonly CopyReading ManaAbilities = new("its mana abilities",
        (copy, _) => copy.Abilities.OfType<ManaAbility>().Select(ability =>
            ability.PostCostOutput is RecentEntrantPowerTapOutput recent && !ReferenceEquals(recent.Source, copy)
                ? "The entry-based mana ability is bound to another source." : (object?)Shown(ability)),
        face => FrameExpectations.IntrinsicMana(face));

    // The order of the symbols in one bundle means nothing (CR 106.4): the engine writes them in one order.
    private static string[] Expected(TapManaDef frame) => frame.Set is { } set ? ExpectedOfSet(set) :
        frame.Counted is { Type: { } color } power && ManaRead.GreatestEntrantPower(power.Amount) is { } maximum
            ? [Recent(color, maximum)] :
        frame.Counted is { } counted ? (counted.Type.HasValue
            ? [(frame.Price is { } paid ? paid.Cost + ":" : "") + "{0}"] : ["{0}", "{0}", "{0}", "{0}", "{0}"]) :
        [.. frame.Outputs.Select(output => ManaCost.Parse(output).ToBraceString())
            .Select(output => (frame.Price is { } price ? price.Cost + ":" : "") + (frame.SacrificeSelf ? "sacrificing: " : "")
                + (frame.MaterialCost switch
                {
                    CostDef.Sacrifice sacrifice => $"sacrifice {sacrifice.Noun}: ",
                    CostDef.TapPermanents tap => $"tap {tap.Object}: ",
                    CostDef.Life life => $"pay {life.Amount} life: ",
                    CostDef.Energy energy => $"pay {energy.Amount} energy: ",
                    _ => "",
                })
                + (frame.DamageToController > 0 ? $"{output}, deals {frame.DamageToController} damage" : output))];

    // CR 707.2. The mana ability is copied; a token entering can immediately change how much it produces.
    private static string Recent(ManaColor color, Majik.Core.Layers.Quantity.GreatestPowerOf amount) => $"{color}: {amount}";

    // CR 106.7, 106.5: one ability for each colour the set may hold, {C} where the line says "type", and one that adds
    // nothing for an empty set.
    private static string[] ExpectedOfSet(ManaOutputSet set) =>
        set is ManaOutputSet.CouldProduce { ColorsOnly: false }
            ? ["{W}", "{U}", "{B}", "{R}", "{G}", "{C}", "{0}"]
            : ["{W}", "{U}", "{B}", "{R}", "{G}", "{0}"];

    // CR 106.5, 607.2d: which color it makes is the copy's own entry choice, so the ability is what is compared.
    private static readonly CopyReading ChosenColorMana = new("its mana of the chosen color",
        (copy, _) => copy.Abilities.OfType<ChosenColorManaAbility>().Select(_ => (object?)nameof(ChosenColorManaAbility)));

    protected override Shown<BuiltAbility> Built(TapManaDef frame) => frame.ChosenColor
        ? Shown<BuiltAbility>.Of(BuiltAbility.Of<ChosenColorManaAbility>())
        : Shown<BuiltAbility>.Of([.. Expected(frame).Select(shown => BuiltAbility.Of<ManaAbility>(Shown, shown))]);

    protected override Shown<CopySighting> OnACopy(TapManaDef frame) => frame.ChosenColor
        ? Shown<CopySighting>.Of(new CopySighting(ChosenColorMana, nameof(ChosenColorManaAbility)))
        : Shown<CopySighting>.Of(new CopySighting(ManaAbilities, [.. Expected(frame)]));
}
