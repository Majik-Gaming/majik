using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell of "sacrifices ... of their choice": each player the words name has one more of the kind than is
/// asked, and a token of it where the words spare tokens; nobody else loses anything (CR 101.4, 701.21a).</summary>
internal sealed class PlayerSacrificesSpellGame : BoardSpellGame
{
    internal const string Partition = "player-sacrifices";

    internal override string Row => Partition;
    internal override string Words => PlayerSacrificesInAGameTests.Words[..^1].ToLowerInvariant();

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("each opponent", "each player", StringComparison.Ordinal),
        Words.Replace("nontoken ", "", StringComparison.Ordinal),
        Words.Replace("a nontoken creature", "two nontoken creatures", StringComparison.Ordinal),
        Words.Replace("of their choice", "if able", StringComparison.Ordinal),
    ];

    internal override bool SharesItsBoardWithMutants => true;

    internal override bool TargetsAnOpponent(string words) => words.StartsWith("target opponent ", StringComparison.Ordinal);

    private static EffectDef.PlayerSacrifices Reading(string words) =>
        (EffectDef.PlayerSacrifices)new PlayerSacrificesRow().Read(new Phrase(words), Grammar.Engine.Start(null))!;

    private static readonly string[] Cards =
        ["Grizzly Bears", "Darksteel Myr", "Mind Stone", "Glorious Anthem", "Forest", "Jace Beleren", "Storm Crow", "Watchwolf"];

    // Planeswalkers are legendary (CR 704.5j), so each one a seat holds has its own name.
    private static readonly string[] Walkers =
        ["Jace Beleren", "Liliana Vess", "Chandra Nalaar", "Garruk Wildspeaker", "Ajani Goldmane"];

    /// <summary>A card that is of <paramref name="kind"/> once it is on the battlefield: of the kinds an "or" names the
    /// last, so that a reading of fewer kinds finds nothing to take.</summary>
    internal static string PermanentThat(TestGame game, ObjectFilter kind)
    {
        var noun = SacrificeNounWords.Print(kind, plural: false)!;
        // No card is an attacking one until it attacks.
        if (noun.StartsWith("attacking", StringComparison.Ordinal)) return "Grizzly Bears";
        if (noun == "permanent") return "Forest";
        bool Ends(string word) => noun.EndsWith(word, StringComparison.Ordinal);
        if (noun.Contains(" or ", StringComparison.Ordinal))
            return Ends("artifact") ? "Mind Stone" : Ends("enchantment") ? "Glorious Anthem"
                : Ends("land") ? "Forest" : Ends("planeswalker") ? "Jace Beleren" : "Grizzly Bears";
        var probe = new EffectDef.PlayerSacrifices(new Drawers.Each(DamagedPlayers.Each), kind);
        // A token of the card, as a filter that spares tokens must still name the card.
        return Cards.First(name => probe.Matches(Held(game, name))
            || probe.Matches((Permanent)Token(game, game.Alice, name, ZoneType.Exile)));

        static Permanent Held(TestGame game, string name) => (Permanent)game.Place(game.Alice, name, ZoneType.Exile);
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var effect = Reading(words);
        var count = effect.Count is QuantityDef.Fixed fixedCount ? fixedCount.Value
            : effect.Count == QuantityDef.AnnouncedX ? FixtureX : 1;
        (string Name, int Count)[] kinds = effect.Also is { } also
            ? [(PermanentThat(game, effect.What), count), (PermanentThat(game, also), 1)]
            : [(PermanentThat(game, effect.What), count)];
        var spares = !effect.Matches((Permanent)Token(game, foe, kinds[0].Name, ZoneType.Exile));
        // How often each seat is asked: once for each resolving spell that names it.
        var asked = game.Players.ToDictionary(seat => seat, seat => casters.Count(caster => Names(effect.Who, caster, seat, foe)));
        var placed = game.Players.ToDictionary(seat => seat, seat => kinds.Select(kind =>
            Enumerable.Range(0, kind.Count * casters.Count + 1)
                // A planeswalker gets its loyalty as it enters (CR 306.5b).
                .Select(i => kind.Name == Walkers[0] ? (Card)game.Enter(seat, Walkers[i]) : game.Place(seat, kind.Name))
                .ToList()).ToList());
        // CR 508.1: the words of an attacking creature are said during a combat of the named player's.
        if (SacrificeNounWords.Print(effect.What, plural: false)!.Contains("attacking", StringComparison.Ordinal))
            LiveAttack.Declare(foe, game.Players.First(seat => seat != foe), [.. placed[foe][0].Cast<Permanent>()]);
        var takesToken = effect.Also is null && count == 1
            && SacrificeNounWords.Print(effect.What, plural: false) == "creature";
        var tokens = spares || takesToken
            ? game.Players.ToDictionary(seat => seat, seat => Token(game, seat, kinds[0].Name, ZoneType.Battlefield)) : null;
        bool SpendsToken(Player seat) => takesToken && asked[seat] > 0;
        var decoys = game.Players.ToDictionary(seat => seat, seat =>
            new[] { "Forest", "Mind Stone", "Storm Crow", "Grizzly Bears", "Watchwolf" }
                .Where(name => game.Place(seat, name, ZoneType.Exile) is Permanent probe
                    && !effect.Matches(probe) && !effect.MatchesAlso(probe))
                .Select(name => game.Place(seat, name)).ToArray());
        foreach (var seat in game.Players)
            for (var i = 0; i < asked[seat]; i++)
                foreach (var kind in kinds)
                    game.Script(seat).QueueChoice(options =>
                        [.. options.OrderByDescending(option => option is Card card && decoys[seat].Contains(card))
                            .ThenByDescending(option => option is Permanent { IsToken: true }).Take(kind.Count)]);

        string Seen() => string.Join(", ", game.Players.Select(seat =>
            string.Join("+", placed[seat].Select(cards => cards.Count(card => card.Zone == ZoneType.Battlefield)))
            + (tokens is null ? "" : $"/{tokens[seat].Zone == ZoneType.Battlefield}")
            + $"/{decoys[seat].Count(card => card.Zone == ZoneType.Battlefield)}"));
        var expected = string.Join(", ", game.Players.Select(seat =>
            string.Join("+", placed[seat].Select((cards, i) => cards.Count - kinds[i].Count * asked[seat] + (SpendsToken(seat) ? 1 : 0)))
            + (tokens is null ? "" : $"/{!SpendsToken(seat)}")
            + $"/{decoys[seat].Length}"));
        var targeted = effect.Who is Drawers.Target;
        return new Board(Seen, expected)
        {
            Chosen = targeted ? [foe] : [],
            Slots = targeted
                ? [new TargetSlot([foe], null)]
                : [],
        };
    }

    private static bool Names(Drawers who, Player caster, Player seat, Player foe) => who switch
    {
        Drawers.Target => seat == foe,
        Drawers.Each { Group: DamagedPlayers.Each } => true,
        _ => seat != caster,
    };

    private static Card Token(TestGame game, Player owner, string name, ZoneType zone)
    {
        var model = (Permanent)game.Place(owner, name, ZoneType.Exile);
        using (game.Game.EnterScope())
        {
            var token = TokenFactory.CreateCopies(model, owner, 1, game.Services.Zones).Single();
            if (zone != ZoneType.Battlefield) game.Services.Zones.MoveCardTo(token, zone);
            return token;
        }
    }
}

