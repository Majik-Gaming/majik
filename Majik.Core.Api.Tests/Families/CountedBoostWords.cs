using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The independent board and expectation for an instruction that counts a group.</summary>
internal sealed partial record CountedBoostWords(string FixedWords, string Noun)
{
    [GeneratedRegex(@"(?<slot>, where X is (?:the number of )?(?<noun>.+)$)|(?<slot> for each (?<noun>.+?))(?= until end of turn$| and gains? |$)")]
    private static partial Regex CountSlot();

    [GeneratedRegex(@"^[Dd]omain — ")]
    private static partial Regex DomainLabel();

    internal static CountedBoostWords? Of(string words)
    {
        if (!words.Contains(" get", StringComparison.Ordinal)
            || !words.Contains("until end of turn", StringComparison.OrdinalIgnoreCase)) return null;
        var match = CountSlot().Match(words);
        if (!match.Success) return null;
        var slot = match.Groups["slot"];
        var template = DomainLabel().Replace(words.Remove(slot.Index, slot.Length), "")
            .Replace("+X", "+1", StringComparison.Ordinal).Replace("-X", "-1", StringComparison.Ordinal);
        return new(template, match.Groups["noun"].Value);
    }

    private static readonly CardSubtype[] BasicTypes =
        [CardSubtype.Plains, CardSubtype.Island, CardSubtype.Swamp, CardSubtype.Mountain, CardSubtype.Forest];

    private static readonly CardSubtype[] PartyRoles =
        [CardSubtype.Cleric, CardSubtype.Rogue, CardSubtype.Warrior, CardSubtype.Wizard];

    internal bool IsObjectAmount => Noun.EndsWith("'s power", StringComparison.Ordinal)
        || Noun.EndsWith("'s toughness", StringComparison.Ordinal)
        || Noun is "its power" or "its toughness" or "its mana value" or "that spell's mana value"
            or "the amount of mana spent to cast that spell";

    internal bool CountsGraveyardCards => Noun == "cards in your graveyard";

    internal bool CountsGraveyardCardTypes => Noun == "card types among cards in your graveyard";

    internal bool CountsGreatestPower => Noun is "the greatest power among creatures you control"
        or "the greatest power among other creatures you control";

    internal CardSubtype? CreatureSubtype => Subtype(Noun) is { } subtype
        && SubtypeClasses.PermanentType(subtype) == CardType.Creature ? subtype : null;

    private const string Plus = " plus the number of ";
    internal const string ExiledPower = "the exiled card's power";
    private const string TheirTappedPower = "the greatest power among tapped creatures your opponents control";
    internal const string ColorsSpent = "colors of mana spent to cast this spell";
    private const string TriggeringSpellKicks = "times that spell was kicked";
    internal const string PermanentColor = "color among permanents you control";
    internal const string PermanentColors = "colors among permanents you control";
    internal const string OtherArtifactColors = "colors among other artifacts you control";
    internal const string GreatestPermanentMana = "the greatest mana value among permanents you control";
    internal const string GreatestHistoricMana = "the greatest mana value among historic permanents you control";
    internal const string GreatestArtifactMana = "the greatest mana value among artifacts you control";

    [GeneratedRegex(@"^cards? named (?<name>.+) in (?<zone>your graveyard|all graveyards|each graveyard)$")]
    private static partial Regex NamedGraveyard();

    private static int? FixedAmount(string words) => words switch
    {
        "one" or "1" => 1, "two" or "2" => 2, "three" or "3" => 3, _ => null,
    };

    internal bool CountsSourceCounters => Noun == "+1/+1 counters on ~";

