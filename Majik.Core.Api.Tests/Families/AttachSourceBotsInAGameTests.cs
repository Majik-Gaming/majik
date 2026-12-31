using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachSourceBotsInAGameTests
{
    private static IPlayerAgent Bot(TestGame game, bool desktop) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 37, Strategy: "heuristic"))
        : new HeuristicBotAgent();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotMovesToTheStrongerCreatureBeforeCombatAndDoesNotMoveBack(bool desktop)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, desktop));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var cell = (Permanent)game.Place(game.Alice, "Stasis Cell");
        cell.AttachTo(bears);
        var activations = game.Record<AbilityActivatedEvent>();
        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(game.Alice, "3U");
        await game.ResolveAsync();
        Assert.Empty(activations);

        game.SetTurn(game.Alice, turn: 3);
        game.AddMana(game.Alice, "6UU");
        await game.ResolveAsync();
        Assert.Same(wurm, cell.AttachedTo);
        game.Place(game.Bob, "Runeclaw Bear");
        game.AddMana(game.Alice, "3U");
        await game.ResolveAsync();
        Assert.Same(wurm, cell.AttachedTo);
        Assert.Single(activations);
    }

    // A creature that never untaps is worth most when it is the one that hits hardest; a wall of the same size is not.
    [Theory]
    [InlineData(false, "Indomitable Ancients")]
    [InlineData(false, "Wall of Stone")]
    [InlineData(true, "Indomitable Ancients")]
    [InlineData(true, "Wall of Stone")]
    public async Task TheBotHoldsDownTheHardestHitterAndKeepsItThere(bool desktop, string wall)
    {
        using var game = new TestGame(carol: new());
        game.SetAgent(game.Alice, Bot(game, desktop));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, wall);
        var angel = (Permanent)game.Place(game.Carol, "Serra Angel");
        game.Place(game.Alice, "Craw Wurm");
        var cell = (Permanent)game.Place(game.Alice, "Stasis Cell");
        cell.AttachTo(bears);
        var activations = game.Record<AbilityActivatedEvent>();
        for (var turn = 1; turn <= 10; turn += 3)
        {
            game.SetTurn(game.Alice, turn: turn);
            game.AddMana(game.Alice, "9UUU");
            await game.ResolveAsync();
        }

        Assert.Same(angel, cell.AttachedTo);
        Assert.Single(activations);
    }

    [Theory]
    [InlineData(false, "Forest")]
    [InlineData(false, "Naturalize")]
    [InlineData(true, "Forest")]
    [InlineData(true, "Naturalize")]
    public async Task TheBotChoosesTheStrongerBearerAndDeclinesADowngrade(bool desktop, string hidden)
    {
        using var game = TableWithAttachments();
        game.SetAgent(game.Alice, Bot(game, desktop));
        game.Place(game.Bob, hidden, ZoneType.Hand);

        var small = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var large = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var bat = (Permanent)await game.EnterAsync(game.Alice, "Baseball Bat");
        await game.ResolveAsync();
        Assert.Same(large, bat.AttachedTo);
        Assert.Empty(small.Attachments);

        var blade = (Permanent)game.Place(game.Alice, "Hero's Blade");
        blade.AttachTo(large);
        var stamp = blade.Timestamp;
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Isamaru, Hound of Konda");
        await game.ResolveAsync();

        Assert.Same(large, blade.AttachedTo);
        Assert.Equal(stamp, blade.Timestamp);
        Assert.Empty(entrant.Attachments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWeakeningAuraGoesToTheMoreThreateningOpponentCreature(bool desktop)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, desktop));
        var aura = (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Weakening Aura", "")
            .WithSubtype(CardSubtype.Aura).WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
                new LayerPart.PtModify(PtFormula.Of(-1, -1)))))
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Creature)),
                new EffectDef.AttachSource("this Aura", new Affected.TriggeringPermanent("it"))) { Optional = true })
            .Build(), game.Alice);
        var weak = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, aura);
        aura.AttachTo(weak);

        var strong = (Permanent)await game.EnterAsync(game.Bob, "Craw Wurm");
        await game.ResolveAsync();
        Assert.Same(strong, aura.AttachedTo);
        Assert.Equal(5, strong.GetEffectivePower());

        await game.EnterAsync(game.Alice, "Colossal Dreadmaw");
        await game.EnterAsync(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Same(strong, aura.AttachedTo);
    }

    // CR 603.2, 701.21a. The dragon would be the best bearer, but it is sacrificed when an ability targets it.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NoBotPaysToEquipBesideACreatureLostWhenItIsTargeted(bool desktop, bool worn)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, desktop));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var dragon = (Permanent)game.Place(game.Alice, "Phantasmal Dragon");
        var scimitar = (Permanent)game.Place(game.Alice, "Leonin Scimitar");
        if (worn) scimitar.AttachTo(bears);
        var spends = game.Record<AbilityActivatedEvent>();
        for (var turn = 1; turn <= 5; turn += 2)
        {
            game.SetTurn(game.Alice, turn: turn);
            game.AddMana(game.Alice, "4");
            await game.ResolveAsync();
        }
        Assert.Same(bears, scimitar.AttachedTo);
        Assert.True(dragon.IsPresentOnBattlefield);
        Assert.Equal(worn ? 0 : 1, spends.Count);

        var bat = (Permanent)await game.EnterAsync(game.Alice, "Baseball Bat");
        await game.ResolveAsync();
        Assert.Same(bears, bat.AttachedTo);
        Assert.True(dragon.IsPresentOnBattlefield);
    }

    // The entry trigger of the Rig has no target, so the dragon can wear it, and keeps it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACreatureLostWhenTargetedCanBeGivenAnEquipmentThatDoesNotTarget(bool desktop)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, desktop));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var rig = (Permanent)game.Place(game.Alice, "Stormrider Rig");
        rig.AttachTo(bears);
        var spends = game.Record<AbilityActivatedEvent>();
        var dragon = (Permanent)await game.EnterAsync(game.Alice, "Phantasmal Dragon");
        await game.ResolveAsync();
        game.SetTurn(game.Alice, turn: 3);
        game.AddMana(game.Alice, "4");
        await game.ResolveAsync();
        Assert.Same(dragon, rig.AttachedTo);
        Assert.True(dragon.IsPresentOnBattlefield);
        Assert.Empty(spends);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EquipAndItsTriggerAgreeOnTheBearerAcrossTurns(bool desktop, bool mandatory)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, desktop));
        var original = (Permanent)game.Place(game.Alice, "Hill Giant");
        var equipment = (Permanent)game.Place(game.Alice, mandatory ? "Ronin Warclub" : "Stormrider Rig");
        equipment.AttachTo(original);
        var spends = game.Record<AbilityActivatedEvent>();
        game.SetTurn(game.Bob, turn: 2);

        var weak = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Same(mandatory ? weak : original, equipment.AttachedTo);
        Assert.Empty(spends);

        game.SetTurn(game.Alice, turn: 3);
        game.AddMana(game.Alice, "10");
        await game.ResolveAsync();
        Assert.Same(original, equipment.AttachedTo);
        Assert.Equal(mandatory ? 1 : 0, spends.Count);

        game.SetTurn(game.Bob, turn: 4);
        var strong = (Permanent)await game.EnterAsync(game.Alice, "Craw Wurm");
        await game.ResolveAsync();
        Assert.Same(strong, equipment.AttachedTo);

        game.SetTurn(game.Alice, turn: 5);
        game.AddMana(game.Alice, "10");
        await game.ResolveAsync();
        Assert.Same(strong, equipment.AttachedTo);
        Assert.Equal(mandatory ? 1 : 0, spends.Count);

        var equal = (Permanent)await game.EnterAsync(game.Alice, "Craw Wurm");
        equal.HasSummoningSickness = strong.HasSummoningSickness;
        await game.ResolveAsync();
        Assert.Same(mandatory ? equal : strong, equipment.AttachedTo);
        Assert.Equal(mandatory ? 1 : 0, spends.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsDeclineToGiveTheOpponentAnAttachment(bool desktop)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, desktop));
        game.SetTurn(game.Bob);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attachments = new[] { "Cloak and Dagger", "Obsidian Battle-Axe", "Shielded by Faith" }
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        foreach (var attachment in attachments) attachment.AttachTo(host);

        var entrant = (Permanent)await game.EnterAsync(game.Bob, "Universal Automaton");
        await game.ResolveAsync();

        Assert.Empty(entrant.Attachments);
        Assert.All(attachments, attachment => Assert.Same(host, attachment.AttachedTo));
    }

    [Fact]
    public async Task ThreeAttachmentsAreCastInASeededFourSeatGame()
    {
        const int seed = 37;
        var lands = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        using var game = new TestGame(lands, lands, lands, seed, dave: lands, playersGame: true);
        var cards = new[]
        {
            game.Place(game.Alice, "Baseball Bat", ZoneType.Hand),
            game.Place(game.Bob, "Bramble Armor", ZoneType.Hand),
            game.Place(game.Carol, "Hero's Blade", ZoneType.Hand),
        };
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Forest", "Forest", "Plains", "Plains" }) game.Place(seat, land);
            game.Place(seat, "Grizzly Bears");
        }

        using var faults = EngineDiagnostics.Collect();
        var casts = game.Record<SpellCastEvent>();
        var gameEnd = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 8).WaitAsync(HangGuard.Bound);
        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.Equal(4, gameEnd.Standing.Rows.Count);
        Assert.Empty(faults.Faults);
    }

    private static TestGame TableWithAttachments()
    {
        var definitions = new[] { "Baseball Bat", "Hero's Blade" }.ToDictionary(name => name, name =>
            DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!).Card!.Definition);
        return new TestGame(carol: new(), dave: new(), seed: 37, definitions: definitions);
    }
}
