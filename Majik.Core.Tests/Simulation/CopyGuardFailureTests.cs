using Majik.Core.Cards;
using Majik.Core.Simulation;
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