    internal void Arrange(TestGame game)
    {
        if (CountsSourceCounters) return;
        if (PrintedBaseSize.Counted(Noun) is { } size)
        {
            size.Arrange(game);
            return;
        }
        if (IsObjectAmount || Noun is ColorsSpent or TriggeringSpellKicks || FixedAmount(Noun) is not null) return;
        if (Noun is PermanentColors or PermanentColor or OtherArtifactColors or "color among other artifacts you control")
        {
            foreach (var (seat, index) in game.Players.Select((seat, index) => (seat, index)))
            {
                Put(game, seat, CardDefinition.Artifact("Blue artifact", "{U}"));
                if (index % 2 == 0) Put(game, seat, CardDefinition.Artifact("Two-color artifact", "{U}{B}"));
                Put(game, seat, CardDefinition.Artifact("Colorless artifact", "{1}"));
                Put(game, seat, CardDefinition.Enchantment("Green enchantment", "{G}"));
            }
            return;
        }
        if (Noun is GreatestPermanentMana or GreatestHistoricMana or GreatestArtifactMana)
        {
            foreach (var (seat, index) in game.Players.Select((seat, index) => (seat, index)))
            {
                Put(game, seat, CardDefinition.Artifact("Artifact witness", $"{{{4 + index}}}"));
                Put(game, seat, CardDefinition.Artifact("Smaller artifact", "{2}"));
                Put(game, seat, CardDefinition.Creature("Historic witness", $"{{{4 + index}}}{{G}}", 2, 3)
                    .WithSupertype(CardSupertype.Legendary));
                Put(game, seat, CardDefinition.Enchantment("Enchantment witness", $"{{{5 + index}}}{{G}}"));
            }
            return;
        }
        if (Noun.Split(Plus) is [var first, var second])
        {
            new CountedBoostWords("", first).Arrange(game);
            new CountedBoostWords("", second).Arrange(game);
            return;
        }

        var named = NamedGraveyard().Match(Noun);
        foreach (var (seat, index) in game.Players.Select((seat, index) => (seat, index)))
        {
            if (named.Success)
            {
                var name = named.Groups["name"].Value;
                for (var copy = 0; copy <= index; copy++)
                    game.Place(seat, name, ZoneType.Graveyard);
                game.Place(seat, DefinitionBuild.Build(CardDefinition.Creature(name + " Witness", "", 2, 2).Build(), seat),
                    ZoneType.Graveyard);
                continue;
            }
            for (var copy = 0; copy <= index; copy++)
            {
                switch (Noun)
                {
                    case "cards you've drawn this turn":
                        game.Place(seat, "Island", ZoneType.Library);
                        break;
                    case "card in your hand":
                    case "cards in your hand":
                        game.Place(seat, "Island", ZoneType.Hand);
                        break;
                    case "permanent card in your graveyard":
                    case "permanent cards in your graveyard":
                    case "creature card in your graveyard":
                    case "creature cards in your graveyard":
                    case "card in your graveyard":
                    case "cards in your graveyard":
                    case "card types among cards in your graveyard":
                        game.Place(seat, "Grizzly Bears", ZoneType.Graveyard);
                        game.Place(seat, "Lightning Bolt", ZoneType.Graveyard);
                        break;
                    case "Cave cards in your graveyard":
                        game.Place(seat, DefinitionBuild.Build(
                            CardDefinition.Land("Witness Cave").WithSubtype(CardSubtype.Cave).Build(), seat), ZoneType.Graveyard);
                        break;
                    case "artifact cards in your graveyard":
                        game.Place(seat, "Ornithopter", ZoneType.Graveyard);
                        game.Place(seat, "Island", ZoneType.Graveyard);
                        break;
                    case "land cards in your graveyard":
                        game.Place(seat, "Island", ZoneType.Graveyard);
                        game.Place(seat, "Grizzly Bears", ZoneType.Graveyard);
                        break;
                    case "Arcane cards in your graveyard":
                        game.Place(seat, "Lava Spike", ZoneType.Graveyard);
                        game.Place(seat, "Shock", ZoneType.Graveyard);
                        break;
                    case "instant and sorcery cards in your graveyard":
                        game.Place(seat, "Shock", ZoneType.Graveyard);
                        game.Place(seat, "Divination", ZoneType.Graveyard);
                        game.Place(seat, "Island", ZoneType.Graveyard);
                        break;
                    case "Wolves and Werewolves you control":
                        PutType(game, seat, CardSubtype.Wolf);
                        PutType(game, seat, CardSubtype.Werewolf);
                        break;
                    case "planeswalkers you control":
                        var walker = CardDefinition.Planeswalker($"Witness Planeswalker {index} {copy}", "", 8).Build();
                        game.Place(seat, (Permanent)DefinitionBuild.Build(walker, seat));
                        break;
                    case "equipped creatures you control":
                        var host = (Permanent)game.Place(seat, "Grizzly Bears");
                        var equipment = (Permanent)game.Place(seat, "Bonesplitter");
                        using (game.Game.EnterScope()) equipment.AttachTo(host);
                        break;
                    case "basic land type among lands you control":
                    case "basic land types among lands you control":
                        game.Place(seat, "Stomping Ground");
                        game.Place(seat, index == 0 ? "Forest" : "Island");
                        // One land more than there are types on every seat, so a reading that counts the lands fails.
                        if (copy == 0) game.Place(seat, "Mountain");
                        break;
                    case "creature in your party":
                    case "creatures in your party":
                        PutType(game, seat, copy == 0 ? CardSubtype.Rogue : CardSubtype.Warrior);
                        break;
                    case TheirTappedPower:
                        ((Permanent)game.Place(seat, "Hill Giant")).Tap();
                        break;
                    default:
                        if (Subtype(Noun) is { } subtype) PutType(game, seat, subtype);
                        else game.Place(seat, Witness(Noun));
                        break;
                }
            }
        }
    }

