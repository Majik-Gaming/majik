using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Draw a card for each ...", "you gain N life for each ...", "each opponent loses life equal to the number of ..."
/// as the games of every frame read it: from the words and the board, never from the engine's reading. It puts out
/// each thing counted, its own number at each seat (CR 109.5), and says what one resolution does (CR 608.2h).</summary>
internal sealed partial class CountedWords
{
    [GeneratedRegex(@"^(?<verb>draw a card|target player gains [0-9]+ life|you gain [0-9]+ life|you lose [0-9]+ life|(?:each|target) (?:player|opponent) loses [0-9]+ life) for each (?<noun>.+)$|^(?<verb>draw cards|you gain life|you lose life|(?:each|target) (?:player|opponent) loses life) equal to the number of (?<noun>.+)$")]
    private static partial Regex Sentence();

    [GeneratedRegex(@"^(?<other>other )?(?<distinct>differently named )?(?<nontoken>nontoken )?(?:(?<state>tapped|green|black|basic|legendary) )?(?:(?<head>artifacts and enchantments|creatures?|artifacts?|lands?|tokens?|instant and sorcery|[A-Z][a-z]+) )?(?<card>cards? )?(?<where>you control|your opponents control|on the battlefield|in your graveyard|in all graveyards|in your hand)$")]
    private static partial Regex Noun();

    private const string YourLifeLost = "the life you've lost this turn";
    private const string TotalLifeLost = "the total life lost by all players this turn";
    private const string GreenDevotion = "your devotion to green";
    private const string GreatestToughness = "the greatest toughness among other creatures you control";
    private const string GreatestManaValue = "the greatest mana value among creatures you control";
    private const string Speed = "your speed";
    internal const string BodyDifference = "the difference between that creature's power and its toughness";

    [GeneratedRegex(@"^(?<verb>draw cards|you gain life|target (?:player|opponent) loses life) equal to (?<amount>.+)$")]
    private static partial Regex EqualTo();

    private readonly string _verb;
    private readonly Match _noun;
    private readonly string _special;

    // "... plus the number of artifacts on the battlefield": the second count, added to this one (CR 608.2h).
    private CountedWords? _plus;
    private string? _named;
    private int _offset;
    private Player? _attackingSeat;

    internal bool ReadsPaidCreature => _special is "the sacrificed creature's power" or "the sacrificed creature's mana value";

    internal static CountedWords? ForTokens(string words)
    {
        if (words is "the sacrificed creature's power" or "the sacrificed creature's mana value"
            or "the amount of life you gained this turn")
            return new("", Match.Empty, words);
        var offset = 0;
        if (words.StartsWith("two plus ", StringComparison.Ordinal))
        {
            offset = 2;
            words = words[9..];
        }
        if (words.StartsWith("the number of ", StringComparison.Ordinal)) words = words[14..];
        if (words == "the greatest power among creatures you control") return Of("draw cards equal to " + words);
        if (words is "basic land type among lands you control" or "your life total" or "attacking creatures"
            or "card types among cards in your graveyard" or "opponents you attacked this turn"
            or "creature you control that's a Wolf or a Werewolf" or "tapped artifacts and/or creatures you control"
            or "your devotion to white" or "your devotion to black"
            or "white mana symbol in the mana costs of permanents you control" or "creature in your party"
            or "permanent you control" or "permanents you control")
            return new("", Match.Empty, words);
        var named = words.StartsWith("cards named ", StringComparison.Ordinal) ? "cards named " : "card named ";
        const string graveyard = " in your graveyard";
        if (words.StartsWith(named, StringComparison.Ordinal) && words.EndsWith(graveyard, StringComparison.Ordinal))
            return new("", Match.Empty) { _named = words[named.Length..^graveyard.Length], _offset = offset };
        return offset == 0 ? Of("draw cards equal to the number of " + words, readsTokenCounts: true) : null;
    }

    private CountedWords(string verb, Match noun, string special = "") => (_verb, _noun, _special) = (verb, noun, special);

