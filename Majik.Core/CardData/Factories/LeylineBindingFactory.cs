using Majik.Core.CardText.Families;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Leyline Binding (Dominaria United, {5}{W}).
///
/// Enchantment. Oracle text (verified against the embedded seed):
///   "Flash
///    Domain — This spell costs {1} less to cast for each basic land type
///    among lands you control.
///    When this enchantment enters, exile target nonland permanent an
///    opponent controls until this enchantment leaves the battlefield."
///
/// The typed entry ability carries the exile duration (CR 610.3).
/// - <b>Flash</b> (CR 702.8) — <see cref="KeywordAbility"/> marker; the
///   spell-casting rules consult the marker to allow casting at instant
///   speed.
/// - <b>Domain reduction (CR 207.2c, 601.2f)</b>: {1} less for each distinct basic land type among lands you control.
/// The enters ability exiles its target until this permanent leaves. The card returns
/// immediately under its owner's control (CR 610.3, 610.3c).
/// </summary>
[CardName("Leyline Binding")]
public static class LeylineBindingFactory
{
    public const string CardName = "Leyline Binding";
    public const string PrintedManaCost = "{5}{W}";

    private static readonly TriggeredAbilityDef Entry = new(new TriggerDef.EntersSelf("this enchantment"),
            new EffectDef.Exile(new Affected.Target(0)) { UntilSourceLeaves = "this enchantment" },
            Seq.Of(TargetPhraseFamily.Describe(new TargetSpec(Selector.Permanents(
                !ObjectFilter.Is(CardType.Land) & ObjectFilter.Any & ObjectFilter.AnOpponentControls), 1, 1, TargetRules.None))));

    /// <summary>
    /// Build Leyline Binding with flash, domain cost reduction and its enters ability.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        BuildFromPrinting(owner, EmbeddedCardRepository.Shared.GetByName(CardName));

    public static Enchantment Create(CardBuildContext context) =>
        context.Entity is { } printing ? BuildFromPrinting(context.Owner, printing) : Create(context.Owner);

    private static Enchantment BuildFromPrinting(Player owner, CardEntity? printing)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(Entry.Build(card, owner));

        // CR 702.8 — Flash. Allows casting at instant speed.
        card.AddAbility(new KeywordAbility("Flash", card, owner));

        if (printing?.OracleText is { } text)
            foreach (var (line, index) in text.Split('\n').Select((line, index) => (line.Trim(), index)))
                if (CostModifierFamily.ReadDomainReduction(line) is { } reduction)
                    CostModifierFamily.Materialize(card, reduction with { SourceParagraph = new FaceParagraph(index + 1, line) });

        return card;
    }
}