    private static void Put(TestGame game, Player seat, CardDefinitionBuilder card) =>
        game.Place(seat, DefinitionBuild.Build(card.Build(), seat));

    private static string Witness(string noun) => noun switch
    {
        "creature you control" or "creatures you control" or "other creature you control"
            or "the greatest power among creatures you control" or "the greatest power among other creatures you control" => "Grizzly Bears",
        "your devotion to green" => "Elvish Mystic",
        "your devotion to blue" => "Merfolk Looter",
        "your devotion to black" => "Walking Corpse",
        "your devotion to red" => "Mons's Goblin Raiders",
        "legendary creatures you control" => "Isamaru, Hound of Konda",
        "snow lands you control" or "snow permanents you control" => "Snow-Covered Swamp",
        "artifacts you control" or "artifact you control" or "artifact creatures you control"
            or "artifacts your opponents control" or "artifact your opponents control" => "Ornithopter",
        "Swamp you control" => "Swamp",
        "Forest you control" => "Forest",
        "land you control" or "lands you control" or "differently named lands you control" => "Mountain",
        "Zombies on the battlefield" => "Walking Corpse",
        "Elves on the battlefield" => "Llanowar Elves",
        "Clerics on the battlefield" => "Soul Warden",
        "Elemental you control" or "Elementals you control" => "Spark Elemental",
        "Foods you control" => "Gingerbrute",
        "Vampires you control" => "Vampire Nighthawk",
        "enchantment you control" or "enchantments you control" => "Fervor",
        "Goblins you control" => "Mons's Goblin Raiders",
        _ => throw new InvalidOperationException($"No witness for the printed count '{noun}'."),
    };

    private static CardSubtype? Subtype(string noun)
    {
        var tail = noun.EndsWith(" on the battlefield", StringComparison.Ordinal) ? " on the battlefield" : " you control";
        if (!noun.EndsWith(tail, StringComparison.Ordinal)) return null;
        var word = noun[..^tail.Length];
        if (word.StartsWith("other ", StringComparison.Ordinal)) word = word["other ".Length..];
        if (word.Length == 0 || !char.IsUpper(word[0])) return null;
        return AffectedGroupFamily.SubtypeByPlural(word) ?? (Enum.TryParse<CardSubtype>(word, out var subtype) ? subtype : null);
    }

