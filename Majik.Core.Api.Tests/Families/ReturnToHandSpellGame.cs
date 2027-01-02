using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the return-to-hand row: the permanents the words name may be chosen and no other, and the chosen one
/// alone goes to its owner's hand (CR 115.1a, 400.3, 608.2b).</summary>
internal sealed class ReturnToHandSpellGame : BoardSpellGame
{
    internal override string Row => "return-to-hand";
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "return target creature to its owner's hand";
    internal override IEnumerable<string> OtherWords =>
    [
        "return target creature to your hand", "return two target creatures to their owner's hand",
        "return target creature card to its owner's hand",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var me = casters[0];
        var mine = Put(game, me, "Grizzly Bears");
        var theirs = Put(game, foe, "Hill Giant");
        var tapped = Put(game, foe, "Memnite");
        ((Permanent)tapped).Tap();
        var enchanted = Put(game, foe, "Elite Vanguard");
        var aura = Put(game, me, "Pacifism");
        ((Permanent)aura).AttachTo((Permanent)enchanted);
        var all = new List<Card>
        {
            mine, theirs, tapped, enchanted, aura, Put(game, me, "Forest"), Put(game, foe, "Island"),
            Put(game, foe, "Darksteel Relic"), Put(game, foe, "Smuggler's Copter"), Put(game, foe, "Glorious Anthem"),
        };
        var phrase = words["return ".Length..words.LastIndexOf(" to ", StringComparison.Ordinal)];
        if (phrase == "target creature you own")
            game.Services.Effects.Register(ControlEffects.Gain((Permanent)mine, foe));
        if (phrase == "target attacking creature")
            LiveAttack.Declare(me, foe, (Permanent)mine);
        if (phrase.Contains(" and target ", StringComparison.Ordinal))
            return Pair(phrase, all, me, mine, theirs);
        if (phrase.StartsWith("target creature and all ", StringComparison.Ordinal))
            return WithAuras(game, phrase, all, me, foe, casters[^1], (Permanent)enchanted, (Permanent)aura);
        bool Named(Card c) => phrase switch
        {
            "target creature" => Is(c, "Creature"),
            "target creature you own" => Is(c, "Creature") && c.Owner == me,
            "target creature or Vehicle" => Is(c, "Creature") || Is(c, "Vehicle"),
            "target attacking creature" => ReferenceEquals(c, mine),
            "target creature an opponent controls" or "target creature you don't control" =>
                Is(c, "Creature") && c.Controller == foe,
            "target creature or Vehicle an opponent controls" =>
                (Is(c, "Creature") || Is(c, "Vehicle")) && c.Controller == foe,
            "target tapped creature" => Is(c, "Creature") && ((Permanent)c).IsTapped,
            "target enchanted permanent" => ReferenceEquals(c, enchanted),
            "target permanent" => true,
            "target nonland permanent" or "X target nonland permanents" or "six target nonland permanents"
                or "up to two target nonland permanents" => !Is(c, "Land"),
            "target nonland permanent an opponent controls" or "target nonland permanent you don't control" =>
                !Is(c, "Land") && c.Controller == foe,
            "target permanent you control" => ReferenceEquals(c.Controller, me),
            "target artifact" => Is(c, "Artifact"),
            "target artifact, enchantment, or land" => Is(c, "Artifact") || Is(c, "Enchantment") || Is(c, "Land"),
            "two target creatures" or "up to two target creatures" or "up to three target creatures"
                or "one or two target creatures" => Is(c, "Creature"),
            "any number of target creatures you control" => Is(c, "Creature") && ReferenceEquals(c.Controller, me),
            "any number of target enchantments" => Is(c, "Enchantment"),
            "up to three target creatures and/or enchantments" => Is(c, "Creature") || Is(c, "Enchantment"),
            "up to three target artifacts and/or creatures" => Is(c, "Artifact") || Is(c, "Creature"),
            "target creature or enchantment an opponent controls" =>
                (Is(c, "Creature") || Is(c, "Enchantment")) && !ReferenceEquals(c.Controller, me),
            _ => throw new InvalidOperationException($"No board names \"{phrase}\"."),
        };
        var named = all.Where(Named).ToList();
        // As many as the words ask for, another player's first.
        var count = phrase.StartsWith("two ", StringComparison.Ordinal) || phrase.StartsWith("up to two ", StringComparison.Ordinal)
            || phrase.StartsWith("one or two ", StringComparison.Ordinal) ? 2
            : phrase.StartsWith("six ", StringComparison.Ordinal) ? 6
            : phrase.StartsWith("any number of ", StringComparison.Ordinal) ? named.Count
            : phrase.StartsWith("up to three ", StringComparison.Ordinal) ? 3
            : phrase.StartsWith("X ", StringComparison.Ordinal) ? X : 1;
        var chosen = named.OrderByDescending(c => ReferenceEquals(c.Controller, foe)).Take(count).ToArray();
        // Each chosen card is in its owner's hand; every other stays, but for an Aura left with nothing to enchant.
        var stays = all.Where(c => !chosen.Contains(c) && !(c == aura && chosen.Contains(enchanted))).ToList();
        return new(
            () => $"{chosen.Count(c => c.Zone == ZoneType.Hand && c.Owner!.Zones.Hand.GetCards().Contains(c))} "
                + $"{stays.Count(c => c.Zone == ZoneType.Battlefield)}",
            $"{count} {stays.Count}")
        {
            Chosen = [.. chosen], Named = [.. named],
        };
    }

