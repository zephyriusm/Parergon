using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class CameraModelFormatterTests
{
    [Theory]
    [InlineData("Z 6_2", "ℤ 6Ⅱ")]
    [InlineData("Z fc", "ℤ ƒc")]
    [InlineData("Z50_2", "ℤ 50Ⅱ")]
    [InlineData("Z 5_2C", "ℤ 5ⅡC")]
    [InlineData("NIKON Z 6_2", "NIKON ℤ 6Ⅱ")]
    [InlineData("NIKON Z fc", "NIKON ℤ ƒc")]
    [InlineData("NIKON Z50_2", "NIKON ℤ 50Ⅱ")]
    [InlineData("NIKON Z 5_2C", "NIKON ℤ 5ⅡC")]
    [InlineData("Z 30", "ℤ 30")]
    [InlineData("Z30", "ℤ 30")]
    [InlineData("Zf", "ℤ ƒ")]
    [InlineData("Z f", "ℤ ƒ")]
    [InlineData("Zfc", "ℤ ƒc")]
    [InlineData("Z   6_2", "ℤ 6Ⅱ")]
    [InlineData("Z1234_2C", "ℤ 1234ⅡC")]
    [InlineData("Z006_2c", "ℤ 006Ⅱc")]
    [InlineData("nikon z50_2", "nikon ℤ 50Ⅱ")]
    public void Nikon_z_series_formats_model_parts_without_a_model_registry(string model, string expected)
    {
        Assert.Equal(expected, CameraModelFormatter.Format("NIKON CORPORATION", model));
    }

    [Theory]
    [InlineData("NIKON")]
    [InlineData("Nikon")]
    [InlineData("nikon corporation")]
    [InlineData(" NIKON CORPORATION ")]
    public void Nikon_manufacturer_aliases_enable_symbol_formatting(string make)
    {
        Assert.Equal("NIKON ℤ 50Ⅱ", CameraModelFormatter.Format(make, "NIKON Z50_2"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("SONY")]
    [InlineData("CANON INC.")]
    [InlineData("Unknown")]
    public void Missing_or_other_manufacturers_preserve_the_complete_model(string? make)
    {
        const string model = "NIKON Z50_2";

        Assert.Equal(model, CameraModelFormatter.Format(make, model));
    }

    [Theory]
    [InlineData("D850")]
    [InlineData("ZOOM")]
    [InlineData("Z")]
    [InlineData("Z foo")]
    [InlineData("NIKON ZOOM")]
    [InlineData("OTHER Z50_2")]
    [InlineData("Z 6_3")]
    [InlineData("Z 6_0")]
    [InlineData("Z 6_02")]
    [InlineData("Z 6_")]
    [InlineData("Z 6_2_C")]
    [InlineData("Z 6_2 C")]
    [InlineData(" Z50_2 ")]
    [InlineData("Z50_2\n")]
    [InlineData("Z５０_2")]
    public void Unknown_structures_and_unconfirmed_generations_preserve_the_original_model(string model)
    {
        Assert.Equal(model, CameraModelFormatter.Format("NIKON", model));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Missing_models_return_null(string? model)
    {
        Assert.Null(CameraModelFormatter.Format("NIKON", model));
    }

    [Theory]
    [InlineData("NIKON Z50_2", "NIKON ℤ 50Ⅱ")]
    [InlineData("Z fc", "ℤ ƒc")]
    [InlineData("Z 5_2C", "ℤ 5ⅡC")]
    [InlineData("ℤ 30", "ℤ 30")]
    public void Formatting_is_idempotent(string model, string expected)
    {
        var formatted = CameraModelFormatter.Format("NIKON", model);

        Assert.Equal(expected, formatted);
        Assert.Equal(formatted, CameraModelFormatter.Format("NIKON", formatted));
    }

    [Fact]
    public void Formatting_leaves_source_metadata_and_raw_exif_values_unchanged()
    {
        var metadata = new ImageMetadata
        {
            CameraMake  = "NIKON CORPORATION",
            CameraModel = "NIKON Z50_2",
            RawTags     = new Dictionary<string, string> { ["IFD0:Model"] = "NIKON Z50_2" },
        };

        var formatted = CameraModelFormatter.Format(metadata.CameraMake, metadata.CameraModel);

        Assert.Equal("NIKON ℤ 50Ⅱ", formatted);
        Assert.Equal("NIKON CORPORATION", metadata.CameraMake);
        Assert.Equal("NIKON Z50_2", metadata.CameraModel);
        Assert.Equal("NIKON Z50_2", metadata.RawTags["IFD0:Model"]);
    }
}
