using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Services;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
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
            foreach (var seat in game.Players)
                for (var i = 0; i < 3; i++) game.Place(seat, "Island", ZoneType.Library);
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

    internal static async Task PlayFixture(Scene scene, CardEntity card, StaticGrantFamily.Parts expected,
        IEnumerable<AbilityDef> abilities)
    {
        var game = scene.Game;
        var attached = StaticGrantFamily.IsAttached(expected.Subject);
        var equipment = expected.Subject == "Equipped creature";
        var owner = attached && !equipment ? game.Bob : scene.You;
        var bearer = Bearer(game, owner, expected.Subject);
        var other = Bearer(game, attached ? owner : game.Bob, expected.Subject);
        var definition = equipment ? CardDefinition.Artifact(card.Name, "{2}").WithSubtype(CardSubtype.Equipment)
            : attached ? CardDefinition.Enchantment(card.Name, "{2}").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(expected.Subject == "Enchanted land"
                    ? EnchantCreatureFamily.Host.Land : EnchantCreatureFamily.Host.Creature))
            : CardDefinition.Creature(card.Name, "{2}", 2, 6);
        foreach (var ability in abilities) definition.WithAbility(ability);
        var giver = (Permanent)DefinitionBuild.Build(definition.Build(), scene.You);
        if (attached && !equipment)
        {
            game.Place(scene.You, giver, ZoneType.Hand);
            game.Services.Zones.MoveCard(giver, ZoneType.Hand, ZoneType.Battlefield, scene.You,
                auraEntry: AuraEntry.AttachedTo(bearer));
        }
        else
        {
            game.Place(scene.You, giver);
            if (equipment) giver.AttachTo(bearer);
        }
        game.CheckStateBasedActions();

        Assert.Single(Grants(bearer, expected.Quote));
        var all = !attached && !expected.Subject.EndsWith("you control", StringComparison.Ordinal);
        Assert.Equal(all ? 1 : 0, Grants(other, expected.Quote).Count());
        var (power, toughness) = expected.Change ?? (0, 0);
        if (bearer is Creature)
        {
            Assert.Equal(2 + power, bearer.GetEffectivePower());
            Assert.Equal(8 + toughness, bearer.GetEffectiveToughness());
        }
        Assert.Equal(expected.Keywords.Select(keyword => keyword.ToLowerInvariant()).Order(StringComparer.Ordinal),
            StaticBonusProof.Keywords(bearer));
        await PlayQuote(game, bearer, expected.Quote);
        if (giver.IsPresentOnBattlefield) game.Leave(giver, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        if (bearer.IsPresentOnBattlefield) Assert.Empty(Grants(bearer, expected.Quote));
        Assert.Empty(Grants(other, expected.Quote));
    }

    internal static IEnumerable<ActivatedAbility> Grants(Permanent bearer, string quote) =>
        bearer.Abilities.OfType<ActivatedAbility>().Where(a => a.Label == quote);

    private static Permanent Bearer(TestGame game, Player owner, string subject)
    {
        if (subject == "Enchanted land" || subject.StartsWith("Lands ", StringComparison.Ordinal))
            return (Permanent)game.Place(owner, "Forest");
        if (subject == "Enchanted artifact" || subject.StartsWith("Artifacts ", StringComparison.Ordinal))
            return (Permanent)game.Place(owner, "Sol Ring");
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
        var colon = quote.IndexOf(": ", StringComparison.Ordinal);
        var instruction = quote[(colon + 2)..];
        if (JoinedInstructionObservation.Read(instruction) is { } joined)
        {
            var payment = new SimpleActivationGame(game, controller, host, quote[..(colon + 2)] + "You gain 1 life.");
            payment.Arrange();
            var target = joined.TargetsPlayer ? InstructionGame.Opponent(game, controller) : null;
            Assert.True(await payment.ActivateAsync(ability, target));
            payment.CheckPaid();
            var check = joined.Watch(game, controller, host, target);
            await game.ResolveAsync();
            check();
            return;
        }
        if (instruction == "Target creature can't block this turn.")
        {
            var payment = new SimpleActivationGame(game, controller, host, quote[..(colon + 2)] + "You gain 1 life.");
            var foe = InstructionGame.Opponent(game, controller);
            var target = (Permanent)game.Place(foe, "Grizzly Bears");
            var other = (Permanent)game.Place(foe, "Grizzly Bears");
            payment.Arrange();
            Assert.True(await payment.ActivateAsync(ability, target));
            payment.CheckPaid();
            await game.ResolveAsync();
            Assert.True(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock));
            Assert.False(game.Services.Effects.HasRestriction(other, CombatRestriction.CannotBlock));
            game.Services.Effects.ExpireEndOfTurn();
            Assert.False(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock));
            return;
        }

        if (host.IsTapped) host.Untap();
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
