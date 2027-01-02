using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Services;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the return-group row: every permanent the words name goes to its owner's hand, also one the caster
/// only controls, and every other stays (CR 400.3, 608.2c, 611.2c).</summary>
internal sealed class ReturnGroupSpellGame : BoardSpellGame
{
    internal override string Row => "return-group";
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "return all creatures to their owners' hands";
    internal override IEnumerable<string> OtherWords =>
    [
        "return all creatures to your hand", "return all creature cards to their owners' hands",
        "return all creatures from the graveyard to their owners' hands", "return all creatures to their owner's hand",
    ];

    private static readonly HashSet<string> Green = ["Grizzly Bears", "Hardened Scales"];
    private static readonly HashSet<string> Blue = ["Fugitive Wizard"];

    // Printed mana values; the X these games cast with is 3.
    private static readonly Dictionary<string, int> ManaValues = new(StringComparer.Ordinal)
    {
        ["Grizzly Bears"] = 2, ["Hill Giant"] = 4, ["Fugitive Wizard"] = 1, ["Memnite"] = 0, ["Elite Vanguard"] = 1,
        ["Darksteel Relic"] = 0, ["Glorious Anthem"] = 3, ["Hardened Scales"] = 1, ["Forest"] = 0, ["Island"] = 0,
    };

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var me = casters[0];
        var attackers = new[] { (Permanent)Put(game, foe, "Hill Giant"), (Permanent)Put(game, foe, "Fugitive Wizard") };
        // Another player's creature that the caster controls goes to that player's hand (CR 108.3, 400.3).
        var borrowed = (Permanent)Put(game, foe, "Elite Vanguard");
        game.Services.Effects.Register(ControlEffects.Gain(borrowed, me));
        var all = new List<Card>
        {
            attackers[0], attackers[1], borrowed, Put(game, me, "Grizzly Bears"), Put(game, foe, "Memnite"),
            Put(game, me, "Darksteel Relic"), Put(game, foe, "Darksteel Relic"), Put(game, foe, "Glorious Anthem"),
            Put(game, me, "Hardened Scales"), Put(game, me, "Forest"), Put(game, foe, "Island"),
        };
        var group = words["return ".Length..words.IndexOf(" to ", StringComparison.Ordinal)];
        const string withoutCounters = "each creature without a +1/+1 counter on it";
        if (group == withoutCounters)
            CountersService.Add(attackers[0], CounterType.PlusOnePlusOne, 1);
        const string nonHistoric = "each nonland permanent that's not historic";
        if (group == nonHistoric)
        {
            all.Add(Put(game, me, "Isamaru, Hound of Konda"));
            all.Add(game.Place(foe, new Enchantment("Witness Saga", "{2}", subtypes: [CardSubtype.Saga])));
        }
        if (group == "all attacking creatures")
        {
            game.SetTurn(foe);
            LiveAttack.Declare(foe, me, attackers);
        }
        bool Mine(Card c) => c == borrowed || (casters.Contains(c.Owner!));
        bool Named(Card c) => group switch
        {
            "all attacking creatures" => attackers.Contains(c),
            "all nonland permanents" => !Is(c, "Land"),
            "all noncreature, nonland permanents" => !Is(c, "Creature") && !Is(c, "Land"),
            withoutCounters => Is(c, "Creature") && c != attackers[0],
            "all nonland permanents target player controls" => !Is(c, "Land") && c.Controller == foe,
            nonHistoric => !c.CardTypes.Contains(CardType.Land) && !c.CardTypes.Contains(CardType.Artifact)
                && !c.Supertypes.Contains(CardSupertype.Legendary) && !c.Subtypes.Contains(CardSubtype.Saga),
            "all nonland permanents with mana value X or less" => !Is(c, "Land") && ManaValues[c.Name] <= 3,
            "all creatures" => Is(c, "Creature"),
            "all green permanents" => Green.Contains(c.Name),
            "all nonblue creatures" => Is(c, "Creature") && !Blue.Contains(c.Name),
            "all creatures you control" => Is(c, "Creature") && Mine(c),
            "all artifacts" => Is(c, "Artifact"),
            "all artifacts and enchantments" => Is(c, "Artifact") || Is(c, "Enchantment"),
            "all artifacts you control" => Is(c, "Artifact") && Mine(c),
            "all lands" => Is(c, "Land"),
            "all permanents" => true,
            _ => throw new InvalidOperationException($"No board names \"{group}\"."),
        };
        var expected = string.Join(' ', all.Select(c => Named(c) ? "hand" : "stays"));
        return new Board(
            () => string.Join(' ', all.Select(c => c.Zone == ZoneType.Battlefield ? "stays"
                : c.Owner!.Zones.Hand.GetCards().Contains(c) ? "hand" : c.Zone.ToString())),
            expected)
        {
            Slots = group == "all nonland permanents target player controls"
                ? [new TargetSlot([foe], [.. game.Players])] : null,
        };
    }
}