    internal bool TargetsPlayer => _verb.StartsWith("target ", StringComparison.Ordinal);
    internal bool TargetsCreature => _special is "target creature's power" or "target creature's toughness";
    internal bool ReadsEntrant => _special is BodyDifference or "that creature's power";
    internal bool LosesLife => _verb.Contains("lose", StringComparison.Ordinal);
    internal int Body(int power, int toughness) => _special == BodyDifference ? Math.Abs(power - toughness)
        : Math.Max(0, _special.EndsWith("toughness", StringComparison.Ordinal) ? toughness : power);
    internal bool ReadsSourceBody => _special is "its power" or "~'s power" or "this creature's power"
        or "its toughness" or "~'s toughness" or "this creature's toughness";
    /// <summary>Whether the count is taken before the ability resolves: the instruction itself changes it (life lost by the
    /// loss, a hand by the draw), or a body is read as it last was. Everything else is counted once it has resolved.</summary>
    internal bool IsTakenBefore => ReadsSourceBody || ReadsEntrant || TargetsCreature || _special is YourLifeLost or TotalLifeLost
        || _special.Length == 0 && Zone == ZoneType.Hand || _plus is { IsTakenBefore: true };
    private CountedBoostWords? Group => _special is CountedBoostWords.PermanentColors or CountedBoostWords.PermanentColor or CountedBoostWords.OtherArtifactColors
        or "color among other artifacts you control" or CountedBoostWords.GreatestPermanentMana
        or CountedBoostWords.GreatestHistoricMana or CountedBoostWords.GreatestArtifactMana
        || PrintedBaseSize.Counted(_special) is not null
        ? new("", _special) : null;
    internal bool TargetsOpponent => _verb.StartsWith("target opponent ", StringComparison.Ordinal);
    internal bool LosesEachPlayer => _verb.StartsWith("each player loses ", StringComparison.Ordinal);

    /// <summary>The words of <paramref name="instruction"/>, in either capital, or null when they say no counted amount.</summary>
    internal static CountedWords? Of(string instruction, bool readsTokenCounts = false)
    {
        if (instruction.Length == 0) return null;
        const string greatestPower = "draw cards equal to the greatest power among creatures you control";
        if (string.Equals(instruction, greatestPower, StringComparison.OrdinalIgnoreCase))
            return new("draw cards", Match.Empty, "greatest power among creatures you control");
        var equalTo = EqualTo().Match(char.ToLowerInvariant(instruction[0]) + instruction[1..]);
        if (equalTo.Success)
        {
            var amount = equalTo.Groups["amount"].Value;
            const string numberOf = "the number of ";
            if (amount.StartsWith(numberOf, StringComparison.Ordinal)) amount = amount[numberOf.Length..];
            var count = new CountedWords(equalTo.Groups["verb"].Value, Match.Empty, amount);
            if (count.Group is not null || count.ReadsSourceBody || count.ReadsEntrant || count.TargetsCreature)
                return count;
        }
        const string gain = "you gain life equal to ";
        if (instruction.StartsWith(gain, StringComparison.OrdinalIgnoreCase)
            && instruction[gain.Length..] is GreenDevotion or GreatestToughness or GreatestManaValue or Speed or YourLifeLost or TotalLifeLost)
            return new("you gain life", Match.Empty, instruction[gain.Length..]);
        var sentence = Sentence().Match(char.ToLowerInvariant(instruction[0]) + instruction[1..]);
        if (!sentence.Success) return null;
        var nounWords = sentence.Groups["noun"].Value;
        var special = new CountedWords(sentence.Groups["verb"].Value, Match.Empty, nounWords);
        if (special.Group is not null) return special;
        if (nounWords.Split(" plus the number of ") is [var first, var second])
        {
            string With(string part) => instruction[..^nounWords.Length] + part;
            if (Of(With(first), readsTokenCounts) is not { } one || Of(With(second), readsTokenCounts) is not { } other)
                return null;
            one._plus = other;
            return one;
        }
        if (nounWords is "opponents you have" or "creature that died this turn")
            return new(sentence.Groups["verb"].Value, Match.Empty, nounWords);
        var noun = Noun().Match(nounWords);
        return noun.Success && (readsTokenCounts || !noun.Groups["distinct"].Success && !noun.Groups["nontoken"].Success
                && noun.Groups["state"].Value is not ("basic" or "legendary"))
            && (Head(noun) is not { Length: > 0 } head || head is "creature" or "artifact" or "land" or "instant and sorcery" or Either
                || readsTokenCounts && head == "token"
                || Enum.TryParse<CardSubtype>(head, out _))
            ? new(sentence.Groups["verb"].Value, noun) : null;
    }

