using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class QuotedCreatureTokenEffectGame : TriggeredEffectGame
{
    internal override string Id => "quoted-creature-token";

    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "create a 1/1 black Rat creature token with \"This token can't block.\"");

    // A remaining legacy factory does not run the definition read from its quote.
    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        QuotedAbility.OpeningOf(line.Text) < 0 || !EmbeddedCardRepository.HasFactory(card.Name)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || new TriggeredLineFamily().Read(card, line) is not { } reading
        || TriggeredLineFamily.FrameOn(card, reading)?.Effect is not EffectDef.CreateCreatureTokens { Abilities: [QuotedAbilityDef] };

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        const string may = "you may ";
        var optional = effect.StartsWith(may, StringComparison.Ordinal);
        var instruction = optional ? effect[may.Length..] : effect;
        const string loss = "you lose ", lifeThen = " life and ";
        var life = 0;
        var split = instruction.IndexOf(lifeThen, StringComparison.Ordinal);
        if (split > loss.Length && instruction.StartsWith(loss, StringComparison.Ordinal)
            && int.TryParse(instruction.AsSpan(loss.Length, split - loss.Length), out life))
            instruction = instruction[(split + lifeThen.Length)..];
        var evidence = QuotedTokenEvidence.Read(instruction);
        return evidence is null ? null
            : new(trigger, "", 0, 0, [], null, 0, []) { Optional = optional, Own = this, QuotedToken = evidence, YouLose = life };
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var evidence = words.QuotedToken!;
        evidence.Before = Tokens(game).ToHashSet();
        if (evidence.Token.Legendary) evidence.Moves = game.Record<CardMovedEvent>();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            var loss = game.Players[seat] == you ? words.YouLose * firings : 0;
            Assert.Equal(was[seat].Life - loss, now[seat].Life);
        }
        var evidence = words.QuotedToken!;
        var made = Tokens(game).Where(token => !evidence.Before.Contains(token)).ToArray();
        var count = firings * evidence.Token.Count * (words.Doubler == you ? 2 : 1);
        if (evidence.Token.Legendary)
        {
            // CR 704.5j: doubling creates both copies, then their controller keeps one.
            Assert.Equal(count, evidence.Moves!.Count(move => move.ToZone == ZoneType.Battlefield
                && move.Card is Permanent { IsToken: true } entrant && entrant.Name == evidence.Token.PrintedName));
            count = Math.Min(count, 1);
        }
        evidence.Check(you, made, count);
    }

    internal static async Task PlayOwnCast(TestGame game, TriggeredAbilityDef? frame,
        QuotedTokenEvidence evidence, bool sourceLeaves, bool doubled)
    {
        var you = game.Alice;
        var fixture = CardDefinition.Artifact("Fixture Self-Cast", "{1}");
        if (frame is not null) fixture.WithAbility(frame);
        var card = (Card)game.Place(you, DefinitionBuild.Build(fixture.Build(), you), ZoneType.Hand);
        await PlayOwnCast(game, you, card, evidence, sourceLeaves, doubled);
    }

    internal static async Task PlayOwnCast(TestGame game, Player you, Card card, QuotedTokenEvidence evidence,
        bool sourceLeaves, bool doubled, bool copyTrigger = false)
    {
        var before = Tokens(game).ToHashSet();
        game.SetTurn(you);
        var spell = await SelfCastEventGame.Cast(game, you, card);
        if (sourceLeaves) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        if (copyTrigger) await SelfCastEventGame.CopyTrigger(game, you);
        await game.ResolveAsync();
        evidence.Check(you, Tokens(game).Where(token => !before.Contains(token)).ToArray(),
            evidence.Token.Count * (doubled ? 2 : 1) * (copyTrigger ? 2 : 1));
    }

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken);
}

internal sealed record QuotedTokenEvidence(TriggeredCreatureToken Token, string Quote, int Toxic)
{
    internal HashSet<Permanent> Before { get; set; } = [];
    internal List<CardMovedEvent>? Moves { get; set; }

