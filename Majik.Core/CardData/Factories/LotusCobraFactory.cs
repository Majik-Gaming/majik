using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

[CardName("Lotus Cobra")]
public static class LotusCobraFactory
{
    public const string CardName = "Lotus Cobra";
    public const string PrintedManaCost = "{1}{G}";
    public const int Power = 2;
    public const int Toughness = 1;
    public const ManaColor DefaultColor = ManaColor.Green;

    public static Creature Create(Player owner) => Create(owner, triggers: null, colorPicker: null);

    public static Creature Create(Player owner, TriggerManager? triggers, Func<ManaColor>? colorPicker)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(CardName, PrintedManaCost, Power, Toughness, subtypes: [CardSubtype.Snake]);
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 603.3, 605.1b: a land entering puts a mandatory trigger on the stack.
        // The firing's controller chooses a color as that trigger resolves.
        Permanent source = card;
        var landfallEffect = new Effect(
            $"{CardName}: landfall — add one mana of any color",
            async rc =>
            {
                var controller = rc.You(source);
                var color = colorPicker?.Invoke() ?? DefaultColor;
                if (rc.Decisions.IsSeated(controller))
                    color = await rc.Decisions.ManaColorAsync(controller, rc.Game, $"{CardName}: mana color", color, rc.Ct)
                        .ConfigureAwait(false);

                controller.AddManaToPool(BuildOneManaOfColor(color), rc.ManaSource(source), ManaDuration.Step);
            });

        var landfallTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnLandEntersUnderControl(owner),
            effects: [landfallEffect],
            activeZones: [ZoneType.Battlefield]);
        card.AddAbility(landfallTrigger);
        triggers?.RegisterTriggeredAbility(landfallTrigger);
        return card;
    }

    // CR 105.2: any color is WUBRG. An invalid fallback pick maps to green.
    public static ManaCost BuildOneManaOfColor(ManaColor color) => ManaCost.OneOf(color);
}