    private static Board Pair(string phrase, List<Card> all, Player me, Card mine, Card theirs)
    {
        var (first, second, chosenSecond) = phrase switch
        {
            "target permanent you control and target permanent you don't control" =>
                (all.Where(c => c.Controller == me), all.Where(c => c.Controller != me), theirs),
            "target nonland permanent you control and target nonland permanent you don't control" =>
                (all.Where(c => c.Controller == me && !Is(c, "Land")),
                    all.Where(c => c.Controller != me && !Is(c, "Land")), theirs),
            "target creature you control and target creature you don't control" =>
                (all.Where(c => Is(c, "Creature") && c.Controller == me),
                    all.Where(c => Is(c, "Creature") && c.Controller != me), theirs),
            "target creature and target land" =>
                (all.Where(c => Is(c, "Creature")), all.Where(c => Is(c, "Land")), all.First(c => Is(c, "Land"))),
            _ => throw new InvalidOperationException($"No pair for \"{phrase}\"."),
        };
        var stays = all.Where(c => c != mine && c != chosenSecond).ToArray();
        return ObserveReturns([mine, chosenSecond], stays) with
        {
            Slots = [new([mine], [.. first]), new([chosenSecond], [.. second])],
        };
    }

    private static Board WithAuras(TestGame game, string phrase, List<Card> all, Player me, Player foe, Player firstToResolve,
        Permanent host, Permanent white)
    {
        var anotherOwnersWhite = (Permanent)Put(game, foe, "Pacifism");
        var blue = (Permanent)Put(game, me, "Aqueous Form");
        var equipment = (Permanent)Put(game, foe, "Bonesplitter");
        anotherOwnersWhite.AttachTo(host);
        blue.AttachTo(host);
        equipment.AttachTo(host);
        var onlyYours = phrase == "target creature and all white Auras you own attached to it";
        var returnedWhite = firstToResolve == me ? white : anotherOwnersWhite;
        var discardedWhite = firstToResolve == me ? anotherOwnersWhite : white;
        Card[] chosen = onlyYours ? [host, returnedWhite] : [host, white, anotherOwnersWhite, blue];
        var stays = all.Where(c => c != host && c != white).Append(equipment).ToArray();
        var board = ObserveReturns(chosen, stays);
        return new Board(
            () => board.Observe() + $" {discardedWhite.Zone} {blue.Zone} {equipment.AttachedTo is null}",
            board.Expected + (onlyYours ? " Graveyard Graveyard True" : " Hand Hand True"))
        {
            Chosen = [host], Named = [.. all.OfType<Permanent>().Where(c => c.HasType(CardType.Creature))],
        };
    }

    private static Board ObserveReturns(IReadOnlyList<Card> chosen, IReadOnlyList<Card> stays) => new(
        () => $"{chosen.Count(c => c.Owner!.Zones.Hand.GetCards().Contains(c))} "
            + $"{stays.Count(c => c.Zone == ZoneType.Battlefield)}",
        $"{chosen.Count} {stays.Count}");
}
