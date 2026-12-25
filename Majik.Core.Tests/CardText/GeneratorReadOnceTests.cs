using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>Each event of the trigger product asks for the same words, so a row or family added to it must cost a refused
/// line once a card, not once an asker.</summary>
public sealed class GeneratorReadOnceTests
{
    // No row or family reads "this combat" as a duration.
    private const string Words = "Zz Fixture gets -1/-0 until end of turn and can't be blocked this combat";

    private static CardEntity Card() => new() { Name = "Zz Fixture", TypeLine = "Creature — Bird", OracleText = "Flying" };

    private static Phrase Phrase(CardEntity card) => new(Words, card, Referent.Source);

    [Fact]
    public void AnAddedInstructionRowIsAskedOnceACardForTheSameWords()
    {
        var extra = new CountingRow();
        IReadOnlyList<TriggerInstructionRow> rows = [.. TriggerProduct.Instructions, extra];
        var card = Card();
        using var cache = LineReadingCache.Enter();
        EffectDef? Ask() => TriggerProduct.ReadOwnWords(Phrase(card), Grammar.Engine.Start(card), rows);

        Assert.Null(Ask());
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) Assert.Null(Ask());
        var perAsk = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;

        Assert.Equal(1, extra.Asked);
        // The session and the closure of the asking, and nothing of the rows.
        Assert.True(perAsk < 512, $"A repeated refusal allocated {perAsk:N0} bytes.");
    }

    [Fact]
    public void AnAddedFamilyIsAskedOnceACardForTheSameWordsAndAfreshOnAnotherCard()
    {
        var extra = new CountingFamily();
        var grammar = new Grammar([.. Grammar.Engine.Families, extra]);
        var card = Card();
        using var cache = LineReadingCache.Enter();
        for (var i = 0; i < 10; i++) Assert.Null(grammar.Start(card).Read<EffectDef>(NodeKind.Effect, Phrase(card)));
        Assert.Equal(1, extra.Asked);

        var other = Card();
        Assert.Null(grammar.Start(other).Read<EffectDef>(NodeKind.Effect, Phrase(other)));
        Assert.Equal(2, extra.Asked);
    }

    [Fact]
    public void AHeldReadingDeclaresItsTargetsAgain()
    {
        var card = Card();
        var phrase = new Phrase("destroy target creature", card);
        using var cache = LineReadingCache.Enter();
        var first = Grammar.Engine.Start(card);
        var second = Grammar.Engine.Start(card);
        var read = first.Read<EffectDef>(NodeKind.Effect, phrase);

        Assert.NotNull(read);
        Assert.Same(read, second.Read<EffectDef>(NodeKind.Effect, phrase));
        Assert.Single(second.Targets);
        Assert.Equal(first.Targets, second.Targets);
    }

    private sealed class CountingRow : TriggerInstructionRow
    {
        public int Asked { get; private set; }
        internal override string Id => "zz-counting";
        internal override bool Records(EffectDef effect) => false;
        internal override bool Matches(EffectDef effect) => false;

        internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
        {
            Asked++;
            return null;
        }
    }

    private sealed class CountingFamily : INodeFamily<EffectDef>
    {
        public int Asked { get; private set; }
        public string Id => "effect.zz-counting";
        public NodeKind Kind => NodeKind.Effect;
        public Type NodeType => typeof(EffectDef);
        public FamilyInfo Info { get; } = new() { Rules = ["CR 608.2c"], Item = "test", Form = ProofForm.PerCardGames };

        public EffectDef? Read(Phrase phrase, IGrammar grammar)
        {
            Asked++;
            return null;
        }

        public string Render(EffectDef node, IRenderer renderer) => throw new NotSupportedException();
    }
}
