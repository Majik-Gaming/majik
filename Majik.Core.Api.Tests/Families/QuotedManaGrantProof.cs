using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class QuotedManaGrantProof : WholeLineProof<QuotedManaGrantFamily>
{
    protected override CardEntity Host(LineReading reading) => new()
    {
        Name = "Mana Grant",
        TypeLine = reading.Parameters.StartsWith("Enchanted ", StringComparison.Ordinal) ? "Enchantment — Aura"
            : reading.Parameters.StartsWith("Equipped ", StringComparison.Ordinal) ? "Artifact — Equipment" : "Artifact",
    };

    public override void Arrange(LineReading reading, Scene scene) =>
        scene.Facts["probe"] = new ManaGrantBoard(scene.Game, scene.You, reading);

    protected override Task PlayReading(LineReading reading, Scene scene, bool omitLine)
    {
        var board = (ManaGrantBoard)scene.Facts["probe"]!;
        var definition = CardDefinition.Artifact(Host(reading).Name, "{0}");
        if (!omitLine)
            foreach (var ability in Family.Define(reading)!.Value)
                definition.WithAbility(ability);
        var source = scene.Game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        if (board.Host is { } host) source.AttachTo(host);
        return Task.CompletedTask;
    }

    public override void Check(LineReading reading, Scene scene, Snapshot before, Snapshot after) =>
        ((ManaGrantBoard)scene.Facts["probe"]!).Check();

    protected override IEnumerable<LineReading> ParameterMutations(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        yield return reading with { Parameters = $"Creatures your opponents control have;{parts[1]}" };
        yield return reading with { Parameters = $"Target creature you control has;{parts[1]}" };
        yield return reading with { Parameters = $"Equipped creature gets +2/+2 and has vigilance,;{parts[1]}" };
        yield return reading with { Parameters = $"{parts[0]};{{T}}, Pay 1 life: Add {{G}}." };
        yield return reading with { Parameters = $"{parts[0]};{parts[1]} Activate only as a sorcery." };
        yield return reading with { Parameters = $"{parts[0]};{parts[1]}\" until end of turn." };
        yield return reading with { Parameters = $"{parts[0]};{{T}}: Add two mana in any combination of colors." };
        yield return reading with { Parameters = $"{parts[0]};{{T}}: Add {{C}}{{C}}{{C}}." };
    }
}

/// <summary>The expectations use the printed subject and the independent characteristics of the probes.</summary>
internal sealed class ManaGrantBoard
{
    private readonly TestGame _game;
    private readonly Player _giverController;
    private readonly string _subject;
    private readonly ManaCost[] _outputs;
    private readonly (Permanent Bearer, ManaCost[] Before)[] _probes;

    internal ManaGrantBoard(TestGame game, Player giverController, LineReading reading)
    {
        _game = game;
        _giverController = giverController;
        var parts = reading.Parameters.Split(';');
        _subject = parts[0];
        _outputs = Outputs(parts[1]);
        var probes = game.Players.SelectMany(player => MakeProbes(player)).ToArray();
        Host = _subject.StartsWith("Enchanted land ", StringComparison.Ordinal)
            ? probes.First(probe => probe.Controller != giverController && probe.Name == "Forest")
            : _subject.StartsWith("Enchanted creature ", StringComparison.Ordinal)
                ? probes.First(probe => probe.Controller != giverController && probe.Name == "Grizzly Bears")
                : _subject.StartsWith("Equipped creature ", StringComparison.Ordinal)
                    ? probes.First(probe => probe.Controller == giverController && probe.Name == "Grizzly Bears")
                    : null;
        _probes = probes.Select(probe => (probe, Read(probe))).ToArray();
    }

    internal Permanent? Host { get; }

