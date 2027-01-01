using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"return target ... card from your graveyard" to a hand, the battlefield or either end of a library (CR 400.7,
/// 603.3d, 608.2b). Artifact cards, so that what comes back is no new event of a head. Each choice is checked to offer
/// exactly the cards of your graveyard the words name.</summary>
internal sealed class ReturnFromGraveyardInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers, times the two of "up to two".
    private const int Spares = 8;
    internal const string ReturnIt = "return it to its owner's hand";

    private readonly PerGame<Scene> _scenes = new();
    private readonly PerGame<NamedGraveyardReturnObserver> _named = new();

    private sealed record Scene(Card[] Named, Card[] Others, List<Card> Chosen);

    internal override string Id => "return-from-graveyard";

    internal override IReadOnlyList<string> Words =>
    [
        "return target artifact card from your graveyard to your hand",
        "return target card named Fixture Trinket from your graveyard to your hand",
        "return all cards named Fixture Trinket from your graveyard to the battlefield",
        "each player returns all cards named Fixture Trinket from their graveyard to the battlefield",
        "return another target artifact card from your graveyard to your hand",
        "return up to one target artifact card from your graveyard to your hand",
        "return up to two target artifact cards from your graveyard to your hand",
        "you may return target artifact card from your graveyard to your hand",
        "return target artifact card from your graveyard to the battlefield",
        "return target artifact card from your graveyard to the battlefield tapped",
        "you may return target artifact card with mana value 3 or less from your graveyard to the battlefield",
        "put target artifact card from your graveyard on top of your library",
        "you may put target artifact card from your graveyard on the bottom of your library",
        "you may put up to one target artifact card from your graveyard on top of your library",
        ReturnIt,
    ];

    // CR 400.7e: the source's death or a singular watched death can name the new graveyard object.
    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words != ReturnIt || at is SelfDeathEventGame ? base.HeadsFor(at, words)
            : at is WatchedDepartureEventGame ? at.Heads.Where(head => head.EndsWith("dies", StringComparison.Ordinal)) : [];

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (at is not WatchedDepartureEventGame departure || words != ReturnIt) return Watch(game, you, source, words);
        var stays = source.Zone;
        var subjects = departure.ObserveSubjects(game);
        return times =>
        {
            Assert.Equal(times, subjects.Count);
            Assert.All(subjects, card => Assert.Contains(card, card.Owner!.Zones.Hand.GetCards()));
            Assert.Equal(stays, source.Zone);
        };
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == ReturnIt) return;
        if (NamedGraveyardReturnObserver.Reads(words))
        {
            _named[game] = new(game, you, words);
            return;
        }
        var ceiling = Regex.Match(words, @" with mana value (?:(?<number>[0-9]+) or less|less than or equal to (?:~|this creature)'s power) ");
        var bounded = ceiling.Success;
        var maximum = ceiling.Groups["number"].Success
            ? int.Parse(ceiling.Groups["number"].ValueSpan, CultureInfo.InvariantCulture)
            : bounded ? source.GetEffectivePower() : 3;
        var noun = words.Split("target ", 2, StringSplitOptions.None)[1].Split(" card", 2, StringSplitOptions.None)[0];
        var cheap = Enumerable.Range(0, Spares).Select(i =>
            Candidate(you, bounded && i == Spares - 1 ? Mana(maximum) : "", noun)).ToArray();
        var dear = Candidate(you, Mana(maximum + 1), noun);
        var foe = game.Players.First(seat => seat != you);
        Card[] others = [Candidate(foe, "", noun), Candidate(you, "", noun == "creature" ? "artifact" : "creature"),
            .. noun is "Hero creature" or "Spacecraft" or "land" ? [Candidate(you, "", "artifact")] : Array.Empty<Card>(),
            .. bounded ? [dear] : Array.Empty<Card>()];
        var scene = new Scene(bounded ? cheap : [.. cheap, dear], others, []);
        _scenes[game] = scene;

        static string Mana(int value) => "{" + value.ToString(CultureInfo.InvariantCulture) + "}";

        Card Candidate(Player owner, string cost, string kind) => (Card)game.Place(owner,
            DefinitionBuild.Build((kind switch
            {
                "creature" => CardDefinition.Creature("Fixture Creature Card", cost, 1, 4),
                "Hero creature" => CardDefinition.Creature("Fixture Hero Card", cost, 1, 4).WithSubtype(CardSubtype.Hero),
                "Spacecraft" => CardDefinition.Artifact("Fixture Spacecraft", cost).WithSubtype(CardSubtype.Spacecraft),
                "land" => CardDefinition.Land("Fixture Land Card"),
                _ => CardDefinition.Artifact("Fixture Trinket", cost),
            }).Build(), owner), ZoneType.Graveyard);

        var picks = words.Contains(" up to two ", StringComparison.Ordinal) ? 2 : 1;
        game.Script(you).OtherTargets = request =>
        {
            var expected = scene.Named.Where(card => card.Zone == ZoneType.Graveyard && !scene.Chosen.Contains(card));
            // A second trigger on the stack may still aim at what the first chose.
            var offered = request.LegalCandidates.Cast<Card>().Where(card => !scene.Chosen.Contains(card));
            Assert.Equal(expected.ToHashSet(), offered.ToHashSet());
            var chosen = expected.Take(picks).ToArray();
            scene.Chosen.AddRange(chosen);
            return [.. chosen];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words == ReturnIt) return _ => Assert.Contains(source, source.Owner!.Zones.Hand.GetCards());
        if (NamedGraveyardReturnObserver.Reads(words)) return _named[game].Check;
        var scene = _scenes[game];
        var stays = source.Zone;
        // CR 614.1c: the replacement board also makes opposing creatures enter tapped.
        var thalia = game.Players.Where(player => ContextOpponents.AreOpposed(you, player))
            .SelectMany(player => player.Zones.Battlefield.GetCards())
            .Any(permanent => permanent.Name == "Thalia, Heretic Cathar");
        var per = words.Contains(" up to two ", StringComparison.Ordinal) ? 2 : 1;
        return times =>
        {
            var moved = scene.Chosen.Take(times * per).ToArray();
            Assert.Equal(times * per, moved.Length);
            if (words.Contains("to your hand", StringComparison.Ordinal))
                Assert.All(moved, card => Assert.Contains(card, you.Zones.Hand.GetCards()));
            else if (words.Contains("on the bottom of your library", StringComparison.Ordinal))
                Assert.Equal(moved.ToHashSet(), you.Zones.Library.GetCards().Cast<Card>().TakeLast(moved.Length).ToHashSet());
            else if (words.Contains("on top of your library", StringComparison.Ordinal))
                Assert.Equal(moved.ToHashSet(), you.Zones.Library.GetCards().Cast<Card>().Take(moved.Length).ToHashSet());
            else
                Assert.All(moved, card =>
                {
                    var permanent = Assert.IsAssignableFrom<Permanent>(card);
                    Assert.Equal(ZoneType.Battlefield, permanent.Zone);
                    Assert.Same(you, permanent.Controller);
                    var tapped = words.EndsWith("tapped", StringComparison.Ordinal)
                        || thalia && permanent.IsEffectivelyCreature();
                    Assert.Equal(tapped, permanent.IsTapped);
                });
            Assert.All(scene.Named.Except(moved).Concat(scene.Others), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
            Assert.Equal(stays, source.Zone);
        };
    }

}
