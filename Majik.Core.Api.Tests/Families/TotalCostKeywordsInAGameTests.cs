using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class TotalCostKeywordsInAGameTests
{
    [Theory]
    [ProvesKeywordMechanism(KeywordEnforcement.TotalCostPayment, "Reverse Engineer", "Improvise")]
    [InlineData("Island", "Island", true)]
    [InlineData("Seat of the Synod", "Forest", false)]
    [InlineData("Seat of the Synod", "Island", false)]
    public async Task ReverseEngineer_OnlyOffersDistinctPayersForGenericAndBlue(
        string firstLand, string secondLand, bool payable)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var card = PutDefinition(game, "Reverse Engineer");
        game.Place(caster, firstLand);
        game.Place(caster, secondLand);
        var count = firstLand == "Seat of the Synod" && secondLand == "Island" ? 2 : 3;
        var artifacts = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(caster, "Ornithopter")).ToArray();

        KeywordLines.Offer(game, caster).CastableCardIds.Contains(card.InstanceId).Should().Be(payable);
        if (!payable)
        {
            artifacts.Should().OnlyContain(artifact => !artifact.IsTapped);
            return;
        }

        for (var i = 0; i < 3; i++) game.Place(caster, "Forest", ZoneType.Library);
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(artifacts);
            return options;
        });
        (await game.CastAsync(caster, card)).Should().BeTrue();
        artifacts.Should().OnlyContain(artifact => artifact.IsTapped);
        await game.ResolveAsync();
        caster.Zones.Hand.GetCards().Should().HaveCount(3);
    }

    [Theory]
    [ProvesKeywordMechanism(KeywordEnforcement.TotalCostPayment, "Out of Bounds", "Assist")]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task OutOfBounds_OneHelperMakesManaFirst_AndMayDecline(int seats, bool contributes)
    {
        using var game = Table.New(atLeast: seats, deck: ScenarioKit.Library);
        var caster = game.Alice;
        var helper = game.Players[^1];
        var card = PutDefinition(game, "Out of Bounds");
        var casterLand = (Permanent)game.Place(caster, "Island");
        var helperLands = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(helper, "Forest")).ToArray();
        var target = await TargetSpellAsync(game, game.Bob);
        var casterAgent = new PaymentAgent(game.Script(caster), helper);
        game.SetAgent(caster, casterAgent);
        var helperAgent = new PaymentAgent(game.Script(helper), null);
        helperAgent.Numbers.Enqueue(3); // CR 702.132a: make mana before the caster.
        helperAgent.Numbers.Enqueue(contributes ? 3 : 0);
        game.SetAgent(helper, helperAgent);
        game.Script(helper).QueueMana(request =>
        {
            casterLand.IsTapped.Should().BeFalse();
            return request.AnswerFrom(helperLands);
        });
        game.Script(caster).QueueMana(request =>
        {
            helperLands.Should().OnlyContain(land => land.IsTapped);
            return request.AnswerFrom([casterLand]);
        });

        KeywordLines.Offer(game, caster).CastableCardIds.Should().Contain(card.InstanceId);
        (await game.CastAsync(caster, card, target)).Should().Be(contributes);
        casterLand.IsTapped.Should().Be(contributes);
        helperLands.All(land => land.IsTapped).Should().Be(contributes);
        helper.ManaPool.IsEmpty.Should().BeTrue();
        if (!contributes)
        {
            card.Zone.Should().Be(ZoneType.Hand);
            game.Services.Stack.GetAll().Should().Contain(target);
            return;
        }

        var spell = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;
        spell.TotalManaSpentThisCast.Should().Be(4);
        await game.ResolveAsync();
        target.Card.Zone.Should().Be(ZoneType.Graveyard);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.TotalCostPayment, "Gurmag Angler", "Delve")]
    public async Task GurmagAngler_ExilesOnlyTheSixCardsTheCasterPicks()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var card = game.Place(caster, "Gurmag Angler", ZoneType.Hand);
        game.AddMana(caster, "{B}");
        var fuel = Enumerable.Range(0, 5).Select(_ => game.Place(caster, "Forest", ZoneType.Graveyard)).ToList();
        KeywordLines.Offer(game, caster).CastableCardIds.Should().NotContain(card.InstanceId);
        fuel.Add(game.Place(caster, "Forest", ZoneType.Graveyard));
        var chosen = fuel.ToArray();
        var kept = game.Place(caster, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(fuel.Append(kept));
            return chosen;
        });
        KeywordLines.Offer(game, caster).CastableCardIds.Should().Contain(card.InstanceId);
        (await game.CastAsync(caster, card)).Should().BeTrue();
        chosen.Should().OnlyContain(paid => paid.Zone == ZoneType.Exile);
        kept.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static ICard PutDefinition(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(row);
        generated.Card.Should().NotBeNull(string.Join("; ", generated.Refusals));
        return game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
    }

    internal static async Task PlayFixtureAsync(LineReading reading, Scene scene, bool omitLine, string name,
        WholeLineFamily reader)
    {
        var keywords = reading.Parameters.Split(';');
        var cost = ManaCost.Zero.AddGenericCost(keywords.Length);
        var definition = CardDefinition.Creature(name, cost.ToBraceString(), 2, 2);
        if (!omitLine)
            foreach (var ability in reader.Define(reading)!.Value)
                definition.WithAbility(ability);
        var card = scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You), ZoneType.Hand);
        await PlayCardAsync(scene.Game, Table.Of(scene.Game), card, cost, keywords, omitLine);
        if (!omitLine) await scene.Game.ResolveAsync();
    }

    internal static async Task PlayCardAsync(TestGame game, Table table, ICard card, ManaCost cost,
        IReadOnlyList<string> keywords, bool omitLine)
    {
        var caster = card.Controller!;
        var plain = cost.WithX(1).HybridResolutions()[0];
        var rest = plain.WithGeneric(plain.Generic - keywords.Count);
        var spellDefinition = game.Context(caster).SpellDefinitions?.Invoke(card, caster);
        if (spellDefinition?.Effect is EffectDef.CounterSpell)
            await TargetSpellAsync(game, table.Foe);
        game.Place(table.Foe, "Hill Giant");
        game.Place(table.Foe, "Ornithopter");
        game.Place(table.Foe, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(caster, "Grizzly Bears", ZoneType.Graveyard);
        var payments = new Dictionary<string, ICard>(StringComparer.Ordinal);
        if (keywords.Contains("delve"))
            payments.Add("Delve", game.Place(caster, "Forest", ZoneType.Graveyard));
        if (keywords.Contains("improvise"))
            payments.Add("Improvise", table.Arrive("Bonesplitter"));
        if (keywords.Contains("convoke"))
            payments.Add("Convoke", table.Arrive("Savannah Lions"));
        var helper = keywords.Contains("assist") ? table.Foe : null;
        if (helper is not null)
        {
            game.AddMana(helper, "{1}");
            var volunteer = new PaymentAgent(game.Script(helper), null);
            volunteer.Numbers.Enqueue(1);
            game.SetAgent(helper, volunteer);
        }
        if (omitLine)
            foreach (var marker in card.Abilities.OfType<KeywordAbility>()
                .Where(marker => keywords.Contains(marker.Keyword.ToLowerInvariant())).ToArray())
                card.RemoveAbility(marker);
        KeywordLines.Give(game, caster, rest.ToBraceString());
        var agent = new PaymentAgent(game.Script(caster), helper, payments);
        game.SetAgent(caster, agent);
        (await game.CastAsync(caster, card)).Should().BeTrue();
        game.SetAgent(caster, game.Script(caster));
        game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card);
        caster.ManaPool.IsEmpty.Should().BeTrue();
        if (helper is not null) helper.ManaPool.IsEmpty.Should().BeTrue();
        foreach (var (keyword, payer) in payments)
        {
            if (keyword == "Delve") payer.Zone.Should().Be(ZoneType.Exile);
            else ((Permanent)payer).IsTapped.Should().BeTrue();
        }
        if (table.Variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            var original = game.Services.Stack.GetAll().OfType<Spell>().Single(s => s.Card == card);
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, table.Foe);
            game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.IsCopy);
        }
    }

    private static async Task<Spell> TargetSpellAsync(TestGame game, Player player)
    {
        var opt = game.Place(player, "Opt", ZoneType.Hand);
        game.AddMana(player, "{U}");
        (await game.CastAsync(player, opt)).Should().BeTrue();
        return game.Services.Stack.GetAll().OfType<Spell>().Single(spell => spell.Card == opt);
    }

    private sealed class PaymentAgent(ScriptedAgent script, Player? helper,
        IReadOnlyDictionary<string, ICard>? payers = null) : StubAgent, IPlayerAgent
    {
        internal Queue<int> Numbers { get; } = new();

        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct = default) =>
            Task.FromResult(Numbers.TryDequeue(out var number) ? number : context.SuggestedActivationX ?? 1);

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct)
        {
            if (request.Candidates.FirstOrDefault() is Player)
                return Task.FromResult<IReadOnlyList<object>>(helper is not null && request.Candidates.Contains(helper) ? [helper] : []);
            return request.PaysPartOfTotal?.Kind.Keyword is { } keyword && payers?.TryGetValue(keyword, out var payer) == true
                ? Task.FromResult<IReadOnlyList<object>>([payer])
                : script.ChooseAsync(context, request, ct);
        }

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([.. request.LegalCandidates.Take(request.MinTargets)]);

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext context, PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
