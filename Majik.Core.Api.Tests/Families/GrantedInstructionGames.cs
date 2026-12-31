using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Services;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Targeting;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Plays individual grant interactions in real games.")]
[OwnCardRows("The bearer changes controllers, and the activator must pay with the new controller's resources.")]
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
        var damage = game.Record<DamageDealtEvent>();
        Assert.True(await game.ActivateAsync(game.Bob, granted, game.Alice));
        Assert.Equal(ZoneType.Graveyard, bearer.Zone);
        Assert.True(granter.IsPresentOnBattlefield);
        game.Leave(granter, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(life - 2, game.Alice.LifeTotal);
        Assert.Same(bearer, Assert.Single(damage).SourceCard);
    }

    [Fact]
    public async Task ASliverCanSacrificeItselfAndEndItsGrantBeforeDamageResolves()
    {
        using var game = Table.New(atLeast: 4);
        const string quote = "{2}, Sacrifice this permanent: This permanent deals 2 damage to any target.";
        var giver = (Permanent)game.Place(game.Alice, "Acidic Sliver");
        var bearer = (Permanent)game.Place(game.Bob, "Metallic Sliver");
        Assert.Single(Grants(bearer, quote));
        var life = game.Bob.LifeTotal;
        var damage = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "{R}{R}");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(Grants(giver, quote)), game.Bob));

        Assert.Equal(ZoneType.Graveyard, giver.Zone);
        Assert.Empty(Grants(bearer, quote));
        await game.ResolveAsync();
        Assert.Equal(life - 2, game.Bob.LifeTotal);
        Assert.Same(giver, Assert.Single(damage).SourceCard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangedSliverKeepsItsDamageQualitiesAfterSacrifice(bool protection)
    {
        using var game = Table.New(atLeast: 4);
        const string quote = "{2}, Sacrifice this permanent: This permanent deals 2 damage to any target.";
        game.Place(game.Alice, "Acidic Sliver");
        var bearer = (Permanent)game.Place(game.Bob, "Vampire Nighthawk");
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        Assert.Empty(Grants(bearer, quote));

        game.Services.Effects.Register(TypeEffects.AddSubtype(bearer, CardSubtype.Sliver));
        game.CheckStateBasedActions();
        var life = game.Bob.LifeTotal;
        game.AddMana(game.Bob, "{R}{R}");
        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(Grants(bearer, quote)), target));
        Assert.Equal(ZoneType.Graveyard, bearer.Zone);
        if (protection)
            game.Services.Effects.Register(AbilityEffects.Gains(target, GrantedAbility.Protection("black")));
        await game.ResolveAsync();

        Assert.Equal(life + (protection ? 0 : 2), game.Bob.LifeTotal);
        Assert.Equal(protection ? ZoneType.Battlefield : ZoneType.Graveyard, target.Zone);
    }

    [Fact]
    public async Task ARegenerationShieldSurvivesTheLossOfItsGrant()
    {
        using var game = Table.New(atLeast: 4);
        var giver = (Permanent)game.Place(game.Alice, "Clot Sliver");
        var bearer = (Permanent)game.Place(game.Bob, "Metallic Sliver");
        const string quote = "{2}: Regenerate this permanent.";
        game.AddMana(game.Bob, "{R}{R}");
        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(Grants(bearer, quote))));
        await game.ResolveAsync();

        game.Leave(giver, ZoneType.Graveyard);

        Assert.Empty(Grants(bearer, quote));
        Assert.Equal(1, bearer.RegenerationShieldCount);
        game.Place(game.Alice, "Island", ZoneType.Library);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.False(bearer.HasRegenerationShield);
    }

    [Fact]
    public async Task ARestrictionOnTheBearerStopsItsGrantedActivation()
    {
        using var game = Table.New(atLeast: 4);
        game.Place(game.Alice, "Clot Sliver");
        var bearer = (Permanent)game.Place(game.Bob, "Metallic Sliver");
        const string quote = "{2}: Regenerate this permanent.";
        var aura = (Permanent)game.Place(game.Alice, "Bound in Gold", ZoneType.Hand);
        game.AddMana(game.Alice, "{W}{W}{W}");
        Assert.True(await game.CastAsync(game.Alice, aura, bearer));
        await game.ResolveAsync();
        Assert.Same(bearer, aura.AttachedTo);

        game.AddMana(game.Bob, "{R}{R}");
        Assert.False(await game.ActivateAsync(game.Bob, Assert.Single(Grants(bearer, quote))));
        game.Leave(aura, ZoneType.Graveyard);
        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(Grants(bearer, quote))));
        await game.ResolveAsync();
        Assert.Equal(1, bearer.RegenerationShieldCount);
    }

    [Theory]
    [InlineData("Hibernation Sliver", 2)]
    [InlineData("Hibernation Sliver", 4)]
    [InlineData("Underworld Connections", 2)]
    [InlineData("Underworld Connections", 4)]
    [InlineData("Epiphany Storm", 2)]
    [InlineData("Epiphany Storm", 4)]
    [InlineData("Consecrated by Blood", 2)]
    [InlineData("Consecrated by Blood", 4)]
    public async Task AStolenBearerUsesTheNewControllersResources(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var line = StaticGrantLinesInAGameTests.Family.LinesOf(name).Single();
        var parts = StaticGrantFamily.Parse(line.Parameters)!;
        var bearer = Bearer(game, game.Bob, StaticGrantFamily.IsAttached(parts.Subject) ? parts.Subject : "Sliver");
        if (StaticGrantFamily.IsAttached(parts.Subject))
        {
            var aura = game.Place(game.Bob, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Bob,
                auraEntry: AuraEntry.AttachedTo(bearer));
        }
        else game.Place(game.Bob, name);
        game.CheckStateBasedActions();
        var granted = Assert.Single(Grants(bearer, parts.Quote));

        bearer.ChangeController(game.Alice);
        game.CheckStateBasedActions();

        Assert.Same(granted, Assert.Single(Grants(bearer, parts.Quote)));
        await PlayQuote(game, bearer, parts.Quote);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoGiversGiveSeparateActivationsAndOnlyTheBearerTaps(int seats)
    {
        using var game = Table.New(atLeast: seats);
        const string quote = "{T}: You gain 1 life.";
        var bearer = Bearer(game, game.Alice, "White creatures you control", entersNow: true);
        var older = (Permanent)game.Place(game.Alice, "Resplendent Mentor");
        var newer = (Permanent)game.Place(game.Alice, "Resplendent Mentor");
        game.CheckStateBasedActions();
        var grants = Grants(bearer, quote).ToArray();
        Assert.Equal(2, grants.Length);

        var life = game.Alice.LifeTotal;
        Assert.False(await game.ActivateAsync(game.Alice, grants[0]));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(bearer, "Haste"));
        Assert.True(await game.ActivateAsync(game.Alice, grants[0]));
        Assert.True(bearer.IsTapped);
        Assert.False(older.IsTapped);
        Assert.False(newer.IsTapped);
        game.Leave(older, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        Assert.Single(Grants(bearer, quote));
        await game.ResolveAsync();
        Assert.Equal(life + 1, game.Alice.LifeTotal);
        Assert.False(await game.ActivateAsync(game.Alice, Assert.Single(Grants(bearer, quote))));
        bearer.Untap();
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(Grants(bearer, quote))));
        await game.ResolveAsync();
        Assert.Equal(life + 2, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task EachGiverProvidesItsOwnOncePerTurnActivation()
    {
        using var game = Table.New(atLeast: 4);
        const string quote = "{1}: You gain 1 life. Activate only once each turn.";
        var line = $"All Slivers have \"{quote}\"";
        var row = new CardEntity { Name = "Fixture Limited Grant", TypeLine = "Enchantment", OracleText = line };
        var family = new StaticGrantFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        var builder = CardDefinition.Enchantment(row.Name, "{2}");
        foreach (var ability in Assert.IsType<Seq<AbilityDef>>(family.DefineOn(row, reading)))
            builder.WithAbility(ability);
        var definition = builder.Build();
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var bearer = (Permanent)game.Place(game.Bob, "Metallic Sliver");
        var grants = Grants(bearer, quote).ToArray();
        Assert.Equal(2, grants.Length);
        game.AddMana(game.Bob, "{R}{R}{R}");
        var life = game.Bob.LifeTotal;

        foreach (var grant in grants)
        {
            Assert.True(await game.ActivateAsync(game.Bob, grant));
            await game.ResolveAsync();
            Assert.False(await game.ActivateAsync(game.Bob, grant));
        }

        Assert.Equal(life + 2, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task AKindredArtifactCanPayItsTapCostOnEntry()
    {
        using var game = Table.New(atLeast: 4);
        var artifact = CardDefinition.Artifact("Fixture Kindred Sliver", "{1}")
            .WithType(CardType.Kindred).WithSubtype(CardSubtype.Sliver).Build();
        var bearer = game.Enter(game.Bob, (Permanent)DefinitionBuild.Build(artifact, game.Bob));
        var giver = (Permanent)game.Place(game.Alice, "Telekinetic Sliver");
        game.CheckStateBasedActions();

        var granted = Assert.Single(Grants(bearer, "{T}: Tap target permanent."));
        Assert.True(await game.ActivateAsync(game.Bob, granted, giver));
        Assert.True(bearer.IsTapped);
        Assert.False(giver.IsTapped);
        await game.ResolveAsync();
        Assert.True(giver.IsTapped);
    }

    [Fact]
    public void AYoungerAbilityLossHidesTheGrantAndAYoungerGrantReturnsIt()
    {
        using var game = Table.New();
        var bearer = (Permanent)game.Place(game.Bob, "Metallic Sliver");
        const string quote = "{2}: Regenerate this permanent.";
        game.Place(game.Alice, "Clot Sliver");
        Assert.Single(Grants(bearer, quote));

        var witness = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var loss = new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardSubtype.Sliver) & ObjectFilter.YouControl),
                new LayerPart.Abilities(new AbilityChange.RemoveAllAbilities())),
            Layer.Abilities, witness);
        game.Services.Effects.Register(loss);
        Assert.Empty(Grants(bearer, quote));

        var later = (Permanent)game.Place(game.Alice, "Clot Sliver");
        game.CheckStateBasedActions();
        Assert.Single(Grants(bearer, quote));

        game.Leave(later, ZoneType.Graveyard);
        game.Services.Effects.Unregister(loss);
        Assert.Single(Grants(bearer, quote));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BotsPutAGrantOnTheirBearerThatCanUseIt(bool desktopBot, bool equipment)
    {
        using var game = Table.New(atLeast: 4);
        var sick = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        var ready = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        ready.ClearSummoningSickness();
        foreach (var opponent in game.Players.Where(seat => seat != game.Alice))
            game.Place(opponent, "Hill Giant");
        var attachment = (Permanent)(equipment ? game.Place(game.Alice, "Viridian Longbow")
            : game.Place(game.Alice, "Power of Fire", ZoneType.Hand));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, equipment ? "{R}{R}{R}" : "{R}{R}");
        game.SetAgent(game.Alice, Bot(game, desktopBot));

        if (equipment)
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(attachment.Abilities.OfType<EquipActivatedAbility>())));
        else Assert.True(await game.CastAsync(game.Alice, attachment));
        await game.ResolveAsync();

        Assert.Same(ready, attachment.AttachedTo);
        Assert.Empty(Grants(sick, "{T}: This creature deals 1 damage to any target."));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsPassWhenFourGrantsOfferOnlyUnnecessaryUntaps(bool desktopBot)
    {
        using var game = Table.New(atLeast: 4);
        for (var i = 0; i < 4; i++)
        {
            game.Place(game.Alice, "Scuttling Sliver");
            game.Place(game.Alice, "Metallic Sliver");
        }
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}{R}{R}{R}");
        var bot = Bot(game, desktopBot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        Assert.IsType<PriorityAction.PassAction>(action);
    }

    private static IPlayerAgent Bot(TestGame game, bool desktopBot) => desktopBot
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 17))
        : new HeuristicBotAgent();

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

    private static Permanent Bearer(TestGame game, Player owner, string subject, bool entersNow = false)
    {
        if (subject == "Enchanted land" || subject.StartsWith("Lands ", StringComparison.Ordinal))
            return (Permanent)game.Place(owner, "Forest");
        if (subject == "Enchanted artifact" || subject.StartsWith("Artifacts ", StringComparison.Ordinal))
            return (Permanent)game.Place(owner, "Sol Ring");
        var color = subject.Contains("blue", StringComparison.OrdinalIgnoreCase) ? "{U}"
            : subject.Contains("white", StringComparison.OrdinalIgnoreCase) ? "{W}" : "{2}";
        var definition = CardDefinition.Creature("Fixture Bearer", color, 2, 8);
        foreach (var word in subject.Split(' '))
            if ((Enum.TryParse<CardSubtype>(word, ignoreCase: true, out var type)
                ? type : AffectedGroupFamily.SubtypeByPlural(word)) is { } subtype)
                definition.WithSubtype(subtype);
        var bearer = (Permanent)DefinitionBuild.Build(definition.Build(), owner);
        return entersNow ? game.Enter(owner, bearer) : game.Place(owner, bearer);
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
