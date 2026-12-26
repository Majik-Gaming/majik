using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The legal pairs predicted from each printed group. Each sample starts as a bear so intrinsic evasion
/// and other combat abilities cannot explain a refused pair (CR 509.1b, 613.11).</summary>
internal sealed record StaticCombatPairCase(string Subject, string Other, bool BlockerSide, bool Except)
{
    public static StaticCombatPairCase? Of(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        return parts is [var subject, var clause] ? clause switch
        {
            _ when clause.StartsWith("be blocked except by ", StringComparison.Ordinal) =>
                new(subject, clause["be blocked except by ".Length..], false, true),
            _ when clause.StartsWith("be blocked by ", StringComparison.Ordinal) =>
                new(subject, clause["be blocked by ".Length..], false, false),
            _ when clause.StartsWith("block ", StringComparison.Ordinal) =>
                new(subject, clause["block ".Length..], true, false),
            _ => null,
        } : null;
    }

    public static StaticCombatPairCase? On(CardEntity card, PrintedLine line) =>
        new StaticCombatRestrictionFamily().Read(card, line) is { } reading ? Of(reading) : null;

    internal static bool ReadsAura(CardEntity card) => EmbeddedCardRepository.HasFactory(card.Name)
        && PrintedLines.Of(card).Any(line => On(card, line) is { Subject: "Enchanted creature" });

