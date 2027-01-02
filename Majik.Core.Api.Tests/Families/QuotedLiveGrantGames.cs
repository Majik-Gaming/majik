using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class QuotedLiveGrantGames
{
    private const string Commander = "Commander creatures you own";
    private static readonly string[] Figure = ["Isamaru, Hound of Konda"];

    internal static bool Plays(StaticGrantFamily.Parts parts) => parts.SecondQuote is not null
        || parts.Subject is Commander or "All artifacts" or "All creatures" or "All Slivers" or "All Spirits"
            or "Other enchantments" or "Enchanted artifact" or "Enchanted permanent"
            or "Non-Spirit creatures"
        || parts.Subject == "All Sliver creatures" && StaticGrantFamily.IsTriggerQuote(parts.Quote)
        || parts.Subject == "Artifact creatures you control" && parts.Quote.Contains("create ", StringComparison.Ordinal)
        || parts.Subject == "Enchanted land" && StaticGrantFamily.IsTriggerQuote(parts.Quote)
        || parts.Subject == "Enchanted creature" && parts.Quote.Contains("at end of combat.", StringComparison.Ordinal);

    internal static string[]?[] Commanders() => [Figure, Figure, Figure, Figure, Figure];

    internal static Permanent Recipient(TestGame game, Player player, string subject, ZoneType zone = ZoneType.Battlefield)
    {
        if (subject == Commander) return (Permanent)game.Place(player, Assert.Single(game.CommandersOf(player)), zone);
        if (subject is "All Slivers" or "All Spirits")
        {
            var type = subject == "All Slivers" ? CardSubtype.Sliver : CardSubtype.Spirit;
            var kindred = CardDefinition.Artifact("Fixture Kindred", "{2}").WithType(CardType.Kindred).WithSubtype(type).Build();
            return (Permanent)game.Place(player, (Card)DefinitionBuild.Build(kindred, player), zone);
        }
        var name = subject switch
        {
            "Other enchantments" => "Glorious Anthem",
            "All artifacts" or "Enchanted artifact" or "Enchanted permanent" => "Darksteel Ingot",
            "All Sliver creatures" => "Solid Sliver Fixture",
            "Artifact creatures you control" => "Metallic Sliver",
            "Enchanted land" => "Forest",
            _ => "Hill Giant",
        };
        if (subject == "All Sliver creatures")
        {
            var sliver = CardDefinition.Creature(name, "{2}", 2, 2).WithSubtype(CardSubtype.Sliver).Build();
            return (Permanent)game.Place(player, (Card)DefinitionBuild.Build(sliver, player), zone);
        }
        return (Permanent)game.Place(player, name, zone);
    }

    internal static string[] Abilities(Permanent bearer) => [.. bearer.Abilities.Select(ability => ability switch
    {
        TriggeredAbility { Definition: { } frame } => Grammar.Engine.Start().Render(NodeKind.Ability, frame)
            .Replace("~", "this permanent", StringComparison.Ordinal),
        ActivatedAbility { Definition: ActivatedAbilityDef frame } => StaticActivatedAbilityGrant.Words(frame),
        NoMaximumHandSizeAbility handSize => handSize.Description,
        _ => null,
    }).OfType<string>()];

    internal static string[] Quotes(StaticGrantFamily.Parts parts) => parts.SecondQuote is { } second
        ? [parts.Quote.EndsWith('.') ? parts.Quote : parts.Quote.TrimEnd(',') + ".", second] : [parts.Quote];

    internal static bool PlaysAttackingBatch(TriggeredAbilityDef trigger) => trigger is
    {
        When: TriggerDef.AttacksSelf,
        Effect: EffectDef.CreateCreatureTokens { TappedAndAttacking: true },
    };

    internal static async Task PlayCard(string name, Variant variant, StaticGrantFamily.Parts parts)
    {
        using var game = Table.New(variant, ScenarioKit.Library, commanders: parts.Subject == Commander ? Commanders() : null);
        var table = Table.Of(game);
        var attaches = StaticGrantFamily.IsAttached(parts.Subject);
        var mine = Recipient(game, table.You, parts.Subject);
        var theirs = Recipient(game, table.Foe, parts.Subject);
        var quote = parts.Quote;
        var grant = attaches && parts.Subject.StartsWith("Enchanted ", StringComparison.Ordinal)
            ? AttachAura(game, table, name, mine)
            : table.Arrive(name);
        if (parts.Subject == "Equipped creature")
        {
            await game.ResolveAsync();
            grant.AttachTo(mine);
        }
        if (parts.Subject == Commander)
        {
            // Ownership is the selector; "you" in the ability follows the recipient's controller.
            mine.ChangeController(table.Foe);
            theirs.ChangeController(table.You);
        }
        var user = mine.Controller!;
        game.SetTurn(user);
        var shouldHave = Quotes(parts);
        Assert.Equal(shouldHave, Abilities(mine));
        if (parts.Subject == Commander || attaches || parts.Subject.EndsWith("you control", StringComparison.Ordinal))
            Assert.Empty(Abilities(theirs));
        else
            Assert.Equal(shouldHave, Abilities(theirs));

        if (quote.StartsWith("At the beginning of your upkeep, sacrifice ", StringComparison.Ordinal))
        {
            var second = game.Place(user, parts.Subject switch
            {
                "Other enchantments" => "Honor of the Pure",
                "All artifacts" => "Ornithopter",
                _ => "Grizzly Bears",
            });
            for (var i = 0; i < 5; i++) game.Place(user, "Wastes");
            var asked = new List<string>();
            game.Script(user).OtherDeclarativeYesNoAnswer = prompt =>
            {
                asked.Add(prompt);
                return !prompt.EndsWith($"sacrifice {mine.Name}?", StringComparison.Ordinal);
            };
            // Two otherwise identical costs still get separate questions, one per bearer.
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.Contains(asked, prompt => prompt.EndsWith($"sacrifice {mine.Name}?", StringComparison.Ordinal));
            Assert.Contains(asked, prompt => prompt.EndsWith($"sacrifice {second.Name}?", StringComparison.Ordinal));
            Assert.Equal(ZoneType.Graveyard, mine.Zone);
            Assert.Equal(ZoneType.Battlefield, second.Zone);
        }
        else if (quote.StartsWith("At the beginning of your upkeep, ", StringComparison.Ordinal))
        {
            var before = user.LifeTotal;
            if (quote.Contains("you gain 1 life", StringComparison.Ordinal))
            {
                game.Place(user, "Plains");
                game.Place(user, "Plains");
                game.Script(user).OtherDeclarativeYesNoAnswer = _ => true;
                await game.BeginStepAsync(StepStateType.Upkeep);
                Assert.Equal(before + 1, user.LifeTotal);
            }
            else
            {
                await game.BeginStepAsync(StepStateType.Upkeep);
                var amount = quote.Contains("lose 2 life", StringComparison.Ordinal) ? 2 : 1;
                if (grant.Controller == user && !ReferenceEquals(grant, mine)
                    && Abilities(grant).Contains(quote, StringComparer.Ordinal)) amount++;
                Assert.Equal(before - amount, user.LifeTotal);
            }
        }
        else if (quote.Contains("put into a graveyard from the battlefield, each opponent", StringComparison.Ordinal))
        {
            var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
            game.Leave(game.Place(user, "Darksteel Ingot"), ZoneType.Graveyard);
            await game.ResolveAsync();
            foreach (var player in game.Players)
                Assert.Equal(life[player] - (player == user ? 0 : 1), player.LifeTotal);
        }
        else if (quote.StartsWith("At the beginning of your end step, exile ", StringComparison.Ordinal))
        {
            var target = (Permanent)game.Place(user, "Hill Giant");
            Fx.Tap(target, user);
            var moves = game.Record<CardMovedEvent>();
            game.Script(user).QueueTargetChoice(_ => [target]);
            await game.BeginStepAsync(StepStateType.End);
            Assert.True(target.IsPresentOnBattlefield);
            Assert.False(target.IsTapped);
            Assert.Equal(2, moves.Count(move => ReferenceEquals(move.Card, target)));
        }
        else if (quote.StartsWith("Whenever this creature attacks, ", StringComparison.Ordinal))
        {
            var alreadyPresent = user.Zones.Battlefield.CardsView.ToHashSet();
            var createsToken = quote.Contains("create ", StringComparison.Ordinal);
            var opponents = game.Players.Where(seat => seat != user).ToArray();
            var tokenDefender = opponents.Length > 1 ? opponents[1] : opponents[0];
            // CR 508.4. The bearer attacks the last opponent. The Angel may choose another defender.
            if (createsToken && opponents.Length > 1)
                game.Script(user).QueueChoice(options => [Assert.Single(options, option => ReferenceEquals(option, tokenDefender))]);
            Permanent? entrant = null;
            var exiled = new List<StepStateType?>();
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (entrant is not null && move.Card == entrant && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Exile)
                    exiled.Add(game.Game.CurrentStep);
            });
            await new SelfAttackEventGame().Cause(game, user, mine, "Whenever this creature attacks", () => _ =>
            {
                if (!createsToken)
                {
                    Assert.True(mine.HasEffectiveKeyword("Double strike"));
                    return;
                }
                entrant = Assert.Single(user.Zones.Battlefield.CardsView.OfType<Permanent>(),
                    token => token.IsToken && !alreadyPresent.Contains(token));
                Assert.True(entrant.IsTapped);
                Assert.Same(tokenDefender, LiveAttack.DefenderOf(entrant));
                Assert.Equal("Flying", Assert.Single(game.Services.Effects.EffectiveKeywords(entrant)));
                Assert.Equal(4, entrant.GetEffectivePower());
                Assert.Equal(4, entrant.GetEffectiveToughness());
                Assert.Equal(ManaColor.White, Assert.Single(CurrentCharacteristics.Colors(entrant)));
                Assert.Equal(CardType.Creature, Assert.Single(CurrentCharacteristics.Types(entrant)));
                Assert.Equal(CardSubtype.Angel, Assert.Single(CurrentCharacteristics.Subtypes(entrant)));
            });
            if (createsToken) Assert.Equal(StepStateType.EndOfCombat, Assert.Single(exiled));
        }
        else if (quote.StartsWith("Whenever this creature deals combat damage to a player, create ", StringComparison.Ordinal))
        {
            var alreadyPresent = user.Zones.Battlefield.CardsView.ToHashSet();
            DamageFunnel.Deal(table.Foe, 1, mine, combat: true, events: game.Services.EventBus);
            await game.ResolveAsync();
            var token = Assert.Single(user.Zones.Battlefield.CardsView.OfType<Permanent>(),
                permanent => permanent.IsToken && !alreadyPresent.Contains(permanent));
            Assert.Equal(new[] { CardType.Artifact, CardType.Creature }, CurrentCharacteristics.Types(token).Order());
            Assert.Equal(CardSubtype.Borg, Assert.Single(CurrentCharacteristics.Subtypes(token)));
            Assert.Equal(1, token.GetEffectivePower());
            Assert.Equal(1, token.GetEffectiveToughness());
            Assert.Empty(CurrentCharacteristics.Colors(token));
            Assert.Empty(game.Services.Effects.EffectiveKeywords(token));
            Assert.False(token.IsTapped);
            Assert.Null(LiveAttack.DefenderOf(token));
        }
        else if (quote.StartsWith("When this ", StringComparison.Ordinal) && quote.Contains(" enters,", StringComparison.Ordinal))
        {
            var target = quote.Contains("target Spirit creature", StringComparison.Ordinal) && !quote.Contains("non-Spirit", StringComparison.Ordinal)
                ? game.Place(table.Foe, "Kami of Ancient Law") : game.Place(table.Foe, "Grizzly Bears");
            if (quote.Contains("destroy target ", StringComparison.Ordinal)) target = game.Place(table.Foe, "Ornithopter");
            var entrant = Recipient(game, user, parts.Subject, ZoneType.Hand);
            var draws = user.Zones.Hand.Count - 1;
            game.Script(user).OtherTargets = _ => [target];
            game.Script(user).OtherOptionalAnswer = () => true;
            game.MoveOntoBattlefield(user, entrant);
            await game.ResolveAsync();
            if (quote.Contains("draw a card", StringComparison.Ordinal))
                Assert.Equal(draws + 1, user.Zones.Hand.Count);
            else
                Assert.Equal(ZoneType.Graveyard, target.Zone);
        }
        else if (quote.StartsWith("Whenever this creature is dealt damage", StringComparison.Ordinal))
        {
            DamageFunnel.Deal(mine, 1, theirs, combat: false, events: game.Services.EventBus);
            await game.ResolveAsync();
            Assert.Equal(1, mine.Counters.Count(CounterType.PlusOnePlusOne));
        }
        else if (quote.StartsWith("Whenever this permanent becomes the target", StringComparison.Ordinal))
        {
            var hand = user.Zones.Hand.Count;
            game.Script(user).OtherOptionalAnswer = () => true;
            await new SelfBecomesTargetEventGame().Cause(game, user, mine, quote,
                () => _ => Assert.Equal(hand + 1, user.Zones.Hand.Count));
        }
        else if (parts.SecondQuote is not null && quote.StartsWith("Whenever you draw a card", StringComparison.Ordinal))
        {
            for (var i = 0; i < 4; i++) game.Place(user, "Wastes");
            var hand = user.Zones.Hand.Count;
            Assert.True(await game.ActivateAsync(user, Assert.Single(mine.Abilities.OfType<IActivatedAbility>())));
            await game.ResolveAsync();
            Assert.Equal(hand + 1, user.Zones.Hand.Count);
            Assert.Equal(4, mine.GetEffectivePower());
            Assert.True(mine.HasEffectiveKeyword("Flying"));
        }
        else if (parts.SecondQuote is not null && quote.StartsWith("{2}, {T}: This creature deals 1 damage", StringComparison.Ordinal))
        {
            mine.ClearSummoningSickness();
            game.Place(user, "Wastes");
            game.Place(user, "Wastes");
            var oneToughness = game.Place(table.Foe, "Llanowar Elves");
            Assert.True(await game.ActivateAsync(user, Assert.Single(mine.Abilities.OfType<IActivatedAbility>()), oneToughness));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, oneToughness.Zone);
            Assert.False(mine.IsTapped);
        }
        else if (quote == "When this creature enters or leaves the battlefield, draw a card.")
        {
            // CR 603.6a, 603.6c, 603.10a. The granted ability follows the commander's controller on both moves.
            var before = user.Zones.Library.Count;
            game.Script(table.You).QueueYesNo(false);
            game.Leave(mine, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal(before - 1, user.Zones.Library.Count);

            game.MoveOntoBattlefield(user, mine);
            await game.ResolveAsync();
            Assert.Equal(before - 2, user.Zones.Library.Count);
        }
        else if (parts.Subject == Commander)
        {
            var offer = Assert.Single(mine.Abilities.OfType<IActivatedAbility>());
            game.Place(user, "Island");
            game.Place(user, "Wastes");
            game.Place(user, "Wastes");
            if (quote.Contains("becomes a copy", StringComparison.Ordinal))
            {
                var target = game.Place(user, "Hill Giant");
                Assert.True(await game.ActivateAsync(user, offer, target));
                await game.ResolveAsync();
                Assert.Equal(target.Name, game.Services.Effects.Compute(mine).Name);
                Assert.True(game.Game.Commanders.IsCommander(mine));
            }
            else
            {
                var artifact = game.Place(user, "Ornithopter");
                var hand = user.Zones.Hand.Count;
                Assert.True(await game.ActivateAsync(user, offer));
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Graveyard, artifact.Zone);
                Assert.Equal(hand + 1, user.Zones.Hand.Count);
                Assert.Equal(1, mine.Counters.Count(CounterType.PlusOnePlusOne));
            }
        }
        else if (quote == "You have no maximum hand size")
        {
            Assert.Null(MaximumHandSize.For(user, game.Players));
            Assert.Equal(7, MaximumHandSize.For(table.Foe, game.Players));
            await game.ResolveAsync();
            while (user.Zones.Hand.Count < 10) game.Place(user, "Forest", ZoneType.Hand);
            await new SelfAttackEventGame().Cause(game, user, mine, "Whenever this creature attacks",
                () => _ => Assert.Equal(13, mine.GetEffectivePower()));
        }
        else if (parts.SecondQuote is not null && quote.StartsWith("{T}: This creature deals 1 damage", StringComparison.Ordinal))
        {
            mine.ClearSummoningSickness();
            var skills = mine.Abilities.OfType<IActivatedAbility>().ToArray();
            var before = table.Foe.LifeTotal;
            Assert.True(await game.ActivateAsync(user, skills[0], table.Foe));
            await game.ResolveAsync();
            Assert.Equal(before - 1, table.Foe.LifeTotal);
            Assert.True(mine.IsTapped);
            var wolf = game.Place(table.Foe, "Village Ironsmith");
            Fx.Untap(mine);
            Assert.True(await game.ActivateAsync(user, skills[1], wolf));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, wolf.Zone);
        }
        if (grant.IsPresentOnBattlefield) game.Leave(grant, ZoneType.Graveyard);
        Assert.DoesNotContain(Abilities(mine), ability => shouldHave.Contains(ability, StringComparer.Ordinal));
    }

    private static readonly StaticGrantFamily GroupGrants = new();
    private static readonly EnchantCreatureFamily Enchant = new();

    private static string? EnchantKind(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(line => GroupGrants.Read(card, line) is { } reading
            && StaticGrantFamily.Parse(reading.Parameters)?.Subject is "Enchanted artifact" or "Enchanted permanent")
        ? PrintedLines.Of(card).Select(line => Enchant.Read(card, line)?.Parameters)
            .FirstOrDefault(words => words is "artifact" or "artifact or creature" or "permanent") : null;

    internal static bool EnchantsNoncreature(CardEntity card) => EnchantKind(card) is not null;

    internal static async Task CastOnNoncreature(CardEntity card)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var aura = (Permanent)game.Place(game.Alice, card.Name, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Darksteel Ingot");
        var creature = game.Place(game.Bob, "Hill Giant");
        var land = game.Place(game.Alice, "Forest");
        var expected = EnchantKind(card) switch
        {
            "artifact" => new object[] { artifact },
            "artifact or creature" => [artifact, creature],
            _ => [artifact, creature, land],
        };
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(card.ManaCost));
        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, artifact));
        Assert.Equal(expected.Length, offered.Count);
        Assert.All(expected, target => Assert.Contains(target, offered));
        await game.ResolveAsync();
        Assert.Same(artifact, aura.AttachedTo);
        game.Leave(artifact, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    private static Permanent AttachAura(TestGame game, Table table, string name, Permanent bearer)
    {
        var aura = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, table.Owner,
            auraEntry: AuraEntry.AttachedTo(bearer));
        if (table.Variant == Variant.ControlChange) aura.ChangeController(table.You);
        if (table.Variant != Variant.Copy) return aura;
        var copy = Majik.Core.Tokens.TokenFactory.CreateCopies(aura, table.You, 1, game.Services.Zones,
            auraEntry: AuraEntry.AttachedTo(bearer)).Single();
        game.Leave(aura, ZoneType.Graveyard);
        return copy;
    }
}