    private const string Either = "artifacts and enchantments";

    private static string Head(Match noun) => noun.Groups["head"].Value is var head && head.StartsWith("creature", StringComparison.Ordinal)
        ? "creature" : head == Either ? Either : head.StartsWith("artifact", StringComparison.Ordinal) ? "artifact"
            : head.StartsWith("land", StringComparison.Ordinal) ? "land"
            : head is "tokens" ? "token"
            : head is "Elves" ? "Elf" : head.EndsWith('s') && Enum.TryParse<CardSubtype>(head[..^1], out _) ? head[..^1] : head;

    private string Where => _noun.Groups["where"].Value;

    private bool EverySeat => Where is "on the battlefield" or "in all graveyards";
    private bool DistinctNames => _noun.Groups["distinct"].Success;

    private ZoneType Zone => Where is "in your graveyard" or "in all graveyards" ? ZoneType.Graveyard
        : Where == "in your hand" ? ZoneType.Hand : ZoneType.Battlefield;

    /// <summary>Whether a spell resolving into "your" graveyard adds to the count: any card there is counted.</summary>
    internal bool CountsAnyCardInAGraveyard => Zone == ZoneType.Graveyard && Head(_noun) is "" or "instant and sorcery";
    internal bool CountsMatchingNewCreatures => Zone == ZoneType.Battlefield && (EverySeat || Where == "you control")
        && Head(_noun) == "creature" && !_noun.Groups["state"].Success;

