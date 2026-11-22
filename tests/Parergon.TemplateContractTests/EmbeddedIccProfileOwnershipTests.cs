using System.Runtime.InteropServices;
using Parergon.App.Models.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class EmbeddedIccProfileOwnershipTests
{
    [Fact]
    public void Public_constructor_keeps_data_when_the_input_array_changes()
    {
        byte[] source  = [0, 1, 127, 255];
        var    profile = new EmbeddedIccProfile(source, "Display P3", "RGB ");

        Array.Fill(source, (byte)42);

        Assert.Equal(4, profile.ByteLength);
        Assert.Equal(new byte[] { 0, 1, 127, 255 }, profile.Data.ToArray());
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(1, 3)]
    [InlineData(2, 1)]
    public void Public_constructor_keeps_only_the_selected_span(int offset, int length)
    {
        byte[] source   = [201, 11, 22, 33, 202];
        var    expected = source.AsSpan(offset, length).ToArray();
        var    profile  = new EmbeddedIccProfile(source.AsSpan(offset, length), null, null);

        Array.Fill(source, (byte)99);

        Assert.Equal(length, profile.ByteLength);
        Assert.Equal(expected, profile.Data.ToArray());
    }

    [Fact]
    public void Public_constructor_captures_each_input_snapshot_independently()
    {
        byte[] source = [1, 2, 3];
        var    first  = new EmbeddedIccProfile(source, null, null);
        source[0] = 9;
        var second = new EmbeddedIccProfile(source, null, null);
        Array.Fill(source, (byte)0);

        Assert.Equal(new byte[] { 1, 2, 3 }, first.Data.ToArray());
        Assert.Equal(new byte[] { 9, 2, 3 }, second.Data.ToArray());
        Assert.True(MemoryMarshal.TryGetArray(first.Data, out var firstStorage));
        Assert.True(MemoryMarshal.TryGetArray(second.Data, out var secondStorage));
        Assert.NotSame(firstStorage.Array, secondStorage.Array);
    }

    [Fact]
    public void Public_constructor_does_not_share_the_input_array_storage()
    {
        byte[] source  = [201, 1, 2, 3, 202];
        var    profile = new EmbeddedIccProfile(source.AsSpan(1, 3), null, null);

        Assert.True(MemoryMarshal.TryGetArray(profile.Data, out var storage));
        Assert.NotNull(storage.Array);
        Assert.NotSame(source, storage.Array);
        Assert.Equal(3, storage.Count);
        storage.Array[storage.Offset] = 9;

        Assert.Equal(new byte[] { 201, 1, 2, 3, 202 }, source);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("显示器 🎨", "RGB ")]
    [InlineData("  Working Space  ", "   ")]
    public void Public_constructor_preserves_descriptive_fields(string? description, string? colorSpace)
    {
        var profile = new EmbeddedIccProfile([1], description, colorSpace);

        Assert.Equal(description, profile.Description);
        Assert.Equal(colorSpace, profile.ColorSpace);
    }

    [Fact]
    public void Public_constructor_rejects_an_empty_array_with_the_data_parameter_name()
    {
        var exception = Assert.Throws<ArgumentException>(() => new EmbeddedIccProfile(Array.Empty<byte>(), null, null));

        Assert.Equal("data", exception.ParamName);
    }

    [Fact]
    public void Public_constructor_rejects_an_empty_slice_with_the_data_parameter_name()
    {
        byte[] source = [1, 2, 3];

        var exception = Assert.Throws<ArgumentException>(() => new EmbeddedIccProfile(source.AsSpan(2, 0), null, null));

        Assert.Equal("data", exception.ParamName);
    }

    [Fact]
    public void Public_constructor_rejects_a_default_span_with_the_data_parameter_name()
    {
        var exception = Assert.Throws<ArgumentException>(() => new EmbeddedIccProfile(default, null, null));

        Assert.Equal("data", exception.ParamName);
    }

    [Fact]
    public void Public_constructor_rejects_a_null_array_with_the_data_parameter_name()
    {
        byte[]? source = null;

        var exception = Assert.Throws<ArgumentException>(() => new EmbeddedIccProfile(source, null, null));

        Assert.Equal("data", exception.ParamName);
    }
}
