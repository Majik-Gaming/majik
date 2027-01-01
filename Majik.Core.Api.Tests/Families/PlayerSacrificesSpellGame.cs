using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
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

    /// <summary>A card of the kind, one that matches <paramref name="effect"/> once it is on the battlefield.</summary>
    internal static string PermanentThat(EffectDef.PlayerSacrifices effect)
    {
        var noun = SacrificeNounWords.Print(effect.What, plural: false)!;
        bool Names(string word) => noun.Contains(word, StringComparison.Ordinal);
        return Names("flying") ? "Storm Crow" : Names("artifact") ? "Mind Stone" : Names("enchantment") ? "Glorious Anthem"
            : Names("land") ? "Forest" : Names("planeswalker") ? "Jace Beleren" : "Grizzly Bears";
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var effect = Reading(words);
        var name = PermanentThat(effect);
        var spares = !effect.Matches((Permanent)Token(game, foe, name, ZoneType.Exile));
        var count = effect.Count is QuantityDef.Fixed fixedCount ? fixedCount.Value : 1;
        // How often each seat is asked: once for each resolving spell that names it.
        var asked = game.Players.ToDictionary(seat => seat, seat => casters.Count(caster => Names(effect.Who, caster, seat, foe)));
        var placed = game.Players.ToDictionary(seat => seat, seat => Enumerable.Range(0, count * casters.Count + 1)
            // A planeswalker gets its loyalty as it enters (CR 306.5b).
            .Select(_ => name == "Jace Beleren" ? (Card)game.Enter(seat, name) : game.Place(seat, name)).ToList());
        var tokens = spares ? game.Players.ToDictionary(seat => seat, seat => Token(game, seat, name, ZoneType.Battlefield)) : null;
        foreach (var seat in game.Players)
            for (var i = 0; i < asked[seat] * count; i++)
                game.Script(seat).QueueChoice(options =>
                    [.. options.OrderByDescending(option => option is Permanent { IsToken: true }).Take(1)]);

        string Seen() => string.Join(", ", game.Players.Select(seat =>
            $"{placed[seat].Count(card => card.Zone == ZoneType.Battlefield)}"
            + (tokens is null ? "" : $"/{tokens[seat].Zone}")));
        var expected = string.Join(", ", game.Players.Select(seat =>
            $"{placed[seat].Count - count * asked[seat]}" + (tokens is null ? "" : $"/{ZoneType.Battlefield}")));
        return new Board(Seen, expected) { Chosen = effect.Who is Drawers.Target ? [foe] : [] };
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