public sealed class PlayerSacrificesRowProofTests
{
    private const string Family = InstructionSpellFamily.FamilyName;

    [Fact, ProvesFamily("line." + Family, Scenario.Baseline, Partition = PlayerSacrificesSpellGame.Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(Family, $"{PlayerSacrificesSpellGame.Partition};{new PlayerSacrificesSpellGame().Words}"));

    [Theory]
    [InlineData("each opponent sacrifices a nontoken creature of their choice")]
    [InlineData("each player sacrifices two lands of their choice")]
    [InlineData("each other player sacrifices an artifact or enchantment of their choice")]
    [InlineData("each opponent sacrifices an artifact creature and a nonartifact creature of their choice")]
    [InlineData("each opponent sacrifices a creature of their choice with flying")]
    [InlineData("each opponent sacrifices a creature with flying of their choice")]
    [InlineData("each player sacrifices X creatures of their choice")]
    [InlineData("each player sacrifices a non-Vampire creature of their choice")]
    [InlineData("each player sacrifices an attacking or blocking creature of their choice")]
    [InlineData("target player sacrifices a monocolored creature of their choice")]
    [InlineData("target opponent sacrifices an artifact, creature, or land of their choice")]
    [InlineData("that player sacrifices that many permanents of their choice")]
    public void TheRowPrintsWhatItReads(string words)
    {
        var row = new PlayerSacrificesRow();
        var session = Grammar.Engine.Start(null);
        var effect = row.Read(new Phrase(words) { EventAmount = TriggerAmountKind.DamageReceived }, session);
        Assert.NotNull(effect);
        Assert.Equal(words, row.Render(effect!, session));
    }
}
