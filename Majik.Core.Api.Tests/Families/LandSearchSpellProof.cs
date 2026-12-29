using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The game of one reading of <see cref="LandSearchSpellFamily"/>: nothing is searched as the spell is cast; as it
/// resolves its controller searches their own library, the found land goes where the words say, and the library is
/// shuffled once (CR 608.2c, 109.5, 701.23, 701.24a). Every expectation comes from the reading's own words, never from
/// the engine's filter. A search for several takes a card offered each time. The fixture is a sorcery whose spell is the family's own definition form
/// (<see cref="LandSearchSpellFamily.DefineSpell"/>); the named-card games in <see cref="LandSearchSpellProofTests"/>
/// supply the record claims.
/// </summary>
public sealed class LandSearchSpellProof : WholeLineProof<LandSearchSpellFamily>
{
    private const string Fixture = "Search Spell Fixture";

    public override string PartitionOf(LineReading node) => LandSearchSpellFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Sorcery", Layout = "normal", ManaCost = "{0}", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Fixture] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var original = (LineReading)scene.Facts[Fixture]!;
        var (game, you) = (scene.Game, scene.You);
        var builder = CardDefinition.Sorcery(Fixture, "{0}");
        if (!omitLine) builder.Spell(static _ => { }, Family.DefineSpell(node)!.Effect);
        var definition = builder.Build();
        Stock(game, you);
        var spell = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        game.SetTurn(you);
        await Resolve(game, you, original, async () =>
        {
            (await game.CastAsync(you, spell)).Should().BeTrue("the fixture sorcery is cast");
        });
        // The installed spell is the one the printed line defines: "it" against "that card" changes nothing a game shows.
        definition.Faces[0].Spell.Should().Be(Family.DefineSpell(original));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        after[0].Graveyard.Should().Contain(Fixture, "the spell is put into its owner's graveyard as it finishes (CR 608.2n)");
        ScenarioKit.Unchanged(before, after, [.. Enumerable.Range(1, after.Seats.Count - 1)]);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        var (partition, quality, word) = (parts[0], parts[1], string.Join(';', parts[2..]));
        LineReading With(string to, string finds, string called) => node with { Parameters = $"{to};{finds};{called}" };

        if (partition == LandSearchSpellFamily.Top)
        {
            yield return With(partition, quality == "creature" ? "artifact" : "creature", word);
            yield return With(partition, quality,
                $"{parts[2]};{(parts[3].StartsWith("private ", StringComparison.Ordinal) ? "that card" : "private that card")}");
            yield break;
        }

