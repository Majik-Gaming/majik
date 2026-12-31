using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TargetPriceReleaseGames
{
    private sealed record PermanentPrice(int Controller, int Opponent, string Who = "source");

    private static readonly Dictionary<string, PermanentPrice> Sources = new(StringComparer.Ordinal)
    {
        ["Charix, the Raging Isle"] = new(0, 2),
        ["Elderwood Scion"] = new(-2, 2),
        ["Esior, Wardwing Familiar"] = new(0, 3, "commander"),
        ["Hinata, Dawn-Crowned"] = new(-1, 1, "each"),
        ["Killian, Ink Duelist"] = new(-2, 0, "creature"),
        ["Spellwild Ouphe"] = new(-2, -2),
        ["Sphinx of New Prahv"] = new(0, 2),
        ["Syr Elenora, the Discerning"] = new(0, 2),
    };

    public static TheoryData<string> SourceCards() => [.. Sources.Keys];
    internal static bool CoversSource(string name) => Sources.ContainsKey(name);

    [Fact]
    public async Task ASourcePricesOnlyItselfAndTwoSourcesCanBothCharge()
    {
        using var game = Table.New(atLeast: 4);
        var name = "Boreal Elemental";
        var first = game.Place(game.Bob, name);
        var second = game.Place(game.Carol, name);
        var namesake = CardDefinition.Creature(name, "{4}{U}", 3, 2).Build();
        var other = game.Players[^1];
        var copy = game.Place(other, (Card)DefinitionBuild.Build(namesake, other));
        var untaxed = game.Place(game.Alice, "Murder", ZoneType.Hand);
        await Fund(game, game.Alice, untaxed, "1BB", () => game.CastAsync(game.Alice, untaxed, copy), shortCheck: false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, copy.Zone);
        var taxed = game.Place(game.Alice, "This Town Ain't Big Enough", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([first, second]);
        await Fund(game, game.Alice, taxed, "8U", () => game.CastAsync(game.Alice, taxed), shortCheck: false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Hand, second.Zone);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(SourceCards))]
    public async Task EachControllerPaysThePriceThatApplies(string name)
    {
        foreach (var seats in new[] { 2, 4 })
            await PlaySource(name, seats);
    }

    internal static async Task PlaySource(string name, int seats)
    {
        var row = Sources[name];
        if (row.Who == "each")
        {
            await CountOrCommanderPrice(name, seats, commander: false, opponent: true);
            await CountOrCommanderPrice(name, seats, commander: false, opponent: false);
            return;
        }
        if (row.Who == "commander")
        {
            await CountOrCommanderPrice(name, seats, commander: true, opponent: true);
            await CountOrCommanderPrice(name, seats, commander: true, opponent: false);
            return;
        }

        foreach (var opponent in new[] { false, true })
        foreach (var matching in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var owner = game.Players[^1];
            var caster = opponent ? game.Alice : owner;
            var source = game.Place(owner, name);
            var target = matching && row.Who == "source" ? source :
                game.Place(owner, !matching && row.Who == "creature" ? "Sol Ring" : "Grizzly Bears");
            var spell = game.Place(caster, row.Who == "creature" ? "Vindicate" : "Luminous Rebuke", ZoneType.Hand);
            game.SetTurn(caster);
            var change = matching ? opponent ? row.Opponent : row.Controller : 0;
            var cost = row.Who == "creature" ? $"{1 + Math.Max(-1, change)}WB" : $"{4 + change}W";
            await Fund(game, caster, spell, cost, () => game.CastAsync(caster, spell, target), shortCheck: false);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, target.Zone);
        }
    }

    private static async Task CountOrCommanderPrice(string name, int seats, bool commander, bool opponent)
    {
        string[]?[] commanders = [["Kari Zev, Skyship Raider"], ["Isamaru, Hound of Konda"], ["Zurgo Bellstriker"], ["Ertai Resurrected"]];
        using var game = commander
            ? Table.New(atLeast: seats, commanders: commanders)
            : Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var caster = game.Alice;
        var owner = opponent ? game.Bob : caster;
        game.Place(owner, name);
        var first = commander ? game.Place(owner, game.CommandersOf(owner).Single()) : game.Place(game.Bob, "Grizzly Bears");
        var otherOwner = game.Players.First(player => player != owner);
        var second = commander ? game.Place(otherOwner, game.CommandersOf(otherOwner).Single())
            : game.Place(game.Bob, "Hill Giant");
        if (commander && second is Permanent permanent && !ReferenceEquals(permanent.Controller, owner))
            game.Services.Effects.Register(ControlEffects.Gain(permanent, owner));
        if (commander)
        {
            game.Script(owner).QueueYesNo(false);
            game.Script(otherOwner).QueueYesNo(false);
        }
        var spell = game.Place(caster, "This Town Ain't Big Enough", ZoneType.Hand);
        var generic = (commander && !opponent ? 1 : 4) + (commander ? opponent ? 3 : 0 : opponent ? 2 : -2);
        await Fund(game, caster, spell, $"{generic}U", () =>
        {
            game.Script(caster).QueueTargets([first, second]);
            return game.CastAsync(caster, spell);
        }, shortCheck: false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Hand, second.Zone);
    }
}
