using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[OwnCardRows("Use what the quoted ability does on the tokens that a spell or trigger actually made.")]
public sealed class QuotedTokenReleaseInAGameTests
{
    private const string Sacrifice = "\"Sacrifice this token: Add {C}.\"";

    public static TheoryData<string> Cards()
    {
        return new(CardFilter.Current.OfOrFirst(GeneratedCardInventory.Entries.Where(entry =>
            EmbeddedCardRepository.Shared.GetByName(entry.Name)?.OracleText?.Contains(Sacrifice, StringComparison.Ordinal) == true
            && (entry.Declaration.Faces[0].Spell?.Effect is EffectDef.CreateCreatureTokens
                || entry.Declaration.Faces[0].Spell?.Effect is EffectDef.Instructions sequence
                    && sequence.Steps.Any(step => step is EffectDef.CreateCreatureTokens)
                || entry.Declaration.Faces[0].Abilities.OfType<TriggeredAbilityDef>().Any(ability =>
                    ability.When is TriggerDef.EntersSelf or TriggerDef.DiesSelf or TriggerDef.SelfCast
                    && ability.Effect is EffectDef.CreateCreatureTokens))
            && CardImplementation.IsPlayable(entry.Name, out _)).Select(entry => entry.Name), name => name));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ThePrintedBatchCanPayForASpellImmediately(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(row), line => line.Text.Contains(Sacrifice, StringComparison.Ordinal));
        var create = line.Text.IndexOf("create ", StringComparison.OrdinalIgnoreCase);
        var expected = QuotedTokenEvidence.Read("create" + line.Text[(create + "create".Length)..])!;
        foreach (var seats in new[] { 2, 4 })
        foreach (var doubled in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            if (doubled) game.Place(you, "Parallel Lives");

            var card = SpellLines.InHandWithItsMana(game, row);
            if (card.Definition?.Faces[0].Spell is { Targets.Count: > 0 })
            {
                game.Place(game.Bob, "Wall of Stone");
                game.Script(you).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
            }
            Assert.True(await game.CastAsync(you, card));
            await game.ResolveAsync();
            if (line.Text.StartsWith("When this creature dies,", StringComparison.Ordinal))
            {
                Assert.Empty(Tokens(game));
                game.Leave(card, ZoneType.Graveyard);
                await game.ResolveAsync();
            }

            var made = Tokens(game);
            expected.Check(you, made, expected.Token.Count * (doubled ? 2 : 1));
            var payer = made[0];
            payer.Tap();
            var mana = Assert.Single(payer.EffectiveAbilities.OfType<ManaAbility>(), ability => !ability.TapsAsCost);
            game.SetTurn(game.Bob);
            Assert.False(await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(payer, mana)));
            Assert.True(payer.IsPresentOnBattlefield);
            Assert.True(game.Bob.ManaPool.IsEmpty);

            game.SetTurn(you);
            game.Script(you).QueueMana(request => request.AnswerFrom([payer]));
            var spell = await ScenarioKit.Cast(game, you, "Grizzly Bears", "G");
            await game.ResolveAsync();

            Assert.Equal(ZoneType.Battlefield, spell.Zone);
            Assert.False(payer.IsPresentOnBattlefield);
            Assert.All(made.Skip(1), token => Assert.True(token.IsPresentOnBattlefield));
            Assert.All(game.Players, player => Assert.True(player.ManaPool.IsEmpty));
        }
    }

    private static Permanent[] Tokens(TestGame game) => game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
        .Where(card => card.IsToken).ToArray();

    public static TheoryData<string> TriggeredTokenCards() => new(CardFilter.Current.OfOrFirst(
        GeneratedCardInventory.Entries.Select(entry => entry.Name)
            .Where(name => QuotedTrigger(EmbeddedCardRepository.Shared.GetByName(name)!) is not null), name => name));

    private static QuotedTokenEvidence? QuotedTrigger(CardEntity row)
    {
        foreach (var line in PrintedLines.Of(row))
        {
            var at = line.Text.IndexOf("create ", StringComparison.Ordinal);
            if (at < 0) continue;
            var words = line.Text[at..].Replace("create X ", "create two ", StringComparison.Ordinal);
            if (QuotedTokenEvidence.Read(words) is { } evidence && (evidence.Quote.EndsWith(" attacks, surveil 1.", StringComparison.Ordinal)
                || evidence.Quote == "Whenever this token becomes tapped, it deals 1 damage to target player."))
                return evidence;
        }
        return null;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(TriggeredTokenCards))]
    public async Task TheQuotedTriggerBelongsToTheTokenThatAttacks(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var evidence = QuotedTrigger(row)!;
        var attacks = evidence.Quote.EndsWith(" attacks, surveil 1.", StringComparison.Ordinal);
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var source = (Permanent)game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, ManaCost.Parse(row.ManaCost!).WithX(2).ToBraceString());
            if (!attacks) game.Script(you).QueueX(2);
            Assert.True(await game.CastAsync(you, source));
            Assert.True(you.ManaPool.IsEmpty);
            await game.ResolveAsync();
            var tokens = Tokens(game);
            evidence.Check(you, tokens, evidence.Token.Count);
            var token = tokens[0];
            var damage = game.Record<DamageDealtEvent>();
            var looks = game.Record<KeywordActionEvent>();
            source.ClearSummoningSickness();
            token.ClearSummoningSickness();
            var victim = game.Players[^1];
            game.Script(you).QueueTargets([you]);
            game.Script(you).QueueAttackers(new CombatPlan([new(source, victim), new(token, victim)]));
            await game.RunTurnAsync(you);

            if (attacks)
            {
                var look = Assert.Single(looks, action => action.Action.Equals("Surveil", StringComparison.OrdinalIgnoreCase));
                Assert.Same(you, look.Player);
                Assert.Equal(1, look.Amount);
            }
            else
            {
                var hit = Assert.Single(damage, hit => hit.TargetPlayer == you);
                Assert.Same(token, hit.SourceCard);
                Assert.Equal(1, hit.Amount);
                Assert.False(tokens[1].IsTapped);
            }
        }
    }
}
