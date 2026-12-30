using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project item 352460973: what both bots do with "gets +N/+N / gains [keywords] until end of turn"
/// (<see cref="TurnChangePolicy"/>), in whole turns.</summary>
[Trait("Category", "Guard")]
public sealed class BotTurnChangeActivationTests
{
    private static readonly string[] Deck = [.. Enumerable.Repeat("Forest", 12)];

    private static readonly string[] Board =
        ["Steel Overseer", "Goblin Guide", "Taurean Mauler", "Honor of the Pure", "Swamp", "Swamp", "Forest", "Forest", "Forest"];

    private static TestGame Table(string card, out Permanent source)
    {
        var game = new TestGame(new TestSeat(Deck: Deck), new TestSeat(Deck: Deck));
        source = (Permanent)game.Place(game.Alice, card);
        foreach (var name in Board) game.Place(game.Alice, name);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Emrakul, the Aeons Torn", ZoneType.Hand);
        foreach (var permanent in game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()) permanent.ClearSummoningSickness();
        return game;
    }

    private static IPlayerAgent Bot(TestGame game, bool client) =>
        client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent();

    private static List<StepStateType?> Activations(TestGame game, Permanent source)
    {
        var steps = new List<StepStateType?>();
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, source)) steps.Add(game.Context().CurrentPhase);
        });
        return steps;
    }

    // A creature, an artifact, a land, an enchantment or a card in hand is worth more than a change that ends at cleanup.
    [Theory]
    [InlineData("Nantuko Husk", true)]
    [InlineData("Ravenous Intruder", true)]
    [InlineData("Akki Avalanchers", true)]
    [InlineData("Auratog", true)]
    [InlineData("Tireless Tribe", true)]
    [InlineData("Mogg Raider", true)]
    [InlineData("Dauntless Escort", true)]
    [InlineData("Nantuko Husk", false)]
    [InlineData("Ravenous Intruder", false)]
    [InlineData("Tireless Tribe", false)]
    [InlineData("Mogg Raider", false)]
    [InlineData("Dauntless Escort", false)]
    public async Task NothingIsGivenUpForAChangeThatEndsAtCleanup(string card, bool client)
    {
        using var game = Table(card, out var source);
        game.SetAgent(game.Alice, Bot(game, client));
        var steps = Activations(game, source);
        await game.RunTurnAsync(game.Alice);
        await game.RunTurnAsync(game.Bob, 3);
        steps.Should().BeEmpty();
    }

    // The mana is kept until the change matters: not in upkeep, and not on an opponent's turn without a fight.
    [Theory]
    [InlineData("Alpha Kavu")]
    [InlineData("Onyx Mage")]
    [InlineData("Glintwing Invoker")]
    public async Task ManaIsSpentOnlyInTheBotsCombat(string card)
    {
        using var game = Table(card, out var source);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        game.SetAgent(game.Alice, Bot(game, client: true));
        var steps = Activations(game, source);
        await game.RunTurnAsync(game.Alice);
        steps.Should().ContainSingle().Which.Should().BeOneOf(StepStateType.DeclareAttackers, StepStateType.DeclareBlockers);
        await game.RunTurnAsync(game.Bob, 3);
        steps.Should().ContainSingle("nothing fights on that turn");
    }

    // CR 509.1b, 702.25a: shadow and flanking do nothing once blocks are declared, so they are paid for as creatures attack.
    [Theory]
    [InlineData("Soltari Emissary", true)]
    [InlineData("Dauthi Embrace", true)]
    [InlineData("Dauthi Trapper", true)]
    [InlineData("Dauthi Trapper", false)]
    [InlineData("Jabari's Banner", true)]
    public async Task WhatActsAsBlocksAreDeclaredIsGivenToAnAttackerBeforeThem(string card, bool client)
    {
        using var game = Table(card, out var source);
        game.Place(game.Alice, "Plains");
        game.Place(game.Bob, "Hill Giant");
        // The one that gives itself shadow attacks. The others stay home, with their {T} for another attacker.
        if (card != "Soltari Emissary") game.Services.Effects.Register(AbilityEffects.Grant(source, "Defender"));
        ((Permanent)game.Place(game.Alice, "Colossal Dreadmaw")).ClearSummoningSickness();
        game.SetAgent(game.Alice, Bot(game, client));
        var steps = Activations(game, source);
        await game.RunTurnAsync(game.Alice);
        steps.Should().NotBeEmpty().And.OnlyContain(step => step == StepStateType.DeclareAttackers);
        var used = steps.Count;
        await game.RunTurnAsync(game.Bob, 3);
        steps.Should().HaveCount(used);
    }

    // CR 704.5f: -N/-N is used on the creature it kills, never on the bot's own nor on one that lives through it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AShrinkKillsTheCreatureItCanKill(bool client)
    {
        using var game = Table("Smokespew Invoker", out _);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Swamp");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var dreadmaw = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        game.SetAgent(game.Alice, Bot(game, client));
        await game.RunTurnAsync(game.Alice);
        if (client) giant.Zone.Should().Be(ZoneType.Graveyard);
        dreadmaw.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.Zones.Graveyard.GetCards().OfType<Permanent>().Should().BeEmpty();
    }

    // Every playable card: no permanent and no card in hand pays for a change that kills nothing.
    [Fact]
    [ExpectsContainedFault]
    public void NoPlayableCardPaysWithWhatItKeeps()
    {
        var judged = 0;
        var sacrifices = 0;
        var paid = new List<string>();
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            if (!row.HasRules && CardImplementation.RefusalOf(row.Name) is not null) continue;
            if (row.OracleText?.Contains("until end of turn", StringComparison.Ordinal) != true
                || row.TypeLine.Contains("Instant", StringComparison.Ordinal) || row.TypeLine.Contains("Sorcery", StringComparison.Ordinal)) continue;
            using var game = Table(row.Name, out var source);
            foreach (var ability in source.Abilities.OfType<ActivatedAbility>())
            {
                // One owner for each: a chosen sacrifice is the sacrifice policy's, everything else this one's.
                if (ability.Costs.OfType<ISacrificeChoiceCost>().Any()
                    && ability.Definition is ActivatedAbilityDef { Effect: var effect } && TurnChangeRows.Of(effect) is not null)
                {
                    sacrifices++;
                    TurnChangePolicy.Judges(ability).Should().BeFalse(row.Name);
                    game.SetTurn(game.Alice);
                    if (CreatureSacrificeActivationPolicy.WorthActivating(ability, game.Alice, game.Players) == true)
                        paid.Add($"{row.Name}: {ability.Label}");
                    continue;
                }
                if (!TurnChangePolicy.Judges(ability)) continue;
                judged++;
                var costs = ((ActivatedAbilityDef)ability.Definition!).Costs;
                if (!costs.Any(c => c is CostDef.SacrificeSelf or CostDef.Sacrifice or CostDef.Discard)) continue;
                foreach (var step in new[] { StepStateType.PreCombatMain, StepStateType.DeclareBlockers })
                {
                    game.SetTurn(game.Alice, step);
                    if (TurnChangePolicy.WorthActivating(ability, game.Context())) paid.Add($"{row.Name}: {ability.Label}");
                }
            }
        }

        judged.Should().BeGreaterThan(200);
        sacrifices.Should().BeGreaterThan(40);
        paid.Should().BeEmpty();
    }

    private static TestGame Holding(string spell, params string[] board)
    {
        var game = new TestGame(new TestSeat(Deck: Deck), new TestSeat(Deck: Deck));
        foreach (var name in board) ((Permanent)game.Place(game.Alice, name)).ClearSummoningSickness();
        game.Place(game.Alice, spell, ZoneType.Hand);
        game.SetTurn(game.Alice);
        return game;
    }

    private static bool Held(TestGame game, string spell) => game.Alice.Zones.Hand.GetCards().Any(c => c.Name == spell);

    // A protective spell is not spent with nothing to answer, nor a boost with no creature.
    [Theory]
    [InlineData("Heroic Intervention", true)]
    [InlineData("Heroic Intervention", false)]
    [InlineData("Magnify", true)]
    public async Task ATurnChangeSpellIsHeldOnAQuietBoard(string spell, bool client)
    {
        using var game = Holding(spell, "Forest", "Forest", "Forest");
        game.SetAgent(game.Alice, Bot(game, client));

        await game.RunTurnAsync(game.Alice);

        Held(game, spell).Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HeroicInterventionAnswersASweeper(bool client)
    {
        using var game = Holding("Heroic Intervention", "Hill Giant", "Forest", "Forest");
        game.SetAgent(game.Alice, Bot(game, client));
        game.SetTurn(game.Bob);
        var wrath = game.Place(game.Bob, "Day of Judgment", ZoneType.Hand);
        game.AddMana(game.Bob, "{W}{W}{C}{C}");

        (await game.CastAsync(game.Bob, wrath)).Should().BeTrue();
        await game.ResolveAsync();

        Held(game, "Heroic Intervention").Should().BeFalse();
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Hill Giant");
    }

    // CR 702.16b, 608.2b: the removal spell's target is illegal once its creature has protection from the spell's color.
    [Theory]
    [InlineData("Mother of Runes", true)]
    [InlineData("Mother of Runes", false)]
    [InlineData("Giver of Runes", true)]
    [InlineData("Giver of Runes", false)]
    public async Task AProtectionAbilityAnswersARemovalSpell(string card, bool client)
    {
        using var game = new TestGame(new TestSeat(Deck: Deck), new TestSeat(Deck: Deck));
        var source = (Permanent)game.Place(game.Alice, card);
        source.ClearSummoningSickness();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetAgent(game.Alice, Bot(game, client));
        var steps = Activations(game, source);
        game.SetTurn(game.Bob);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "{R}");

        (await game.CastAsync(game.Bob, bolt, bears)).Should().BeTrue();
        await game.ResolveAsync();

        steps.Should().ContainSingle();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Mother of Runes", true)]
    [InlineData("Mother of Runes", false)]
    [InlineData("Giver of Runes", true)]
    [InlineData("Giver of Runes", false)]
    public async Task AProtectionAbilityIsNotUsedWithNothingToAnswer(string card, bool client)
    {
        using var game = Table(card, out var source);
        game.SetAgent(game.Alice, Bot(game, client));
        var steps = Activations(game, source);

        await game.RunTurnAsync(game.Alice);
        await game.RunTurnAsync(game.Bob, 3);

        steps.Should().BeEmpty();
    }

    // Nothing on the bot's side: no group boost, no sweep that kills nothing, no haste for nobody.
    [Theory]
    [InlineData("Trumpet Blast")]
    [InlineData("Rally")]
    [InlineData("Overrun")]
    [InlineData("Burst of Speed")]
    [InlineData("Rollick of Abandon")]
    [InlineData("Hell Swarm")]
    public async Task ATurnChangeSpellIsNotCastForNobody(string spell)
    {
        foreach (var client in new[] { true, false })
        {
            using var game = Holding(spell, Mana);
            game.SetAgent(game.Alice, Bot(game, client));

            await game.RunTurnAsync(game.Alice);

            Held(game, spell).Should().BeTrue($"client: {client}");
        }
    }

    // CR 509.1h: the card is spent once it matters, on a creature in the fight and not on the largest one at home.
    [Theory]
    [InlineData("Giant Growth", StepStateType.DeclareBlockers)]
    [InlineData("Ranger's Guile", StepStateType.DeclareBlockers)]
    [InlineData("Coordinated Assault", StepStateType.DeclareBlockers)]
    [InlineData("Run Amok", StepStateType.DeclareBlockers)]
    [InlineData("Trumpet Blast", StepStateType.DeclareBlockers)]
    [InlineData("Jump", StepStateType.DeclareAttackers)]
    [InlineData("Overrun", StepStateType.PreCombatMain)]
    public async Task ABoostIsCastAtItsMoment(string spell, StepStateType moment)
    {
        foreach (var client in new[] { true, false })
        {
            using var game = Holding(spell, [.. Mana, "Hill Giant", "Craw Wurm"]);
            // The larger one stays at home.
            var home = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
            home.Tap();
            game.SetAgent(game.Alice, Bot(game, client));
            var steps = new List<StepStateType?>();
            var homeChosen = false;
            game.Services.EventBus.Subscribe<SpellCastEvent>(_ =>
            {
                steps.Add(game.Context().CurrentPhase);
                homeChosen |= game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Any(s => s.ChosenTargets.IndexOf(home) >= 0);
            });

            await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

            steps.Should().Equal([moment], $"client: {client}");
            // Two targets may take in one more than the fight has use for.
            if (spell != "Coordinated Assault") homeChosen.Should().BeFalse($"client: {client}");
        }
    }

    // CR 702.12b, 702.11b: the answer goes on the creature under threat, not on the largest one, and only where it helps.
    [Theory]
    [InlineData("Withstand Death", "Murder", "{1}{B}{B}", true)]
    [InlineData("Withstand Death", "Angelic Edict", "{4}{W}", false)]
    [InlineData("Ranger's Guile", "Swords to Plowshares", "{W}", true)]
    [InlineData("Valorous Stance", "Murder", "{1}{B}{B}", true)]
    public async Task ProtectionAnswersARemovalItStops(string spell, string removal, string mana, bool answered)
    {
        foreach (var client in new[] { true, false })
        {
            using var game = Holding(spell, [.. Mana, "Craw Wurm"]);
            var threatened = game.Place(game.Alice, "Hill Giant");
            game.SetAgent(game.Alice, Bot(game, client));
            game.SetTurn(game.Bob);
            var card = game.Place(game.Bob, removal, ZoneType.Hand);
            game.AddMana(game.Bob, mana);

            (await game.CastAsync(game.Bob, card, threatened)).Should().BeTrue();
            await game.ResolveAsync();

            Held(game, spell).Should().Be(!answered, $"client: {client}");
            (threatened.Zone == ZoneType.Battlefield).Should().Be(answered, $"client: {client}");
        }
    }

    private static readonly string[] Mana =
        ["Forest", "Forest", "Forest", "Mountain", "Mountain", "Plains", "Plains", "Swamp", "Swamp", "Island"];
}
