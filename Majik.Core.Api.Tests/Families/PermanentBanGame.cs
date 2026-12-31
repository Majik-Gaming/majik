using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class PermanentBanGame
{
    internal static bool IsAuraBan(string line) => line.StartsWith("Enchanted ", StringComparison.Ordinal)
        && line.Contains(" activated abilities can't be activated", StringComparison.Ordinal);

    internal static string? AuraLine(CardEntity card) =>
        PrintedLines.Of(card).Select(line => line.Text).FirstOrDefault(IsAuraBan);

    internal static bool IsDetain(string line) => line.StartsWith("Detain ", StringComparison.Ordinal)
        || line.Contains(", detain ", StringComparison.Ordinal) || line.Contains(": Detain ", StringComparison.Ordinal);

    internal static async Task PlayAura(string name, string text, Variant variant, bool omitLine = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        using var scope = game.Game.EnterScope();
        var host = Druid(game, table.Foe, text.StartsWith("Enchanted artifact ", StringComparison.Ordinal));
        var aura = (Permanent)game.Place(table.You, name, ZoneType.Hand);
        var other = Druid(game, game.Players[^1], text.StartsWith("Enchanted artifact ", StringComparison.Ordinal));
        var actsAtInstantSpeed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Any(line => line.Text == "Flash");
        game.SetTurn(actsAtInstantSpeed ? table.Foe : table.You, actsAtInstantSpeed ? StepStateType.Upkeep : StepStateType.PreCombatMain);
        KeywordLines.Give(game, table.You, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        Assert.True(await game.CastAsync(table.You, aura, host), CardImplementation.RefusalOf(aura)?.Reason);
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(aura));
        CheckAura(game, host, text);
        AssertFree(game, other);

        aura.AttachTo(other);
        AssertFree(game, host);
        CheckAura(game, other, text);
        game.Leave(aura, ZoneType.Graveyard);
        AssertFree(game, other);
    }

    internal static Task VerifyAura(TestGame game, Permanent source, string text)
    {
        var foe = game.Players.First(player => player != source.Controller);
        var host = Druid(game, foe, text.StartsWith("Enchanted artifact ", StringComparison.Ordinal));
        source.AttachTo(host);
        CheckAura(game, host, text);
        return Task.CompletedTask;
    }

    internal static async Task PlayCopiedAura(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = AuraLine(row)!;
        var first = Druid(game, game.Bob);
        var second = Druid(game, game.Players[^1]);
        var free = Druid(game, game.Bob);
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(row.ManaCost));
        Assert.True(await game.CastAsync(game.Alice, aura, first));
        await game.ResolveAsync();

        game.Script(game.Alice).QueueFromPile(second);
        var copy = await DeckCardBehaviour.BuildContextAurasInAGameTests.CopyToken(game, aura);
        Assert.Same(second, copy.AttachedTo);
        CheckAura(game, first, line);
        CheckAura(game, second, line);
        AssertFree(game, free);

        game.Leave(copy, ZoneType.Exile); // CR 707.2, 611.3b
        CheckAura(game, first, line);
        AssertFree(game, second);
        AssertFree(game, free);
    }

    private static void CheckAura(TestGame game, Permanent host, string text)
    {
        var attack = text.Contains("can't attack", StringComparison.Ordinal);
        var block = attack || text.Contains("can't block", StringComparison.Ordinal);
        AssertBan(game, host, attack, block,
            stopsMana: !text.EndsWith("unless they're mana abilities.", StringComparison.Ordinal));
        Assert.Equal(text.Contains("crew Vehicles", StringComparison.Ordinal), game.Services.Effects.CantCrew(host));
        Assert.Equal(text.Contains("doesn't untap", StringComparison.Ordinal), game.Services.Effects.PreventsUntapDuringStep(host));
        if (text.Contains("gets -1/-1", StringComparison.Ordinal))
            Assert.Equal((-1, 1), (host.GetEffectivePower(), host.GetEffectiveToughness()));
    }

    internal static async Task PlayDetain(string name, string line, Variant variant, int seats = 2)
    {
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
        var table = Table.Of(game);
        using var scope = game.Game.EnterScope();
        game.SetTurn(table.You);
        var own = Druid(game, table.You);
        var opponents = game.Players.Where(player => player != table.You).ToArray();
        var targets = opponents.Select(foe => Druid(game, foe)).Append(Druid(game, opponents[0])).ToArray();
        var wide = line.Contains("detain each ", StringComparison.Ordinal);
        var spell = line.StartsWith("Detain ", StringComparison.Ordinal);
        Creature? token = null;
        if (wide)
        {
            token = new Creature("Soldier", "", 1, 1);
            token.MarkAsToken();
            game.Place(opponents[^1], token);
            Assert.True(token.IsPresentOnBattlefield);
        }
        var expected = wide ? targets : targets.Take(line.Contains("up to two", StringComparison.Ordinal) ? 2 : 1).ToArray();
        Permanent? atLimit = wide ? (Permanent)game.Place(opponents[0], "Hill Giant") : null;
        Permanent? costly = wide ? (Permanent)game.Place(opponents[0], "Baneslayer Angel") : null;
        Permanent? land = wide ? (Permanent)game.Place(opponents[0], "Forest") : null;
        var actions = game.Record<KeywordActionEvent>();
        game.Script(table.You).OtherTargets = request => expected.Where(request.LegalCandidates.Contains).Cast<object>().ToArray();
        var before = table.You.Zones.Hand.CardsView.Count;

        ICard source;
        if (spell)
        {
            source = game.Place(table.You, name, ZoneType.Hand);
            KeywordLines.Give(game, table.You, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
            Assert.True(await game.CastAsync(table.You, source));
        }
        else
        {
            var permanent = line.StartsWith("When ", StringComparison.Ordinal) && line.Contains(" enters,", StringComparison.Ordinal)
                ? (Permanent)game.Enter(table.You, name)
                : table.Put(name);
            source = permanent;
            if (line.Contains(": Detain ", StringComparison.Ordinal))
            {
                var ability = Assert.Single(permanent.Abilities.OfType<ActivatedAbility>(), a =>
                    a.Definition is ActivatedAbilityDef { Effect: EffectDef.KeywordAction { Action: KeywordActionKind.Detain } });
                KeywordLines.Give(game, table.You, KeywordLines.Mana(line[..line.IndexOf(':')]));
                Assert.True(await game.ActivateAsync(table.You, ability));
            }
            else await FireTrigger(game, table, line, permanent);
        }

        await game.ResolveAsync();
        var detained = Assert.Single(actions, action => action.Action == KeywordActionFamilies.Detain).Objects;
        Assert.Equal(expected.Length + (wide ? 2 : 0), detained.Count);
        Assert.All(expected, target => Assert.Contains(target, detained));
        if (token is not null) Assert.Contains(token, detained);
        if (atLimit is not null) Assert.Contains(atLimit, detained);
        foreach (var target in expected)
            AssertBan(game, target, attack: true, block: true, stopsMana: true);
        foreach (var free in targets.Except(expected).Append(own))
            AssertFree(game, free);
        if (costly is not null) Assert.False(game.Services.Effects.HasActivationRestriction(costly));
        if (land is not null) Assert.True(Assert.Single(land.Abilities.OfType<IManaAbility>()).CanActivate());
        if (wide) AssertFree(game, Druid(game, opponents[0]));
        if (spell && PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Any(p => p.Text == "Draw a card."))
            Assert.Equal(before + 1, table.You.Zones.Hand.CardsView.Count);

        if (source is Permanent { IsPresentOnBattlefield: true }) game.Leave(source, ZoneType.Graveyard);
        LiveAttack.End(table.You);
        await game.RunTurnAsync(table.Foe, turn: 2);
        foreach (var target in expected)
            AssertBan(game, target, attack: true, block: true, stopsMana: true);
        await game.RunTurnAsync(table.You, turn: 3);
        foreach (var target in expected) AssertFree(game, target);
    }

    internal static async Task PlayTriggerFixture(TestGame game, string line, TriggeredAbilityDef? frame,
        bool sourceLeaves = false)
    {
        using var scope = game.Game.EnterScope();
        var table = Table.Of(game);
        var one = Druid(game, table.Foe);
        var two = Druid(game, table.Foe);
        var own = Druid(game, table.You);
        var definition = CardDefinition.Creature("Fixture Source", "", 4, 4);
        if (frame is not null) definition.WithAbility(frame);
        var built = DefinitionBuild.Build(definition.Build(), table.You);
        game.Script(table.You).OtherTargets = request => new object[] { one, two }
            .Where(request.LegalCandidates.Contains).Take(request.MaxTargets).ToArray();
        var source = (Permanent)game.Enter(table.You, built);
        await FireTrigger(game, table, line, source);
        if (sourceLeaves) game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        AssertBan(game, one, attack: true, block: true, stopsMana: true);
        if (line.Contains("up to two", StringComparison.Ordinal) || line.Contains("detain each ", StringComparison.Ordinal))
            AssertBan(game, two, attack: true, block: true, stopsMana: true);
        else
            AssertFree(game, two);
        AssertFree(game, own);
    }

    private static Task FireTrigger(TestGame game, Table table, string line, Permanent source)
    {
        if (line.StartsWith("At the beginning of your upkeep", StringComparison.Ordinal))
            return game.BeginStepAsync(StepStateType.Upkeep);
        if (line.Contains(" attacks,", StringComparison.Ordinal))
        {
            var combat = LiveAttack.Declare(table.You, table.Foe, source);
            game.Services.EventBus.Publish(new CreatureAttacksEvent(source, table.Foe));
            LiveAttack.Announce(combat);
        }
        return Task.CompletedTask;
    }

    internal static Permanent Druid(TestGame game, Player player, bool artifact = false)
    {
        var druid = (Permanent)game.Place(player, "Devoted Druid");
        druid.ClearSummoningSickness();
        if (artifact) game.Services.Effects.Register(TypeEffects.AddType(druid, CardType.Artifact));
        return druid;
    }

    private static void AssertFree(TestGame game, Permanent host) =>
        AssertBan(game, host, attack: false, block: false, stopsMana: false, stopsAbility: false);

    internal static void AssertBan(TestGame game, Permanent host, bool attack, bool block, bool stopsMana, bool stopsAbility = true)
    {
        var effects = game.Services.Effects;
        Assert.Equal(attack, effects.HasRestriction(host, CombatRestriction.CannotAttack));
        Assert.Equal(block, effects.HasRestriction(host, CombatRestriction.CannotBlock));
        var ordinary = Assert.Single(host.Abilities.OfType<IActivatedAbility>(), ability => ability is not IManaAbility);
        Assert.Equal(stopsAbility, ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(ordinary));
        var mana = Assert.Single(host.Abilities.OfType<IManaAbility>());
        Assert.Equal(stopsMana, ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana));
    }
}
