using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

[CardName("High Ground")]
public static partial class HighGroundDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Enchantment("High Ground", "{W}")
        .WithAbility(ControllerBlockingGrantFamily.Frame());
}

[CardName("Brave the Sands")]
public static partial class BraveTheSandsDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Enchantment("Brave the Sands", "{1}{W}")
        .WithAbility(new StaticKeywordGrant(ControllerBlockingGrantFamily.YourCreatures, "Vigilance"))
        .WithAbility(ControllerBlockingGrantFamily.Frame());
}

[CardName("Cenn's Tactician")]
public static partial class CennsTacticianDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Cenn's Tactician", "{W}", 1, 1)
        .WithSubtypes(CardSubtype.Kithkin, CardSubtype.Soldier)
        .Activated(static cost => cost.Mana("{W}").Tap(), static targets => targets.Target("target Soldier creature"),
            new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1))
        .WithAbility(ControllerBlockingGrantFamily.Frame(requiresCounter: true));
}

[CardName("Kemba's Legion")]
public static partial class KembasLegionDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Kemba's Legion", "{5}{W}{W}", 4, 6)
        .WithSubtypes(CardSubtype.Cat, CardSubtype.Soldier)
        .WithKeyword("Vigilance")
        .WithAbility(EquipmentCountBlockingGrantFamily.Frame());
}

[CardName("Foriysian Totem")]
public static partial class ForiysianTotemDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Artifact("Foriysian Totem", "{3}")
        .WithAbility(new PrintedTransformCreatureFaces.TapMana(Seq.Of("{R}")))
        .Activated(static cost => cost.Mana("{4}{R}"), static _ => { },
            new EffectDef.AnimateSelf(4, 4, Seq.Of(CardSubtype.Giant), Seq.Of(ManaColor.Red), Seq.Of("Trample"), Seq.Of(CardType.Artifact),
                ReplaceCreatureSubtypes: true))
        .WithAbility(CreatureBlockingGrantFamily.Frame());
}

[CardName("Echo Circlet")]
public static partial class EchoCircletFactory
{
    public static Artifact Create(Player owner) => Create(BlockingAttachments.Context(owner));

    public static Artifact Create(CardBuildContext context) => BlockingAttachments.Equipment(
        context, "Echo Circlet", "{1}", AttachedBlockingGrantFamily.Frame());
}

[CardName("Vanguard's Shield")]
public static partial class VanguardsShieldFactory
{
    public static Artifact Create(Player owner) => Create(BlockingAttachments.Context(owner));

    public static Artifact Create(CardBuildContext context) => BlockingAttachments.Equipment(
        context, "Vanguard's Shield", "{3}", AttachedBlockingGrantFamily.Frame(toughness: 3));
}

[CardName("Entangler")]
public static partial class EntanglerFactory
{
    public static Enchantment Create(Player owner) => Create(BlockingAttachments.Context(owner));

    public static Enchantment Create(CardBuildContext context) => BlockingAttachments.Aura(
        context, "Entangler", "{2}{W}{W}", AttachedBlockingGrantFamily.Frame(additional: null));
}

[CardName("Iona's Blessing")]
public static partial class IonasBlessingFactory
{
    public static Enchantment Create(Player owner) => Create(BlockingAttachments.Context(owner));

    public static Enchantment Create(CardBuildContext context) => BlockingAttachments.Aura(
        context, "Iona's Blessing", "{3}{W}", AttachedBlockingGrantFamily.Frame(power: 2, toughness: 2, keyword: "Vigilance"));
}

internal static class BlockingAttachments
{
    internal static CardBuildContext Context(Player owner) =>
        new(owner, null, owner.Game?.Services ?? GameBuilder.BuildDetached().Services);

    internal static Artifact Equipment(CardBuildContext context, string name, string equipCost, FrameDef permission)
    {
        var card = new Artifact(name, "{2}", subtypes: [CardSubtype.Equipment]);
        Bind(context, card, permission);
        card.AddAbility(new EquipActivatedAbility(card, equipCost));
        return card;
    }

    internal static Enchantment Aura(CardBuildContext context, string name, string manaCost, FrameDef permission)
    {
        var card = new Enchantment(name, manaCost, subtypes: [CardSubtype.Aura]);
        Bind(context, card, permission);
        return card;
    }

    private static void Bind(CardBuildContext context, Permanent card, FrameDef permission)
    {
        card.SetOwner(context.Owner);
        card.SetController(context.Owner);
        var paragraph = PrintedLines.Of(context.Entity ?? EmbeddedCardRepository.Shared.GetByName(card.Name)!)
            .Single(line => new AttachedBlockingGrantFamily().Read(null, line.Text) is not null);
        permission.Materialize(new FrameBuildContext(card, context, 0)
        {
            SourceParagraph = new FaceParagraph(paragraph.Number, paragraph.Text),
        });
    }
}
