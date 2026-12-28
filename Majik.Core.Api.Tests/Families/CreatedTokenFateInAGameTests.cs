using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    [Fact]
    public async Task AttackingTokensStillHaveTheirDelayedInstruction()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
        using var game = new TestGame(seat, seat);
        var attacker = new Creature("Fixture Attacker", "", 1, 1);
        var tokens = new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 4, 3,
            Seq<ManaColor>.Empty, Seq.Of(CardSubtype.Illusion), Seq.Of("Flying"))
        {
            TappedAndAttacking = true,
            Fate = new(TokenFateAction.Exile, TokenFateTiming.NextEndStep, TokenFateReference.ThatToken),
        };
        var frame = new TriggeredAbilityDef(new TriggerDef.AttacksSelf(), tokens);
        attacker.AddAbility(frame.Build(attacker, game.Alice));
        game.Place(game.Alice, attacker);
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.SetTurn(game.Alice);
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        var arrival = Assert.Single(moves.Where(move => move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } }));
        Assert.Contains(moves, move => move.Card == arrival.Card && move.ToZone == ZoneType.Exile);
    }

    internal const string Stargazer = "U.S.S. Stargazer, Here and There";
    internal const string StargazerToken = "create a tapped and attacking 4/3 colorless Spacecraft Illusion artifact creature token with flying. Exile that token at end of combat";

    [Theory]
    [InlineData("it", TokenFateReference.It, true)]
    [InlineData("that token", TokenFateReference.ThatToken, true)]
    [InlineData("the token", TokenFateReference.TheToken, true)]
    [InlineData("them", TokenFateReference.Them, false)]
    [InlineData("those tokens", TokenFateReference.ThoseTokens, false)]
    [InlineData("the tokens", TokenFateReference.TheTokens, false)]
    public void TheFateKeepsThePrintedReferenceAndItsNumber(string reference, TokenFateReference wording, bool singular)
    {
        const string one = "create a 1/1 red Elemental creature token";
        const string two = "create two 1/1 red Elemental creature tokens";
        var rider = $". Sacrifice {reference} at the beginning of your next end step";
        var text = (singular ? one : two) + rider;
        var grammar = Grammar.Engine.Start();
        var effect = grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(text));
        Assert.NotNull(effect);
        Assert.Equal(new TokenFate(TokenFateAction.Sacrifice, TokenFateTiming.YourNextEndStep, wording), effect.Fate);
        Assert.Equal(text, grammar.Render(NodeKind.Effect, effect));
        Assert.Null(grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase((singular ? two : one) + rider)));
    }

    [Fact]
    public void StargazerReadsAndWritesItsBandedAttack()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Stargazer)!;
        var session = Grammar.Engine.Start(card);
        var token = Assert.IsType<EffectDef.CreateCreatureTokens>(
            session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(StargazerToken, card)));
        Assert.Equal(StargazerToken, session.Render(NodeKind.Effect, token));
        var sections = Assert.IsType<StationSections>(StationSections.Of(card, out _));
        var line = Assert.Single(sections.Lines, line => line.Line.Number == 3);
        Assert.Equal(6, line.Counters);
        var own = sections.ReadingCardOf(card, line);
        var trigger = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line.Body, own, out _));
        Assert.Equal(line.Body, session.Render(NodeKind.Ability, trigger));
        Assert.NotNull(TriggeredLineFamily.ProofOf(trigger));
        Assert.Equal(line.Body.Replace("U.S.S. Stargazer", "~", StringComparison.Ordinal), SelfReference.Normalise(line.Body, own));
        Assert.NotNull(new TriggeredLineFamily().Read(own, PrintedLines.Of(own)[1]));
        Assert.NotNull(StationSymbolFamily.ReadInner(card, sections, line));
        var generated = DefinitionGenerator.Generate(card);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var symbol = Assert.Single(generated.Card!.Definition.Faces[0].Abilities.OfType<StationSymbolDef>());
        Assert.Contains(symbol.Abilities, ability => ability is TriggeredAbilityDef { Effect: EffectDef.CreateCreatureTokens });
    }
}