    /// <summary>Puts out each seat's own number of the things counted, and one card of another kind beside them where the
    /// words name a kind.</summary>
    internal void Arrange(TestGame game, Player? controller = null)
    {
        _plus?.Arrange(game, controller);
        if (_special == "creature in your party")
        {
            new CountedBoostWords("", _special).Arrange(game);
            return;
        }
        if (_special == "the amount of life you gained this turn")
        {
            using var scope = game.Game.EnterScope();
            for (var i = 0; i < game.Players.Count; i++)
            {
                Fx.GainLife(game.Players[i], i + 2);
                Fx.LoseLife(game.Players[i], i + 1);
            }
            return;
        }
        if (_special is YourLifeLost or TotalLifeLost)
        {
            using var scope = game.Game.EnterScope();
            for (var i = 0; i < game.Players.Count; i++)
            {
                Fx.LoseLife(game.Players[i], i + 2);
                Fx.GainLife(game.Players[i], 1);
            }
            return;
        }
        if (_special == GreenDevotion)
        {
            for (var i = 0; i < game.Players.Count; i++)
            {
                game.Place(game.Players[i], "Kalonian Tusker");
                if (i % 2 == 1) game.Place(game.Players[i], "Llanowar Elves");
            }
            return;
        }
        if (_special == Speed)
        {
            foreach (var seat in game.Players) seat.Speed = 2;
            return;
        }
        if (_special is GreatestToughness or GreatestManaValue)
        {
            foreach (var seat in game.Players)
            {
                game.Place(seat, "Ornithopter");
                game.Place(seat, "Grizzly Bears");
                game.Place(seat, "Giant Spider");
            }
            return;
        }
        if (Group is { } group)
        {
            group.Arrange(game);
            return;
        }
        if (ReadsSourceBody || ReadsEntrant || TargetsCreature || ReadsPaidCreature) return;
        if (_special == "opponents you have") return;
        if (_special == "your life total") return;
        if (_special == "opponents you attacked this turn")
        {
            _attackingSeat = controller ?? game.Bob;
            var defender = game.Players.First(seat => seat != _attackingSeat);
            LiveAttack.Declare(_attackingSeat, defender, (Permanent)game.Place(_attackingSeat, "Grizzly Bears"));
            LiveAttack.End(_attackingSeat);
            return;
        }
        if (_special == "attacking creatures")
        {
            LiveAttack.Declare(game.Bob, game.Alice, (Permanent)game.Place(game.Bob, "Grizzly Bears"));
            game.Place(game.Bob, "Rumbling Baloth");
            return;
        }
        if (_named is not null || _special is "basic land type among lands you control"
            or "card types among cards in your graveyard" or "creature you control that's a Wolf or a Werewolf"
            or "tapped artifacts and/or creatures you control" or "your devotion to white" or "your devotion to black"
            or "white mana symbol in the mana costs of permanents you control")
        {
            for (var i = 0; i < game.Players.Count; i++)
            {
                var seat = game.Players[i];
                if (_named is not null)
                {
                    for (var j = 0; j <= i; j++)
                        game.Place(seat, (Card)DefinitionBuild.Build(CardDefinition.Sorcery(_named, "").Build(), seat), ZoneType.Graveyard);
                    game.Place(seat, "Shock", ZoneType.Graveyard);
                }
                else if (_special == "basic land type among lands you control")
                {
                    game.Place(seat, "Plains");
                    game.Place(seat, "Plains");
                    if (i > 0) game.Place(seat, "Island");
                }
                else if (_special == "card types among cards in your graveyard")
                {
                    game.Place(seat, "Shock", ZoneType.Graveyard);
                    game.Place(seat, "Ornithopter", ZoneType.Graveyard);
                    if (i > 0) game.Place(seat, "Plains", ZoneType.Graveyard);
                }
                else if (_special == "creature you control that's a Wolf or a Werewolf")
                {
                    PutFixture(game, seat, CardDefinition.Creature("Fixture Wolf", "", 2, 2)
                        .WithSubtype(CardSubtype.Wolf).WithSubtype(CardSubtype.Werewolf));
                    if (i > 0) PutFixture(game, seat, CardDefinition.Creature("Fixture Werewolf", "", 2, 2)
                        .WithSubtype(CardSubtype.Werewolf));
                    game.Place(seat, "Grizzly Bears");
                }
                else if (_special == "tapped artifacts and/or creatures you control")
                {
                    ((Permanent)game.Place(seat, "Ornithopter")).Tap();
                    game.Place(seat, "Grizzly Bears");
                    if (i > 0) ((Permanent)game.Place(seat, "Sol Ring")).Tap();
                }
                else
                {
                    PutFixture(game, seat, CardDefinition.Creature("Fixture Devotee", "{W}{B}", 2, 2));
                    if (i > 0) PutFixture(game, seat, CardDefinition.Creature("Fixture Devotee", "{W}{W}{B}{B}", 2, 2));
                }
            }
            return;
        }
        if (_special == "creature that died this turn")
        {
            foreach (var seat in game.Players)
                game.Leave((Permanent)game.Place(seat, "Grizzly Bears"), ZoneType.Graveyard);
            game.Leave((Permanent)game.Place(game.Alice, "Ornithopter"), ZoneType.Exile);
            game.Leave((Permanent)game.Place(game.Alice, "Island"), ZoneType.Graveyard);
            return;
        }
        if (_special == "greatest power among creatures you control")
        {
            for (var i = 0; i < game.Players.Count; i++)
            {
                var seat = game.Players[i];
                game.Place(seat, "Grizzly Bears");
                var definition = CardDefinition.Creature("Fixture Large Creature", "", i + 3, 8).Build();
                game.Place(seat, (Card)DefinitionBuild.Build(definition, seat));
            }
            return;
        }
        var seats = game.Players.ToList();
        for (var seatIndex = 0; seatIndex < seats.Count; seatIndex++)
        {
            var seat = seats[seatIndex];
            for (var i = 0; i <= seatIndex; i++)
                if (DistinctNames && Head(_noun) == "land")
                {
                    var land = CardDefinition.Land($"Fixture Land {i}").Build();
                    game.Place(seat, (Card)DefinitionBuild.Build(land, seat), Zone);
                    game.Place(seat, (Card)DefinitionBuild.Build(land, seat), Zone);
                }
                else Put(game, seat, i);
            if (Zone == ZoneType.Graveyard && Head(_noun).Length > 0) game.Place(seat, "Island", ZoneType.Graveyard);
            if (_noun.Groups["nontoken"].Success && Zone == ZoneType.Battlefield)
                ((Permanent)game.Place(seat, "Grizzly Bears")).MarkAsToken();
            if (_noun.Groups["state"].Value == "basic") game.Place(seat, "Stomping Ground", Zone);
            if (_noun.Groups["state"].Value == "legendary") game.Place(seat, "Grizzly Bears", Zone);
        }
    }