    private IEnumerable<Permanent> MakeProbes(Player player)
    {
        yield return (Permanent)_game.Place(player, "Forest");
        yield return (Permanent)_game.Place(player, "Grizzly Bears");
        yield return (Permanent)_game.Place(player, "Metallic Sliver");
        yield return (Permanent)_game.Place(player, "Llanowar Elves");
        yield return (Permanent)_game.Place(player, "Sakura-Tribe Elder");
        yield return (Permanent)_game.Place(player, "Nest Invader");
        var ally = (Permanent)_game.Place(player, "Forest");
        ally.AddSubtype(CardSubtype.Ally);
        yield return ally;
        var marked = (Permanent)_game.Place(player, "Hill Giant");
        CountersService.Add(marked, CounterType.PlusOnePlusOne);
        yield return marked;
        var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2), player, _game.Services.Zones);
        token.ClearSummoningSickness();
        yield return token;
        yield return TokenFactory.CreateFood(player, _game.Services.Zones);
    }

    private bool GetsMana(Permanent bearer, Player controller) => Host is not null ? bearer == Host
        : _subject.StartsWith("All ", StringComparison.Ordinal) ? CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Sliver)
        : bearer.Controller == controller && _subject switch
        {
            "Other permanents you control have" => true,
            "Lands you control have" => CurrentCharacteristics.HasType(bearer, CardType.Land),
            "Creatures you control have" => CurrentCharacteristics.HasType(bearer, CardType.Creature),
            "Artifact creatures you control have" => CurrentCharacteristics.HasType(bearer, CardType.Artifact)
                && CurrentCharacteristics.HasType(bearer, CardType.Creature),
            "Creature tokens you control have" => bearer.IsToken && CurrentCharacteristics.HasType(bearer, CardType.Creature),
            "Tokens you control have" => bearer.IsToken,
            "Sliver creatures you control have" => CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Sliver),
            "Other Elves you control have" => CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Elf),
            "Shamans you control have" => CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Shaman),
            "Eldrazi you control have" => CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Eldrazi),
            "Each land and Ally you control has" => CurrentCharacteristics.HasType(bearer, CardType.Land)
                || CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Ally),
            "Each creature you control with a +1/+1 counter on it has" => bearer.Counters.Count(CounterType.PlusOnePlusOne) > 0,
            _ => throw new InvalidOperationException($"Unknown recipient in '{_subject}'."),
        };

    private ManaCost[] Read(Permanent bearer) =>
        Payment.AbilitiesOf(bearer, _game.Services.Effects).Select(ability => ability.ManaGenerated).ToArray();

    internal void Check(Player? controller = null, bool granted = true)
    {
        foreach (var (bearer, before) in _probes)
        {
            var expected = granted && GetsMana(bearer, controller ?? _giverController) ? before.Concat(_outputs) : before;
            Assert.Equal(expected.OrderBy(mana => mana.ToBraceString()), Read(bearer).OrderBy(mana => mana.ToBraceString()));
        }
        if (Host is { } equipped && _subject == "Equipped creature gets +2/+2 and has vigilance and")
        {
            Assert.Equal(granted ? 4 : 2, equipped.GetEffectivePower());
            Assert.Equal(granted ? 4 : 2, equipped.GetEffectiveToughness());
            Assert.Equal(granted, equipped.HasEffectiveKeyword("Vigilance"));
        }
    }

    internal (Permanent Bearer, IManaAbility Ability) Find(Player? controller = null)
    {
        var player = controller ?? _giverController;
        var (bearer, before) = _probes.First(probe => GetsMana(probe.Bearer, player)
            && (Host is not null || probe.Bearer.Controller == player));
        var abilities = Payment.AbilitiesOf(bearer, _game.Services.Effects);
        return (bearer, abilities.First(ability => _outputs.Contains(ability.ManaGenerated) && !before.Contains(ability.ManaGenerated)));
    }

    private static ManaCost[] Outputs(string quote)
    {
        var text = quote["{T}: Add ".Length..].TrimEnd('.');
        var amount = text switch
        {
            "one mana of any color" => 1,
            "two mana of any one color" => 2,
            "three mana of any one color" => 3,
            _ => 0,
        };
        return amount > 0 ? "WUBRG".Select(color => ManaCost.Parse(new string(color, amount))).ToArray()
            : text.Split(" or ", StringSplitOptions.None).Select(ManaCost.Parse).ToArray();
    }
}
