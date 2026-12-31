using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Services;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GrantedInstructionGames
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AnOpponentsSliverPaysAndDealsTheDamage(int seats, bool stolen)
    {
        using var game = new TestGame(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);
        const string line = "All Slivers have \"{2}, Sacrifice this permanent: This permanent deals 2 damage to any target.\"";
        var host = new CardEntity { Name = "Acidic Sliver", TypeLine = "Creature — Sliver", OracleText = line };
        var family = new StaticGrantFamily();
        var giver = CardDefinition.Creature(host.Name, "{B}{R}", 2, 2);
        if (family.Read(host, line) is { } reading && family.DefineOn(host, reading) is { } abilities)
            foreach (var ability in abilities) giver.WithAbility(ability);
        var granter = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(giver.Build(), game.Alice));
        var bearer = (Permanent)game.Place(stolen ? game.Alice : game.Bob, "Metallic Sliver");
        game.CheckStateBasedActions();

        var granted = Assert.Single(bearer.Abilities.OfType<ActivatedAbility>());
        if (stolen)
        {
            bearer.ChangeController(game.Bob);
            game.CheckStateBasedActions();
        }
        game.AddMana(game.Bob, "{R}{R}");
        var life = game.Alice.LifeTotal;
        Assert.True(await game.ActivateAsync(game.Bob, granted, game.Alice));
        Assert.Equal(ZoneType.Graveyard, bearer.Zone);
        Assert.True(granter.IsPresentOnBattlefield);
        game.Leave(granter, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(life - 2, game.Alice.LifeTotal);
    }

    internal static async Task PlayCard(string name, Variant variant, StaticGrantFamily.Parts parts)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var attached = StaticGrantFamily.IsAttached(parts.Subject);
        var equipment = parts.Subject == "Equipped creature";
        var yours = parts.Subject.EndsWith("you control", StringComparison.Ordinal);
        var owner = attached && !equipment ? table.Foe : table.You;
        var host = Bearer(game, owner, parts.Subject);
        var otherSide = game.Players.Where(p => p != owner)
            .Select(player => Bearer(game, player, parts.Subject)).ToArray();
        var next = attached ? Bearer(game, owner, parts.Subject) : null;
        var outsider = (Permanent)game.Place(owner, "Forest");

        Permanent giver;
        if (attached && !equipment)
        {
            var aura = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, table.Owner,
                auraEntry: AuraEntry.AttachedTo(host));
            if (variant == Variant.Copy)
            {
                giver = TokenFactory.CreateCopies(aura, table.You, 1, game.Services.Zones,
                    auraEntry: AuraEntry.AttachedTo(host)).Single();
                ScenarioKit.Leave(game, aura);
            }
            else
            {
                giver = aura;
                if (variant == Variant.ControlChange) aura.ChangeController(table.You);
            }
        }
        else
        {
            giver = table.Arrive(name);
        }
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        if (equipment)
        {
            Assert.Empty(Grants(host, parts.Quote));
            await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, giver, host);
        }

        Assert.Single(Grants(host, parts.Quote));
        Assert.All(otherSide, other => Assert.Equal(!attached && !yours ? 1 : 0, Grants(other, parts.Quote).Count()));
        if (parts.Subject != "Enchanted land" && !parts.Subject.Contains("lands", StringComparison.OrdinalIgnoreCase)
            && !parts.Subject.Contains("permanents", StringComparison.OrdinalIgnoreCase))
            Assert.Empty(Grants(outsider, parts.Quote));
        if (parts.Change is { } change && host is Creature)
        {
            Assert.Equal(2 + change.Power, host.GetEffectivePower());
            Assert.Equal(8 + change.Toughness, host.GetEffectiveToughness());
        }

        if (next is not null)
        {
            Assert.Empty(Grants(next, parts.Quote));
            if (equipment)
            {
                await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, giver, next);
                Assert.Empty(Grants(host, parts.Quote));
                host = next;
            }
        }
        await PlayQuote(game, host, parts.Quote);
        if (giver.IsPresentOnBattlefield) ScenarioKit.Leave(game, giver);
        game.CheckStateBasedActions();
        if (host.IsPresentOnBattlefield) Assert.Empty(Grants(host, parts.Quote));
        Assert.All(otherSide, other => Assert.Empty(Grants(other, parts.Quote)));
    }

    internal static IEnumerable<ActivatedAbility> Grants(Permanent bearer, string quote) =>
        bearer.Abilities.OfType<ActivatedAbility>().Where(a => a.Label == quote);

    private static Permanent Bearer(TestGame game, Player owner, string subject)
    {
        if (subject == "Enchanted land") return (Permanent)game.Place(owner, "Forest");
        var color = subject.Contains("blue", StringComparison.OrdinalIgnoreCase) ? "{U}"
            : subject.Contains("white", StringComparison.OrdinalIgnoreCase) ? "{W}" : "{2}";
        var definition = CardDefinition.Creature("Fixture Bearer", color, 2, 8);
        foreach (var subtype in Enum.GetValues<CardSubtype>().Where(type =>
            subject.Split(' ').Any(word => word.Equals(type.ToString(), StringComparison.OrdinalIgnoreCase)
                || word.Equals(AffectedGroupFamily.Plural(type), StringComparison.OrdinalIgnoreCase))))
            definition.WithSubtype(subtype);
        return game.Place(owner, (Permanent)DefinitionBuild.Build(definition.Build(), owner));
    }

    private static async Task PlayQuote(TestGame game, Permanent host, string quote)
    {
        var controller = host.Controller!;
        var ability = Assert.Single(Grants(host, quote));
        var card = new CardEntity { TypeLine = host is Creature ? "Creature" : "Land", OracleText = quote };
        var line = PrintedLines.Of(card)[^1];
        switch (DefinitionGenerator.ReadPermanentLine(card, line)?.Reading.Family)
        {
            case TargetedDamageActivationFamily.FamilyName:
                await TargetedDamageActivationGame.PlayLine(game, controller, host, quote);
                break;
            case TargetedRemovalActivationFamily.FamilyName:
                await TargetedRemovalActivationGame.PlayLine(game, controller, host, quote);
                break;
            default:
                var observation = new SimpleActivationGame(game, controller, host, quote);
                observation.Arrange();
                Assert.True(await observation.ActivateAsync(ability));
                await game.ResolveAsync();
                observation.Check();
                break;
        }
    }
}