    internal static async Task CastAura(CardEntity card)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var foe = game.Players[^1];
        var host = (Permanent)game.Place(foe, "Grizzly Bears");
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, card.Name, card.ManaCost!, host);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        Assert.Same(host, aura.AttachedTo);
        Assert.Same(game.Alice, aura.Controller);
    }

    private bool Attached => Subject is "Enchanted creature" or "Equipped creature";

    private sealed record Sample(CardSubtype? Subtype = null, string? Keyword = null, int Power = 2,
        ManaColor? Color = null, bool Artifact = false, bool Legendary = false, bool Matches = true)
    {
        public Permanent Put(TestGame game, Player player)
        {
            var creature = (Permanent)game.Place(player, "Grizzly Bears");
            var effects = game.Services.Effects;
            if (Subtype is { } subtype) effects.Register(TypeEffects.AddSubtype(creature, subtype));
            if (Keyword is { } keyword) effects.Register(AbilityEffects.Grant(creature, keyword));
            if (Power != 2) effects.Register(PtEffects.PumpUntilEndOfTurn(creature, Power - 2, 0));
            if (Color is { } color) effects.Register(ColorEffects.BecomesColors(creature, [color]));
            if (Artifact) effects.Register(TypeEffects.AddType(creature, CardType.Artifact));
            if (Legendary) effects.Register(TypeEffects.AddSupertype(creature, CardSupertype.Legendary));
            return creature;
        }
    }

    private static Sample[] Samples(string words) => words switch
    {
        "Enchanted creature" or "Equipped creature" => [new(), new(Matches: false)],
        "Creatures" or "Creatures you control" or "creatures you control" or "creatures" => [new()],
        "Juggernauts you control" => Subtypes(CardSubtype.Juggernaut),
        "Walls" => Subtypes(CardSubtype.Wall),
        "Spirits" => Subtypes(CardSubtype.Spirit),
        "Vampires or Zombies" => Subtypes(CardSubtype.Vampire, CardSubtype.Zombie),
        "Slivers" => Subtypes(CardSubtype.Sliver),
        "Cowards" => Subtypes(CardSubtype.Coward),
        "Warriors" => Subtypes(CardSubtype.Warrior),
        "Krakens, Leviathans, Octopuses, and Serpents" or "Krakens, Leviathans, Octopuses, and Serpents you control" =>
            Subtypes(CardSubtype.Kraken, CardSubtype.Leviathan, CardSubtype.Octopus, CardSubtype.Serpent),
        "Creatures with flying" or "creatures with flying" => [new(Keyword: "Flying"), new(Keyword: "Reach", Matches: false), new(Matches: false)],
        "creatures with flying or reach" => [new(Keyword: "Flying"), new(Keyword: "Reach"), new(Matches: false)],
        "creatures with power 3 or greater" => [new(Power: 3), new(Power: 4), new(Power: 2, Matches: false)],
        "creatures with power 4 or greater" => [new(Power: 4), new(Power: 5), new(Power: 3, Matches: false)],
        "Creatures you control with power 2 or less" or "creatures with power 2 or less" =>
            [new(Power: 1), new(Power: 2), new(Power: 3, Matches: false)],
        "Creatures with power less than this creature's power" => [new(Power: 1), new(Power: 2, Matches: false), new(Power: 3, Matches: false)],
        "artifact creatures" => [new(Artifact: true), new(Matches: false)],
        "artifact creatures and/or white creatures" => [new(Artifact: true), new(Color: ManaColor.White), new(Matches: false)],
        "white creatures" => Color(ManaColor.White),
        "Blue creatures" or "blue creatures" => Color(ManaColor.Blue),
        "black creatures" => Color(ManaColor.Black),
        "red creatures" => Color(ManaColor.Red),
        "green creatures" => Color(ManaColor.Green),
        "legendary creatures" => [new(Legendary: true), new(Subtype: CardSubtype.Human, Matches: false)],
        _ => throw new InvalidOperationException($"No pair game for {words}."),
    };

    private static Sample[] Color(ManaColor color) => [new(Color: color), new(Color: color == ManaColor.Green ? ManaColor.Blue : ManaColor.Green, Matches: false)];

    private static Sample[] Subtypes(params CardSubtype[] types) => [.. types.Select(t => new Sample(t)), new(Matches: false)];

    public (Permanent Attacker, Permanent? LegalBlocker) Check(TestGame game, Permanent source, Player attacker, Player defender,
        Scene? scene = null)
    {
        var affectedPlayer = BlockerSide ? defender : attacker;
        var otherPlayer = BlockerSide ? attacker : defender;
        var subject = Samples(Subject).Select(s => (Card: s.Put(game, affectedPlayer), s.Matches)).ToArray();
        var other = Samples(Other).Select(s => (Card: s.Put(game, otherPlayer), s.Matches)).ToArray();
        if (Attached) source.AttachTo(subject[0].Card);
        if (Subject == "Creatures with power less than this creature's power")
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 2, 2, untilEndOfTurn: false));

        var subjectInControl = !Subject.Contains(" you control", StringComparison.Ordinal) || source.Controller == affectedPlayer;
        var otherInControl = !Other.Contains(" you control", StringComparison.Ordinal) || source.Controller == otherPlayer;
        var expectedPairs = new List<bool>();
        var actualPairs = new List<bool>();
        foreach (var a in subject)
        foreach (var b in other)
        {
            var (attack, block) = BlockerSide ? (b.Card, a.Card) : (a.Card, b.Card);
            var expected = !(subjectInControl && a.Matches) || Except == (otherInControl && b.Matches);
            var actual = BlockingPairInAGameTests.Allowed(game, attack, block);
            expectedPairs.Add(expected);
            actualPairs.Add(actual);
        }
        if (scene is null)
            Assert.True(expectedPairs.SequenceEqual(actualPairs),
                $"{source.Name}: {Subject}; {Other}: expected [{string.Join(", ", expectedPairs)}], observed [{string.Join(", ", actualPairs)}]");
        else
        {
            scene.Facts["PairDescription"] = $"{Subject}; {Other}";
            scene.Facts["PairExpected"] = expectedPairs;
            scene.Facts["PairObserved"] = actualPairs;
        }

        return BlockerSide
            ? (other[0].Card, subject.FirstOrDefault(s => !s.Matches).Card)
            : (subject[0].Card, other.FirstOrDefault(s => s.Matches == Except).Card);
    }

    internal static void CheckScene(Scene scene)
    {
        var expected = (List<bool>)scene.Facts["PairExpected"]!;
        var actual = (List<bool>)scene.Facts["PairObserved"]!;
        Assert.True(expected.SequenceEqual(actual),
            $"{scene.Facts["PairDescription"]}: expected [{string.Join(", ", expected)}], observed [{string.Join(", ", actual)}]");
    }

    public static async Task Play(string name, Variant variant, bool omitLine = false, bool textRoute = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var pairs = PrintedLines.Of(card).Select(line => On(card, line)).OfType<StaticCombatPairCase>().ToArray();
        var source = pairs.Any(pair => pair.Subject == "Enchanted creature")
            ? AttachedCombatRestrictionInAGameTests.PlaceAura(game, table, name,
                (Permanent)game.Place(table.You, "Grizzly Bears"), textRoute)
            : textRoute
                ? game.Place(table.You, (Permanent)new ScryfallCardFactory(EmbeddedCardRepository.Shared, effects: game.Services.Effects)
                    .Create(name, table.You))
                : table.Put(name);
        if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(source));
        foreach (var pair in pairs)
        {
            // "You" on an Aura's block restriction is its controller, even on somebody else's creature (CR 109.5).
            var (attacker, blocker) = pair.Check(game, source, table.You, table.Foe);
            if (!pair.Attached) pair.Check(game, source, table.Foe, table.You);
            var life = table.Foe.LifeTotal;
            var damage = attacker.GetEffectivePower();
            attacker.ClearSummoningSickness();
            game.Script(table.You).QueueAttackers(new CombatPlan([new(attacker, table.Foe)]));
            if (blocker is not null) game.Script(table.Foe).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
            await game.RunTurnAsync(table.You);
            Assert.Equal(blocker is null ? life - damage : life, table.Foe.LifeTotal);
        }
    }
}
