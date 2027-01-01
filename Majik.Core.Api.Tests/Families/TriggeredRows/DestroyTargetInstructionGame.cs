using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"destroy target ..." (CR 701.8, 603.3d, 608.2b). The permanents to choose are of the side no head watches, so
/// that one destroyed is no new event of a head; an artifact is no creature, so words about a controller use artifacts.</summary>
internal sealed class DestroyTargetInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;
    internal const string DamagedPlayersArtifact = "you may destroy target artifact that player controls";

    private readonly PerGame<Permanent[]> _victims = new();

    internal override string Id => "destroy-target";

    internal override IReadOnlyList<string> Words =>
    [
        "destroy target creature", "destroy target artifact", "destroy up to one target artifact",
        "destroy another target artifact", "destroy target artifact an opponent controls", "you may destroy target creature",
        "destroy two target creatures", "destroy up to two target creatures", "destroy target creature. It can't be regenerated",
        "destroy up to two target creatures. They can't be regenerated", "destroy one or two target artifacts",
        "destroy up to three target artifacts and/or creatures",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _victims[game] = Victims(game, you, head, words);

    /// <summary>What the words may name, each queued as the choice of one trigger.</summary>
    internal static Permanent[] Victims(TestGame game, Player you, string head, string words, params Permanent[] never)
    {
        var picks = Picks(words);
        // "an opponent controls" in the head is the only side watched beside yours; the victims take the other one.
        var namedPlayer = words.Contains(" that player controls", StringComparison.Ordinal);
        var owner = namedPlayer ? InstructionGame.Opponent(game, you)
            : words.Contains("you own", StringComparison.Ordinal) || words.EndsWith("you control", StringComparison.Ordinal)
            || words.Contains("you control.", StringComparison.Ordinal) ? you
            : words.Contains("opponent controls", StringComparison.Ordinal)
            || !(head.Contains("an opponent controls", StringComparison.Ordinal)
                || head.Contains("an opponent's graveyard", StringComparison.Ordinal))
            ? game.Players.First(seat => seat != you) : you;
        var victims = Enumerable.Range(0, Spares * picks).Select(_ => words.Contains("target white creature", StringComparison.Ordinal)
            ? (Permanent)game.Place(owner, DefinitionBuild.Build(CardDefinition.Creature("Fixture White Creature", "{W}", 1, 4).Build(), owner))
            : !words.Contains("noncreature", StringComparison.Ordinal) && words.Contains("creature", StringComparison.Ordinal)
                ? TriggerEventGame.Creature(game, owner)
            : words.Contains("target enchantment", StringComparison.Ordinal)
                ? (Permanent)game.Place(owner, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Enchantment", "").Build(), owner))
                : words.Contains("target Equipment", StringComparison.Ordinal)
                    ? (Permanent)game.Place(owner, DefinitionBuild.Build(
                        CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment).Build(), owner))
                    : Trinket(game, owner)).ToArray();
        List<Permanent> excluded = [.. never];
        if (words.Contains("noncreature", StringComparison.Ordinal)) excluded.Add(TriggerEventGame.Creature(game, owner));
        if (words.Contains("nonland", StringComparison.Ordinal)) excluded.Add((Permanent)game.Place(owner, "Forest"));
        foreach (var chosen in victims.Chunk(picks)) game.Script(you).QueueTargetChoice(request =>
        {
            Assert.All(excluded, permanent => Assert.DoesNotContain(permanent, request.LegalCandidates));
            return chosen.All(request.LegalCandidates.Contains)
                && chosen.Length >= request.MinTargets && chosen.Length <= request.MaxTargets
                    ? [.. chosen] : [.. request.LegalCandidates.Take(request.MinTargets)];
        });
        return victims;
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        // CR 701.19c: a shield saves nothing from words that forbid regeneration, and is not used up.
        var shielded = words.Contains("can't be regenerated", StringComparison.Ordinal);
        if (shielded)
            foreach (var victim in victims) victim.AddRegenerationShield();
        // The source stays where its event left it: on the battlefield, or in the graveyard after its own death.
        var stays = source.Zone;
        var optional = words.StartsWith("you may ", StringComparison.Ordinal);
        var questions = game.Script(you).YesNoAsked.Count;
        return times =>
        {
            Destroyed(victims, times * Picks(words));
            Assert.Equal(stays, source.Zone);
            if (optional && times > 0) Assert.Equal(questions + times, game.Script(you).YesNoAsked.Count);
        };
    }

    internal static void Destroyed(IReadOnlyList<Permanent> victims, int times)
    {
        Assert.All(victims.Take(times), victim => Assert.Equal(ZoneType.Graveyard, victim.Zone));
        Assert.All(victims.Skip(times), victim => Assert.Equal(ZoneType.Battlefield, victim.Zone));
    }

    internal static int Picks(string words) => words.Contains("three ", StringComparison.Ordinal) ? 3
        : words.Contains("two ", StringComparison.Ordinal) ? 2 : 1;

    internal static Permanent Trinket(TestGame game, Player owner) => (Permanent)game.Place(owner,
        (Card)DefinitionBuild.Build(CardDefinition.Artifact("Fixture Trinket", "").Build(), owner));
}