    internal static QuotedTokenEvidence? Read(string words)
    {
        if (!QuotedAbility.TrySplit(words, out var head, out _, out var quote)) return null;
        head = head.Replace(" tapped and attacking ", " ", StringComparison.Ordinal);
        const string creation = "create ", namedWord = " named ", legendaryWord = ", a legendary ";
        var legendary = head.IndexOf(legendaryWord, StringComparison.Ordinal);
        var named = head.IndexOf(namedWord, StringComparison.Ordinal);
        string? name = null;
        if (legendary >= creation.Length && head.StartsWith(creation, StringComparison.Ordinal))
        {
            name = head[creation.Length..legendary];
            head = "create a " + head[(legendary + legendaryWord.Length)..];
        }
        else if (named >= 0)
        {
            name = head[(named + namedWord.Length)..];
            head = head[..named];
        }
        var toxic = head.IndexOf(" with toxic ", StringComparison.Ordinal);
        var poison = 0;
        if (toxic >= 0)
        {
            if (!int.TryParse(head.AsSpan(toxic + " with toxic ".Length), out poison)) return null;
            head = head[..toxic];
        }
        return TriggeredCreatureToken.Read(head) is { } token
            ? new(token with { PrintedName = name, Legendary = legendary >= 0 }, quote, poison) : null;
    }

    /// <summary>The one mana ability in the token's quote. Another one, which taps the token, is there only while a
    /// permanent of the same player gives creatures such an ability (CR 613.1f).</summary>
    internal static ManaAbility OwnMana(Player you, Permanent token)
    {
        var abilities = token.Abilities.OfType<ManaAbility>().ToArray();
        if (abilities.Any(ability => ability.TapsAsCost))
            Assert.Contains(you.Zones.Battlefield.CardsView.OfType<Permanent>(),
                card => card.Definition?.Faces[0].Abilities.Any(ability => ability is StaticTapManaGrant) == true);
        return Assert.Single(abilities, ability => !ability.TapsAsCost);
    }

    internal void Check(Player you, Permanent[] made, int count)
    {
        Token.Compare(you, made, count);
        foreach (var card in made)
        {
            Assert.Equal(Toxic, CombatAbilities.GetToxic(card));
            if (Quote.StartsWith("Sacrifice ", StringComparison.Ordinal))
            {
                var mana = OwnMana(you, card);
                Assert.True(mana.CostSacrificesOnlyItsSource);
                Assert.EndsWith($"Add {mana.ManaGenerated.ToBraceString()}.", Quote);
            }
            else if (Quote == "This token can't block.")
            {
                Assert.True(card.HasEffectiveKeyword(CombatAbilities.CantBlock));
            }
            else if (Quote == "This token can't be blocked.")
            {
                Assert.True(card.HasEffectiveKeyword(CombatAbilities.Unblockable));
            }
            else if (Quote == "This token can block only creatures with flying.")
            {
                Assert.True(card.HasEffectiveKeyword(CombatAbilities.CanBlockOnlyFlying));
            }
            else if (Quote.StartsWith("When", StringComparison.Ordinal))
            {
                var trigger = Assert.Single(card.Abilities.OfType<TriggeredAbility>(), ability => ability.Source == card);
                var program = Assert.IsType<TriggerProgram.FrameProgram>(trigger.Program);
                Assert.Equal(Quote, QuotedAbility.Render(program.Frame, default));
            }
            else
            {
                var ability = Assert.Single(card.Abilities.OfType<ActivatedAbility>(), ability => ability.Source == card);
                Assert.Equal(Quote, QuotedAbility.Render(Assert.IsType<ActivatedAbilityDef>(ability.Definition), default));
            }
        }
    }
}

internal sealed partial record TriggeredWords
{
    internal QuotedTokenEvidence? QuotedToken { get; init; }
}