    private static void PutType(TestGame game, Player you, CardSubtype subtype)
    {
        var name = $"Witness {subtype}";
        var card = SubtypeClasses.PermanentType(subtype) switch
        {
            CardType.Land => CardDefinition.Land(name),
            CardType.Artifact => CardDefinition.Artifact(name, ""),
            CardType.Enchantment => CardDefinition.Enchantment(name, ""),
            _ => CardDefinition.Creature(name, "", 2, 5),
        };
        var permanent = (Permanent)game.Place(you, DefinitionBuild.Build(card.WithSubtype(subtype).Build(), you));
        if (subtype == CardSubtype.Aura)
        {
            var host = (Permanent)game.Place(you, "Grizzly Bears");
            permanent.AttachTo(host);
        }
    }

    internal int Count(TestGame game, Player you, Permanent? source = null, Permanent? target = null,
        IReadOnlySet<Permanent>? excluded = null)
    {
        if (CountsSourceCounters) return source?.Counters.Count(CounterType.PlusOnePlusOne) ?? 0;
        if (PrintedBaseSize.Counted(Noun) is { } size)
        {
            var boundary = PrintedBaseSize.LayerBoundary(game.Game);
            return game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>())
                .Count(p => p.Controller == you && excluded?.Contains(p) != true && size.Matches(boundary, p));
        }
        if (Noun is "its power" or "that creature's power" && target is not null)
            return Math.Max(0, target.GetEffectivePower());
        if (Noun is "its toughness" or "that creature's toughness" && target is not null)
            return Math.Max(0, target.GetEffectiveToughness());
        if ((Noun == "its toughness" || Noun.EndsWith("'s toughness", StringComparison.Ordinal)) && source is not null)
            return Math.Max(0, source.GetEffectiveToughness());
        if (Noun == "its mana value" && target is not null) return target.GetEffectiveManaValue();
        if (Noun == TriggeringSpellKicks)
            return Xunit.Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>()).Kicks.Total;
        if (Noun == "the sacrificed creature's power") return ObjectAmountWitness.PaidPower(game);
        if (Noun == ExiledPower)
        {
            // The cost is paid with a Grizzly Bears (RequiredCastPaymentFixture), so a reading that lost it fails here.
            Xunit.Assert.Contains(game.Players.SelectMany(p => p.Zones.Exile.GetCards()), c => c.Name == "Grizzly Bears");
            return 2;
        }
        if (FixedAmount(Noun) is { } fixedAmount) return fixedAmount;
        if (Noun.Split(Plus) is [var first, var second])
            return new CountedBoostWords("", first).Count(game, you, source) + new CountedBoostWords("", second).Count(game, you, source);
        if (NamedGraveyard().Match(Noun) is { Success: true } named)
        {
            var seats = named.Groups["zone"].Value == "your graveyard" ? [you] : game.Players;
            return seats.Sum(seat => seat.Zones.Graveyard.GetCards().Count(card => card.Name == named.Groups["name"].Value));
        }
        if (Noun.EndsWith("'s power", StringComparison.Ordinal) && Noun != "that creature's power" && source is not null)
            return Math.Max(0, source.GetEffectivePower());
        var board = game.Players.Where(p => p.IsInGame).SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(p => p.IsPresentOnBattlefield && excluded?.Contains(p) != true).ToArray();
        var ours = board.Where(p => p.Controller == you).ToArray();
        var grave = you.Zones.Graveyard.GetCards();
        var lands = ours.Where(p => CurrentCharacteristics.HasType(p, CardType.Land)).ToArray();
        return Noun switch
        {
            PermanentColors or PermanentColor => ours.SelectMany(p => p.GetEffectiveColors()).Distinct().Count(),
            OtherArtifactColors or "color among other artifacts you control" => ours
                .Where(p => p != source && CurrentCharacteristics.HasType(p, CardType.Artifact))
                .SelectMany(p => p.GetEffectiveColors()).Distinct().Count(),
            GreatestPermanentMana => GreatestMana(ours),
            GreatestHistoricMana => GreatestMana(ours.Where(p => CurrentCharacteristics.HasType(p, CardType.Artifact)
                || CurrentCharacteristics.HasSupertype(p, CardSupertype.Legendary) || p.HasSubtype(CardSubtype.Saga))),
            GreatestArtifactMana => GreatestMana(ours.Where(p => CurrentCharacteristics.HasType(p, CardType.Artifact))),
            "card in your hand" or "cards in your hand" => you.Zones.Hand.Count,
            "cards you've drawn this turn" => game.Services.TurnState.CardsDrawnByPlayer(you),
            "creature card in your graveyard" or "creature cards in your graveyard" => grave.Count(c => c.HasType(CardType.Creature)),
            "permanent card in your graveyard" or "permanent cards in your graveyard" =>
                grave.Count(c => new[] { CardType.Artifact, CardType.Battle, CardType.Creature,
                    CardType.Enchantment, CardType.Land, CardType.Planeswalker }.Any(c.HasType)),
            "card in your graveyard" or "cards in your graveyard" => grave.Count(),
            "land cards in your graveyard" => grave.Count(c => c.HasType(CardType.Land)),
            "artifact cards in your graveyard" => grave.Count(c => c.HasType(CardType.Artifact)),
            "Arcane cards in your graveyard" => grave.Count(c => c.HasSubtype(CardSubtype.Arcane)),
            "instant and sorcery cards in your graveyard" => grave.Count(c => c.HasType(CardType.Instant) || c.HasType(CardType.Sorcery)),
            "Wolves and Werewolves you control" => ours.Count(c => c.HasSubtype(CardSubtype.Wolf) || c.HasSubtype(CardSubtype.Werewolf)),
            "card types among cards in your graveyard" => DistinctCardTypes(grave),
            "basic land type among lands you control" or "basic land types among lands you control" =>
                BasicTypes.Count(t => lands.Any(c => CurrentCharacteristics.HasSubtype(c, t))),
            "differently named lands you control" => lands.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count(),
            "land you control" or "lands you control" => lands.Length,
            "creature you control" or "creatures you control" => ours.Count(c => c.IsEffectivelyCreature()),
            "other creature you control" => ours.Count(c => c != source && c.IsEffectivelyCreature()),
            "the greatest power among creatures you control" or "the greatest power among other creatures you control" =>
                ours.Where(c => c.IsEffectivelyCreature() && (!Noun.Contains("other", StringComparison.Ordinal) || c != source))
                    .Select(c => c.GetEffectivePower()).DefaultIfEmpty(0).Max(),
            "creature in your party" or "creatures in your party" =>
                Party(0, []),
            "your devotion to green" => Devotion('G'),
            "your devotion to blue" => Devotion('U'),
            "your devotion to black" => Devotion('B'),
            "your devotion to red" => Devotion('R'),
            "Cave cards in your graveyard" => grave.Count(c => c.HasSubtype(CardSubtype.Cave)),
            "legendary creatures you control" => ours.Count(c => c.IsEffectivelyCreature()
                && CurrentCharacteristics.HasSupertype(c, CardSupertype.Legendary)),
            "snow lands you control" => lands.Count(c => CurrentCharacteristics.HasSupertype(c, CardSupertype.Snow)),
            "snow permanents you control" => ours.Count(c => CurrentCharacteristics.HasSupertype(c, CardSupertype.Snow)),
            "artifacts you control" or "artifact you control" => ours.Count(c => CurrentCharacteristics.HasType(c, CardType.Artifact)),
            "artifact creatures you control" => ours.Count(c => c.IsEffectivelyCreature() && CurrentCharacteristics.HasType(c, CardType.Artifact)),
            "artifacts your opponents control" or "artifact your opponents control" => board.Count(c => Theirs(c)
                && CurrentCharacteristics.HasType(c, CardType.Artifact)),
            TheirTappedPower => board.Where(c => Theirs(c) && c.IsTapped && c.IsEffectivelyCreature())
                .Select(c => c.GetEffectivePower()).DefaultIfEmpty(0).Max(),
            "planeswalkers you control" => ours.Count(c => c.IsEffectivePlaneswalker()),
            "equipped creatures you control" => ours.Count(c => c.IsEffectivelyCreature()
                && board.Any(item => item.HasSubtype(CardSubtype.Equipment) && ReferenceEquals(item.AttachedTo, c))),
            "enchantment you control" or "enchantments you control" => ours.Count(c => CurrentCharacteristics.HasType(c, CardType.Enchantment)),
            "Swamp you control" => OfSubtype(lands, CardSubtype.Swamp),
            "Forest you control" => OfSubtype(lands, CardSubtype.Forest),
            "Zombies on the battlefield" => OfSubtype(board, CardSubtype.Zombie),
            "Elves on the battlefield" => OfSubtype(board, CardSubtype.Elf),
            "Clerics on the battlefield" => OfSubtype(board, CardSubtype.Cleric),
            "Elemental you control" or "Elementals you control" => OfSubtype(ours, CardSubtype.Elemental),
            "Foods you control" => OfSubtype(ours, CardSubtype.Food),
            "Vampires you control" => OfSubtype(ours, CardSubtype.Vampire),
            "Goblins you control" => OfSubtype(ours, CardSubtype.Goblin),
            _ when Subtype(Noun) is { } subtype => OfSubtype(
                (Noun.EndsWith(" on the battlefield", StringComparison.Ordinal) ? board : ours)
                    .Where(c => c != source || !Noun.StartsWith("other ", StringComparison.Ordinal)), subtype),
            _ => throw new InvalidOperationException($"No expectation for the printed count '{Noun}'."),
        };

        static int GreatestMana(IEnumerable<Permanent> cards) =>
            cards.Select(p => p.GetEffectiveManaValue()).DefaultIfEmpty(0).Max();

        bool Theirs(Permanent card) => game.Game.AreOpponents(you.Id, card.Controller!.Id);

        int Devotion(char color) => ours.Sum(c => (c.ManaCost ?? "").Split('}').Count(symbol => symbol.Contains(color)));

        int Party(int role, HashSet<Permanent> chosen)
        {
            if (role == PartyRoles.Length) return chosen.Count;
            var best = Party(role + 1, chosen);
            foreach (var candidate in ours.Where(c => c.IsEffectivelyCreature()
                && CurrentCharacteristics.HasSubtype(c, PartyRoles[role])))
            {
                if (!chosen.Add(candidate)) continue;
                best = Math.Max(best, Party(role + 1, chosen));
                chosen.Remove(candidate);
            }
            return best;
        }

        static int OfSubtype(IEnumerable<Permanent> cards, CardSubtype type) =>
            cards.Count(c => CurrentCharacteristics.HasSubtype(c, type));
    }

    internal static int DistinctCardTypes(IEnumerable<ICard> cards) =>
        Enum.GetValues<CardType>().Count(type => cards.Any(card => card.HasType(type)));

    internal TurnChangeWords Change(TestGame game, Player you, Permanent? source = null, Permanent? target = null)
    {
        return Change(Count(game, you, source, target));
    }

    internal TurnChangeWords Change(int amount)
    {
        var axes = TurnChangeWords.Of(FixedWords);
        return axes with { Power = axes.Power * amount, Toughness = axes.Toughness * amount };
    }
}

internal sealed partial record TriggeredWords
{
    internal CountedBoostWords? Boost { get; init; }

    private static TriggeredWords? InterpretBoost(string trigger, string effect)
    {
        if (effect.EndsWith(CountedAttackPumpInAGameTests.Pump, StringComparison.Ordinal)
            && TriggeredEffectGame.Reading(trigger, effect) is { } attackPump) return attackPump;
        return CountedBoostWords.Of(effect) is { } counted
            ? Of($"{trigger}, {counted.FixedWords}.") with { Boost = counted }
            : null;
    }
}