        foreach (var other in new[] { LandSearchSpellFamily.Battlefield, LandSearchSpellFamily.Tapped, LandSearchSpellFamily.Hand })
            if (other != partition)
                yield return With(other, quality, word);
        yield return With(partition,
            quality.StartsWith("basic ", StringComparison.Ordinal) ? quality["basic ".Length..] : $"basic {quality}", word);
        yield return With(partition, quality == "land" ? "Forest" : "land", word);
        if (quality.Contains('|')) yield return With(partition, quality[..quality.LastIndexOf('|')], word);
        foreach (var words in LandSearchActivationProof.OtherWords(parts, 2))
            yield return With(partition, quality, words);
    }

    /// <summary>Puts one card of every kind a search can find or must pass over into the player's library.</summary>
    internal static void Stock(TestGame game, Player player)
    {
        foreach (var name in LandSearchActivationProof.Lands) game.Place(player, name, ZoneType.Library);
        foreach (var name in new[] { "Opt", "Wrath of God", "Grizzly Bears", "Pacifism", "Ornithopter", "Jace Beleren" })
            game.Place(player, name, ZoneType.Library);
    }

    /// <summary>Casts by <paramref name="cast"/> and resolves, and judges the search by <paramref name="reading"/>: the
    /// searcher is <paramref name="you"/>, who takes the first card offered; no other library is touched.</summary>
    internal static async Task Resolve(TestGame game, Player you, LineReading reading, Func<Task> cast)
    {
        var library = you.Zones.Library.GetCards().Select(c => c.Name).ToList();
        var others = game.Players.Where(p => p != you)
            .Select(p => (Player: p, Library: p.Zones.Library.GetCards().ToArray())).ToArray();
        var shuffled = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var tops = new List<ICard>();
        var parts = reading.Parameters.Split(';');
        if (parts[0] == LandSearchSpellFamily.Top)
            game.Services.EventBus.Subscribe<LibraryShuffledEvent>(e =>
            {
                if (e.Player == you && e.Player.Zones.Library.CardsView is [var first, ..]) tops.Add(first);
            });
        var seen = game.Script(you).LibraryPicksSeen.Count;
        var picked = new List<ICard>();
        LandSearchActivationProof.TakeTheFirst(game, you, Count(reading), picked);

        await cast();

        game.Services.Stack.GetAll().Should().ContainSingle();
        game.Script(you).LibraryPicksSeen.Should().HaveCount(seen, "a spell searches as it resolves, not as it is cast");
        shuffled.Should().BeEmpty();
        await game.ResolveAsync();

        Judge(reading, you, library, [.. game.Script(you).LibraryPicksSeen.Skip(seen).Select(p => p.Candidates)], picked);
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(you);
        var shows = parts[0] is LandSearchSpellFamily.Hand or LandSearchSpellFamily.Split
            || parts[0] == LandSearchSpellFamily.Top && !parts[3].StartsWith("private ", StringComparison.Ordinal);
        revealed.Select(r => r.Card).Should().Equal(shows ? picked : []);
        revealed.Should().OnlyContain(r => r.Player == you && r.From == ZoneType.Library && r.Viewers == null);
        if (parts[0] == LandSearchSpellFamily.Top) tops.Should().Equal(picked);
        foreach (var other in others) other.Player.Zones.Library.GetCards().Should().Equal(other.Library);
    }

    /// <summary>How many cards the reading's words look for.</summary>
    internal static int Count(LineReading reading) =>
        LandSearchActivationProof.HowMany(reading.Parameters.Split(';'), 2).Count;

    /// <summary>What one search did: the candidates each question offered and where the cards taken went.</summary>
    internal static void Judge(LineReading reading, Player you, IReadOnlyList<string> library,
        IReadOnlyList<IReadOnlyList<ICard>> asked, IReadOnlyList<ICard> picked)
    {
        var parts = reading.Parameters.Split(';');
        var (partition, quality) = (parts[0], parts[1]);
        if (partition == LandSearchSpellFamily.Top)
        {
            var types = quality.Split(" or ", StringSplitOptions.None);
            var permitted = quality == "card" ? library : library.Where(name =>
                types.Intersect(EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine.Split(' '),
                    StringComparer.OrdinalIgnoreCase).Any()).ToArray();
            asked.Should().ContainSingle().Which.Select(card => card.Name).Should().Equal(permitted);
            you.Zones.Library.GetCards().First().Should().BeSameAs(picked.Should().ContainSingle().Which);
            you.Zones.Library.GetCards().Select(card => card.Name).Should().BeEquivalentTo(library);
            return;
        }

        var (count, shared) = LandSearchActivationProof.HowMany(parts, 2);
        LandSearchActivationProof.Offered(quality, count, shared, library, asked, picked);
        you.Zones.Library.GetCards().Should().HaveCount(library.Count - picked.Count);
        for (var i = 0; i < picked.Count; i++)
        {
            var card = picked[i];
            if (partition == LandSearchSpellFamily.Hand || partition == LandSearchSpellFamily.Split && i == 1)
            {
                card.Zone.Should().Be(ZoneType.Hand);
                you.Zones.Hand.GetCards().Should().Contain(card);
                continue;
            }

            var found = card.Should().BeAssignableTo<Permanent>().Which;
            found.Zone.Should().Be(ZoneType.Battlefield);
            found.Controller.Should().BeSameAs(you);
            found.IsTapped.Should().Be(partition is LandSearchSpellFamily.Tapped or LandSearchSpellFamily.Split);
        }
    }
}
