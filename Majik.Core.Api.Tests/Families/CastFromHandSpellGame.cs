using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of the cast-from-hand row. Each controller of the spell holds a creature card of mana value N, one of N + 1 and
/// a land, and every opponent holds a creature of mana value N too. As the spell resolves, its controller is offered exactly
/// their own card of mana value N or less (never a land, CR 305.9), and casts it without paying (CR 118.9, 608.2g).
/// </summary>
internal sealed class CastFromHandSpellGame : BoardSpellGame
{
    // A creature of each mana value.
    private static readonly string[] Creatures =
        ["Memnite", "Elite Vanguard", "Grizzly Bears", "Centaur Courser", "Hill Giant", "Spined Wurm"];

    internal override string Row => "cast-from-hand";

    internal override string Words => Of("3");

    internal override IEnumerable<string> OtherWords =>
    [
        "you may cast a spell with mana value 3 or greater from your hand without paying its mana cost",
        "you may cast a spell with mana value 3 or less from your graveyard without paying its mana cost",
        "you may cast a creature spell with mana value 3 or less from your hand without paying its mana cost",
        "you may cast a spell with mana value X or less from your hand without paying its mana cost",
        "you may cast a spell with mana value 03 or less from your hand without paying its mana cost",
        "you may cast a spell from your hand without paying its mana cost",
    ];

    private static string Of(string value) =>
        $"you may cast a spell with mana value {value} or less from your hand without paying its mana cost";

    // Use a fixture X distinct from the printed fixed bounds (2 through 5) so substituting X changes the offer.
    private protected override int FixtureX => 1;

    internal Board ArrangeOriginal(Scene scene, SpellDef spell) =>
        Arrange(scene.Game, [scene.You], Maximum(spell, FixtureX));

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var reading = new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{words}");
        var spell = InstructionSpellInAGameTests.Family.DefineSpell(reading)
            ?? throw new InvalidOperationException($"The hand-cast proof cannot read '{words}'.");
        return Arrange(game, casters, Maximum(spell, X));
    }

    private protected override Board ArrangePrinted(TestGame game, IReadOnlyList<Player> casters, Player foe,
        CardEntity card, string words)
    {
        var board = Arrange(game, casters, foe, words);
        return NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Spell is
            { Targets.Count: 1, Effect: EffectDef.Sequence
                { Steps: [EffectDef.Sequence { Steps: [EffectDef.GainControl, ..] }, EffectDef.CastFromHandForFree] } }
            ? board with { Chosen = [Put(game, foe, "Grizzly Bears")] }
            : board;
    }

    private static int Maximum(SpellDef spell, int announcedX)
    {
        var bound = ((EffectDef.CastFromHandForFree)spell.Effect).Maximum;
        return bound == QuantityDef.AnnouncedX ? announcedX : ((QuantityDef.Fixed)bound).Value;
    }

    private static Board Arrange(TestGame game, IReadOnlyList<Player> casters, int maximum)
    {
        var offered = new List<string>();
        var mine = new List<(Player Caster, Card Within, Card Above, Card Land)>();
        foreach (var caster in casters)
        {
            var within = game.Place(caster, Creatures[maximum], ZoneType.Hand);
            var above = game.Place(caster, Creatures[maximum + 1], ZoneType.Hand);
            var land = game.Place(caster, "Forest", ZoneType.Hand);
            mine.Add((caster, within, above, land));
            game.Script(caster).QueueFromHand(candidates =>
            {
                offered.Add($"{caster.Name}: {string.Join(",", candidates.Select(c => c.Name).Order())}");
                return within;
            });
        }

        var theirs = game.Players.Except(casters).Select(p => game.Place(p, Creatures[maximum], ZoneType.Hand)).ToList();
        static string Where(Card card) => $"{card.Name}:{card.Zone}:{((card as Permanent)?.Controller ?? card.Owner)!.Name}";
        string Seen() => string.Join(" ",
            offered.Concat(mine.SelectMany(m => new[] { Where(m.Within), Where(m.Above), Where(m.Land) })).Concat(theirs.Select(Where)));
        // CR 608.2: the copy resolves first, so its controller is asked first.
        var expected = string.Join(" ", casters.Reverse().Select(c => $"{c.Name}: {Creatures[maximum]}")
            .Concat(mine.SelectMany(m => new[]
            {
                $"{m.Within.Name}:{ZoneType.Battlefield}:{m.Caster.Name}",
                $"{m.Above.Name}:{ZoneType.Hand}:{m.Caster.Name}",
                $"{m.Land.Name}:{ZoneType.Hand}:{m.Caster.Name}",
            }))
            .Concat(theirs.Select(c => $"{c.Name}:{ZoneType.Hand}:{c.Owner!.Name}")));
        return new(Seen, expected);
    }
}