    private static void PutFixture(TestGame game, Player seat, CardDefinitionBuilder definition) =>
        game.Place(seat, (Card)DefinitionBuild.Build(definition.Build(), seat));

    private void Put(TestGame game, Player seat, int index)
    {
        var head = Head(_noun);
        if (head.Length == 0) game.Place(seat, "Island", Zone);
        else if (head == "creature")
        {
            if (_noun.Groups["state"].Value == "legendary")
            {
                var definition = CardDefinition.Creature($"Fixture Legendary {index}", "", 2, 2)
                    .WithSupertype(CardSupertype.Legendary).Build();
                game.Place(seat, (Card)DefinitionBuild.Build(definition, seat), Zone);
                return;
            }
            var black = _noun.Groups["state"].Value == "black";
            if (black) game.Place(seat, "Grizzly Bears", Zone);
            var card = game.Place(seat, black ? "Walking Corpse" : "Grizzly Bears", Zone);
            if (_noun.Groups["state"].Value == "tapped") ((Permanent)card).Tap();
        }
        else if (head is "Forest") game.Place(seat, "Forest", Zone);
        else if (head is "Plains") game.Place(seat, "Plains", Zone);
        else if (head == "token") ((Permanent)game.Place(seat, "Grizzly Bears")).MarkAsToken();
        else if (head == "land") game.Place(seat, "Mountain", Zone);
        else if (head == "Aura")
        {
            // CR 704.5m: an Aura on nothing leaves, so each one is on a creature of its seat.
            var host = (Permanent)game.Place(seat, (Card)DefinitionBuild.Build(
                CardDefinition.Creature("Fixture Host", "", 1, 4).Build(), seat));
            ((Permanent)game.Place(seat, "Holy Strength")).AttachTo(host);
        }
        else if (head == Either)
        {
            game.Place(seat, (Card)DefinitionBuild.Build(CardDefinition.Artifact("Fixture Artifact", "").Build(), seat), Zone);
            game.Place(seat, (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Enchantment", "").Build(), seat), Zone);
        }
        else if (head == "instant and sorcery")
        {
            game.Place(seat, "Shock", Zone);
            game.Place(seat, "Divination", Zone);
        }
        else
        {
            var builder = head switch
            {
                "artifact" => CardDefinition.Artifact("Fixture Artifact", ""),
                "Bobblehead" => CardDefinition.Artifact("Fixture Bobblehead", "").WithSubtype(CardSubtype.Bobblehead),
                "Equipment" => CardDefinition.Artifact("Fixture Blade", "").WithSubtype(CardSubtype.Equipment),
                "Gate" or "Locus" => CardDefinition.Land($"Fixture {head}").WithSubtype(Enum.Parse<CardSubtype>(head)),
                "Shrine" => CardDefinition.Enchantment("Fixture Shrine", "").WithSubtype(CardSubtype.Shrine),
                _ => CardDefinition.Creature($"Fixture {head}", "", 1, 1).WithSubtype(Enum.Parse<CardSubtype>(head)),
            };
            game.Place(seat, (Card)DefinitionBuild.Build(builder.Build(), seat), Zone);
        }
    }

    private bool Counts(ICard card, ICard? source)
    {
        if (_noun.Groups["other"].Success && card == source) return false;
        if (_noun.Groups["nontoken"].Success && card is Permanent { IsToken: true }) return false;
        var head = Head(_noun);
        var ofTheKind = head switch
        {
            "" => true,
            "creature" => card.HasType(CardType.Creature),
            "artifact" => card.HasType(CardType.Artifact),
            "token" => card is Permanent { IsToken: true },
            Either => card.HasType(CardType.Artifact) || card.HasType(CardType.Enchantment),
            "land" => card.HasType(CardType.Land),
            "instant and sorcery" => card.HasType(CardType.Instant) || card.HasType(CardType.Sorcery),
            _ => card.HasSubtype(Enum.Parse<CardSubtype>(head)),
        };
        if (!ofTheKind) return false;
        return _noun.Groups["state"].Value switch
        {
            "tapped" => card is Permanent { IsTapped: true },
            "green" => card is Permanent permanent && permanent.GetEffectiveColors().Contains(ManaColor.Green),
            "black" => card is Permanent permanent && permanent.GetEffectiveColors().Contains(ManaColor.Black),
            "basic" => CurrentCharacteristics.HasSupertype(card, CardSupertype.Basic),
            "legendary" => CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary),
            _ => true,
        };
    }

    /// <summary>The number counted for <paramref name="you"/> as the board stands.</summary>
    internal int Count(TestGame game, Player you, ICard? source = null, IReadOnlySet<Permanent>? excluded = null)
    {
        if (_special == "the sacrificed creature's power") return ObjectAmountWitness.PaidPower(game);
        if (_special == "the sacrificed creature's mana value") return ObjectAmountWitness.PaidManaValue(game);
        if (_special == "the amount of life you gained this turn") return you.LifeGainedThisTurn;
        if (_special == YourLifeLost) return you.LifeLostThisTurn;
        if (_special == TotalLifeLost) return game.Game.PlayersAsSetUp.Sum(seat => seat.LifeLostThisTurn);
        var permanents = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().ToList();
        var ours = permanents.Where(card => card.Controller == you && excluded?.Contains(card) != true);
        if (_named is not null) return _offset + you.Zones.Graveyard.GetCards().Count(card => card.Name == _named);
        if (_special == "creature in your party")
            return new CountedBoostWords("", _special).Count(game, you, excluded: excluded);
        if (_special is "permanent you control" or "permanents you control") return ours.Count();
        if (_special == "your life total") return you.LifeTotal;
        if (_special == "attacking creatures")
            return permanents.Count(card => game.Game.Combat?.IsAttacking(card) == true && excluded?.Contains(card) != true);
        if (_special == "opponents you attacked this turn")
            return you == _attackingSeat ? 1 : 0;
        if (_special == "basic land type among lands you control")
            return new[] { CardSubtype.Plains, CardSubtype.Island, CardSubtype.Swamp, CardSubtype.Mountain, CardSubtype.Forest }
                .Count(subtype => ours.Any(land => land.HasType(CardType.Land) && land.HasSubtype(subtype)));
        if (_special == "card types among cards in your graveyard")
            return CountedBoostWords.DistinctCardTypes(you.Zones.Graveyard.GetCards());
        if (_special == "creature you control that's a Wolf or a Werewolf")
            return ours.Count(card => card.IsEffectivelyCreature() && (card.HasSubtype(CardSubtype.Wolf) || card.HasSubtype(CardSubtype.Werewolf)));
        if (_special == "tapped artifacts and/or creatures you control")
            return ours.Count(card => card.IsTapped && (card.HasType(CardType.Artifact) || card.IsEffectivelyCreature()));
        if (_special is "your devotion to white" or "your devotion to black"
            or "white mana symbol in the mana costs of permanents you control")
        {
            var symbol = _special == "your devotion to black" ? 'B' : 'W';
            return ours.Sum(card => (card.ManaCost ?? "").Split('}').Count(cost => cost.Contains(symbol)));
        }
        if (_special == Speed) return you.Speed;
        if (_special == GreatestManaValue)
            return ours.Where(p => p.IsEffectivelyCreature()).Select(p => p.GetEffectiveManaValue()).DefaultIfEmpty(0).Max();
        if (_special == GreenDevotion)
            return ours.Sum(p => p.CopiableManaCost.Green);
        if (_special == GreatestToughness)
            return ours.Where(p => p.IsEffectivelyCreature() && !ReferenceEquals(p, source))
                .Select(p => p.GetEffectiveToughness()).DefaultIfEmpty(0).Max();
        if (Group is { } group) return group.Count(game, you, source as Permanent, excluded: excluded);
        if (ReadsSourceBody || ReadsEntrant || TargetsCreature)
        {
            var body = source as Permanent ?? throw new InvalidOperationException("The count needs a creature.");
            return Body(body.GetEffectivePower(), body.GetEffectiveToughness());
        }
        if (_special == "opponents you have") return game.Players.Count(seat => seat.IsInGame && game.Game.AreOpponents(you.Id, seat.Id));
        if (_special == "creature that died this turn") return game.Services.TurnState.CreaturesDiedThisTurn;
        if (_special == "greatest power among creatures you control")
            return permanents.Where(card => card.Controller == you && card.IsEffectivelyCreature()
                && excluded?.Contains(card) != true).Select(card => card.GetEffectivePower()).DefaultIfEmpty(0).Max();
        var counted = game.Players.Where(seat => Where == "your opponents control"
            ? game.Game.AreOpponents(you.Id, seat.Id) : EverySeat || seat == you).SelectMany(seat => Zone switch
        {
            ZoneType.Graveyard => seat.Zones.Graveyard.GetCards().Where(card => card is not Permanent { IsToken: true }),
            ZoneType.Hand => seat.Zones.Hand.GetCards(),
            _ => permanents.Where(p => p.Controller == seat && excluded?.Contains(p) != true).Cast<ICard>(),
        }).Where(card => Counts(card, source));
        return (DistinctNames ? counted.Select(card => card.Name).Distinct(StringComparer.Ordinal).Count() : counted.Count())
            + (_plus?.Count(game, you, source, excluded) ?? 0);
    }

    internal int LifeChange(TestGame game, Player you, Player seat, Player? target, (int Drawn, int YourLife, int OpponentsLife) change)
    {
        if (TargetsPlayer) return seat == target ? change.OpponentsLife : 0;
        if (seat == you) return change.YourLife;
        return LosesEachPlayer || game.Game.AreOpponents(you.Id, seat.Id) ? change.OpponentsLife : 0;
    }

    /// <summary>What one resolution does with <paramref name="count"/> counted: the cards "you" draw, the life "you" gain
    /// or lose, and the life another named player gains or loses.</summary>
    internal (int Drawn, int YourLife, int OpponentsLife) Does(int count)
    {
        var each = _verb.Split(' ').Select(word => int.TryParse(word, out var n) ? n : 0).FirstOrDefault(n => n > 0);
        var amount = Math.Max(1, each) * count;
        return _verb.StartsWith("draw", StringComparison.Ordinal) ? (amount, 0, 0)
            : _verb.StartsWith("you gain", StringComparison.Ordinal) ? (0, amount, 0)
            : _verb.StartsWith("you lose", StringComparison.Ordinal) ? (0, -amount, 0)
            : _verb.StartsWith("target player gains ", StringComparison.Ordinal) ? (0, 0, amount)
            : LosesEachPlayer ? (0, -amount, -amount) : (0, 0, -amount);
    }
}
