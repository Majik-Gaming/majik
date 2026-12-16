using Majik.Core.Cards;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Tests.Simulation;

[Trait("Category", "Guard")]
public sealed class CopyGuardFailureTests
{
    private sealed class Holder
    {
        public int Ordinary = 3;

        [NotCopied(CopyRule.Transient, "Planted transient field.")]
        public int Transient = 3;

        [NotCopied(CopyRule.ItsOwn, "Planted independent field.")]
        public List<int> Own = [3];

        [NotCopied(CopyRule.Remade, "Planted bad reader.", ReadBy = "Missing")]
        public object? Remade = null;

        public MissingWitness? Missing = null;

        public List<int> Listed = [3, 4];

        public HandCopied Nested = new();
    }

    private sealed class HandCopied
    {
        public int Copied = 3;
        public int Forgotten = 0;
    }

    private sealed class MissingWitness;
    private sealed class FirstWitness<T> : FieldValue<MissingWitness>
    {
        protected override MissingWitness Make(FieldPosition position) => new();
    }
    private sealed class SecondWitness<T> : FieldValue<MissingWitness>
    {
        protected override MissingWitness Make(FieldPosition position) => new();
    }
    private sealed class UnlistedCard() : Card("Planted card")
    {
        public int Unlisted = 3;
    }

    [Theory]
    [InlineData(nameof(Holder.Ordinary))]
    [InlineData(nameof(Holder.Transient))]
    [InlineData(nameof(Holder.Own))]
    [InlineData(nameof(Holder.Remade))]
    public void AFalseCopyClassificationFailsWithTheFieldName(string name)
    {
        var live = new Holder();
        var copy = new Holder { Ordinary = 0, Own = live.Own };
        var field = typeof(Holder).GetField(name, CopyFields.Declared)!;
        var failure = Assert.Throws<TrueException>(() => FieldCopyComparison.Check(field, live, copy, player => player));
        Assert.Contains($"Holder.{name}", failure.Message);
    }

    [Theory]
    [InlineData(4, 3)]
    [InlineData(3)]
    public void AListThatLosesItsOrderOrAnEntryFails(params int[] copied)
    {
        var field = typeof(Holder).GetField(nameof(Holder.Listed), CopyFields.Declared)!;

        var failure = Assert.Throws<TrueException>(() =>
            FieldCopyComparison.Check(field, new Holder(), new Holder { Listed = [.. copied] }, player => player));
        Assert.Contains("Holder.Listed", failure.Message);
    }

    [Fact]
    public void AStateObjectCopiedByHandFailsUntilItsFieldsAreSwept()
    {
        using var game = new TestGame();
        var state = GameStateCloner.Clone(game.Players);
        var field = typeof(Holder).GetField(nameof(Holder.Nested), CopyFields.Declared)!;

        // Neither side shows the forgotten member, because the specimen never sets it.
        var failure = Assert.Throws<TrueException>(() =>
            FieldCopyComparison.Check(field, new Holder(), new Holder(), state.PlayerFor, state));
        Assert.Contains("HandCopied is copied by hand", failure.Message);
    }

    [Fact]
    public void AFieldWithoutAValueMakerFailsWithTheFieldName()
    {
        var registry = new FieldValueRegistry([]);
        var field = typeof(Holder).GetField(nameof(Holder.Missing), CopyFields.Declared)!;

        var failure = Assert.Throws<InvalidOperationException>(() => registry.Make(field, null!));
        Assert.Contains("Holder.Missing", failure.Message);
        Assert.Contains(nameof(MissingWitness), failure.Message);
    }

    [Fact]
    public void TwoValueMakersForOneTypeFailWithBothNames()
    {
        var failure = Assert.Throws<InvalidOperationException>(() =>
            new FieldValueRegistry([typeof(FirstWitness<int>), typeof(SecondWitness<int>)]));
        Assert.Contains("FirstWitness", failure.Message);
        Assert.Contains("SecondWitness", failure.Message);
    }

    [Fact]
    public void ANewCardTypeWithAFieldButNoSpecimenFailsByName()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => CopyFields.CheckSpecimens([typeof(UnlistedCard)]));
        Assert.Contains(nameof(UnlistedCard), failure.Message);
    }
}
