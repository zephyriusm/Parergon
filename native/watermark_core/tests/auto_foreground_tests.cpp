#include <algorithm>
#include <array>
#include <cstring>
#include <filesystem>
#include <iostream>
#include <utility>

#include "watermark_core/auto_foreground.h"
#include "watermark_core/color_management.h"
#include "watermark_core/png_decoder.h"

namespace {

using namespace watermark::core;

[[nodiscard]] bool same_color(NativeArgbColor first, NativeArgbColor second)
{
    return first.alpha == second.alpha && first.red == second.red && first.green == second.green
           && first.blue == second.blue;
}

[[nodiscard]] NativeTextInfoBarItem text_item(double x, bool automatic = true)
{
    return {.id              = "text",
            .bounds          = {x, 0, 8, 8},
            .clip_bounds     = {0, 0, 16, 8},
            .text            = "test",
            .font_path       = "unused",
            .color           = {255, 255, 0, 0},
            .font_size_px    = 8,
            .auto_foreground = automatic};
}

[[nodiscard]] bool unifies_colors_and_preserves_explicit_colors(bool sixteen_bit)
{
    PixelBuffer pixels(16, 8, sixteen_bit ? PixelFormat::Rgba16 : PixelFormat::Rgba8);
    for (std::size_t y = 0; y < 8; ++y) {
        for (std::size_t x = 0; x < 16; ++x) {
            for (std::size_t channel = 0; channel < 4; ++channel) {
                const auto value = static_cast<std::uint16_t>(channel == 3 || x >= 8 ? 65535 : 0);
                auto       row   = pixels.row(y);
                if (sixteen_bit) {
                    std::memcpy(row.data() + x * 8 + channel * 2, &value, 2);
                } else {
                    row[x * 4 + channel] = std::byte{static_cast<unsigned char>(value / 257)};
                }
            }
        }
    }
    const NativeInfoBarPlan plan{.id    = "test",
                                 .items = {text_item(0), text_item(8), text_item(0, false)}};
    const auto              background = DecodedImage(std::move(pixels), ImageFormat::Png);
    const auto              resolved   = resolve_auto_foreground(background, plan, {});
    if (!resolved.succeeded()) {
        return false;
    }
    const NativeForegroundPalette palette;
    const auto                   &items = resolved.value().items;
    return same_color(std::get<NativeTextInfoBarItem>(items[0]).color, palette.dark)
           && same_color(std::get<NativeTextInfoBarItem>(items[1]).color, palette.dark)
           && same_color(std::get<NativeTextInfoBarItem>(items[2]).color, {255, 255, 0, 0})
           && same_color(std::get<NativeTextInfoBarItem>(plan.items[0]).color, {255, 255, 0, 0});
}

[[nodiscard]] bool uses_the_image_profile_for_brightness()
{
    const auto profile = RgbColorProfile::from_rgb_color_space({
        .white_point_x  = 0.3127,
        .white_point_y  = 0.3290,
        .red_x          = 0.64,
        .red_y          = 0.33,
        .green_x        = 0.30,
        .green_y        = 0.60,
        .blue_x         = 0.15,
        .blue_y         = 0.06,
        .transfer_gamma = 1.0,
    });
    if (!profile.succeeded()) {
        return false;
    }
    const NativeInfoBarPlan       plan{.id = "test", .items = {text_item(0)}};
    const NativeForegroundPalette palette;
    for (const auto tagged : {false, true}) {
        PixelBuffer pixels(16, 8, PixelFormat::Rgb8);
        for (std::size_t y = 0; y < 8; ++y) {
            std::fill(pixels.row(y).begin(), pixels.row(y).end(), std::byte{77});
        }
        auto background = DecodedImage(
            std::move(pixels),
            ImageFormat::Png,
            tagged ? std::optional<ColorProfile>(ColorProfile{profile.value().icc_data()})
                   : std::nullopt);
        const auto resolved = resolve_auto_foreground(background, plan, palette);
        if (!resolved.succeeded()
            || !same_color(std::get<NativeTextInfoBarItem>(resolved.value().items[0]).color,
                           tagged ? palette.dark : palette.light)) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool clips_samples_and_uses_the_supplied_palette()
{
    PixelBuffer pixels(16, 8, PixelFormat::Rgba8);
    // A transparent backing is viewed on white, regardless of hidden RGB.
    const auto                    background = DecodedImage(std::move(pixels), ImageFormat::Png);
    auto                          text       = text_item(-4);
    const NativeInfoBarPlan       plan{.id = "test", .items = {text}};
    const NativeForegroundPalette palette{.dark = {255, 8, 9, 10}, .light = {255, 240, 241, 242}};
    const auto                    resolved = resolve_auto_foreground(background, plan, palette);
    return resolved.succeeded()
           && same_color(std::get<NativeTextInfoBarItem>(resolved.value().items[0]).color,
                         palette.dark);
}

[[nodiscard]] DecodedImage split_background(unsigned char left, unsigned char right)
{
    PixelBuffer pixels(16, 8, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < 8; ++y) {
        for (std::size_t x = 0; x < 16; ++x) {
            for (std::size_t channel = 0; channel < 3; ++channel) {
                pixels.row(y)[x * 3 + channel] = std::byte{x < 8 ? left : right};
            }
        }
    }
    return DecodedImage(std::move(pixels), ImageFormat::Png);
}

[[nodiscard]] bool protects_the_weakest_item_across_all_bars()
{
    auto small_text         = text_item(0);
    small_text.bounds.width = 1;
    NativeInfoBarPlan first{.id = "first", .items = {small_text}};
    NativeInfoBarPlan second{.id = "second"};
    for (int index = 0; index < 10; ++index) {
        second.items.push_back(text_item(8));
    }
    second.items.push_back(text_item(0, false));
    second.items.push_back(NativeDividerInfoBarItem{.id          = "decoration",
                                                    .bounds      = {0, 0, 2, 8},
                                                    .clip_bounds = {0, 0, 16, 8},
                                                    .color       = {255, 0, 255, 0}});
    const std::array<const NativeInfoBarPlan *, 2> plans{&first, &second};
    const auto result = resolve_auto_foreground(split_background(32, 180), plans, {});
    if (!result.succeeded()) {
        return false;
    }
    const NativeForegroundPalette palette;
    for (std::size_t index = 0; index < 10; ++index) {
        if (!same_color(std::get<NativeTextInfoBarItem>(result.value()[1].items[index]).color,
                        palette.light)) {
            return false;
        }
    }
    const std::array<const NativeInfoBarPlan *, 2> reversed{&second, &first};
    const auto reordered = resolve_auto_foreground(split_background(32, 180), reversed, {});
    return same_color(std::get<NativeTextInfoBarItem>(result.value()[0].items[0]).color,
                      palette.light)
           && same_color(std::get<NativeTextInfoBarItem>(result.value()[1].items[10]).color,
                         {255, 255, 0, 0})
           && same_color(std::get<NativeDividerInfoBarItem>(result.value()[1].items[11]).color,
                         {255, 0, 255, 0})
           && reordered.succeeded()
           && same_color(std::get<NativeTextInfoBarItem>(reordered.value()[1].items[0]).color,
                         palette.light);
}

[[nodiscard]] bool uses_low_contrast_samples_instead_of_median_brightness()
{
    const NativeInfoBarPlan plan{.id = "test", .items = {text_item(0)}};
    for (const bool isolated_noise : {false, true}) {
        PixelBuffer pixels(8, 8, PixelFormat::Rgb8);
        for (std::size_t y = 0; y < 8; ++y) {
            for (std::size_t x = 0; x < 8; ++x) {
                const auto tone = static_cast<unsigned char>(
                    isolated_noise ? (x == 0 && y == 0 ? 32 : 220) : (x < 2 ? 32 : 180));
                for (std::size_t channel = 0; channel < 3; ++channel) {
                    pixels.row(y)[x * 3 + channel] = std::byte{tone};
                }
            }
        }
        const auto result =
            resolve_auto_foreground(DecodedImage(std::move(pixels), ImageFormat::Png), plan, {});
        const NativeForegroundPalette palette;
        if (!result.succeeded()
            || !same_color(std::get<NativeTextInfoBarItem>(result.value().items[0]).color,
                           isolated_noise ? palette.dark : palette.light)) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool ignores_invisible_and_manual_items_and_resets_per_image()
{
    const NativeInfoBarPlan plan{.id    = "test",
                                 .items = {text_item(8), text_item(-20), text_item(0, false)}};
    for (const bool bright : {false, true}) {
        const auto result =
            resolve_auto_foreground(split_background(0, bright ? 255 : 0), plan, {});
        const NativeForegroundPalette palette;
        if (!result.succeeded()
            || !same_color(std::get<NativeTextInfoBarItem>(result.value().items[0]).color,
                           bright ? palette.dark : palette.light)
            || !same_color(std::get<NativeTextInfoBarItem>(result.value().items[2]).color,
                           {255, 255, 0, 0})) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool only_monochrome_logos_vote(const char *monochrome_path, const char *color_path)
{
    PngDecoder decoder;
    for (const bool colored : {false, true}) {
        const auto *path    = colored ? color_path : monochrome_path;
        const auto  decoded = decoder.decode(std::filesystem::u8path(path), {});
        if (!decoded.succeeded()) {
            return false;
        }
        const NativeLogoInfoBarItem logo{
            .id          = "brand",
            .bounds      = {8, 0, 8, 8},
            .clip_bounds = {0, 0, 16, 8},
            .logo        = {.asset_id        = "brand.test",
                            .resource_path   = path,
                            .format          = NativeLogoFormat::Png,
                            .intrinsic_size  = {static_cast<double>(decoded.value().pixels().width()),
                                                static_cast<double>(decoded.value().pixels().height())},
                            .auto_foreground = true}};
        const NativeInfoBarPlan plan{.id = "test", .items = {text_item(0), logo}};
        const auto result = resolve_auto_foreground(split_background(150, 32), plan, {});
        const NativeForegroundPalette palette;
        if (!result.succeeded()
            || !same_color(std::get<NativeTextInfoBarItem>(result.value().items[0]).color,
                           colored ? palette.dark : palette.light)) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool preserved_color_logos_never_vote_or_receive_an_automatic_tint()
{
    // The resource need not be opened: explicit color preservation excludes
    // this item before automatic monochrome classification and sampling.
    const NativeLogoInfoBarItem logo{
        .id          = "preserved-color",
        .bounds      = {8, 0, 8, 8},
        .clip_bounds = {0, 0, 16, 8},
        .logo        = {.asset_id        = "brand.test.color",
                        .resource_path   = "unused-color.svg",
                        .format          = NativeLogoFormat::Svg,
                        .intrinsic_size  = {8, 8},
                        .auto_foreground = true,
                        .preserve_color  = true},
    };
    const NativeInfoBarPlan plan{.id = "test", .items = {text_item(0), logo}};
    const auto              result = resolve_auto_foreground(split_background(150, 32), plan, {});
    const NativeForegroundPalette palette;
    return result.succeeded()
           && same_color(std::get<NativeTextInfoBarItem>(result.value().items[0]).color,
                         palette.dark)
           && !std::get<NativeLogoInfoBarItem>(result.value().items[1]).logo.tint_color.has_value();
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (!preserved_color_logos_never_vote_or_receive_an_automatic_tint()) {
        std::cerr << "Color-preserving Logo exclusion failed\n";
        return 10;
    }
    if (argument_count != 3) {
        return 9;
    }
    if (!unifies_colors_and_preserves_explicit_colors(false)) {
        std::cerr << "8-bit unified colors or explicit override failed\n";
        return 1;
    }
    if (!unifies_colors_and_preserves_explicit_colors(true)) {
        std::cerr << "16-bit unified colors failed\n";
        return 2;
    }
    if (!uses_the_image_profile_for_brightness()) {
        std::cerr << "ICC brightness conversion failed\n";
        return 3;
    }
    if (!clips_samples_and_uses_the_supplied_palette()) {
        std::cerr << "Clipping, alpha or custom palette failed\n";
        return 4;
    }
    if (!protects_the_weakest_item_across_all_bars()) {
        std::cerr << "Composition-wide weakest-region selection failed\n";
        return 5;
    }
    if (!uses_low_contrast_samples_instead_of_median_brightness()) {
        std::cerr << "Low-percentile contrast or isolated-noise handling failed\n";
        return 6;
    }
    if (!ignores_invisible_and_manual_items_and_resets_per_image()) {
        std::cerr << "Hidden/manual item exclusion or per-image reset failed\n";
        return 7;
    }
    if (!only_monochrome_logos_vote(arguments[1], arguments[2])) {
        std::cerr << "Monochrome versus colored Logo voting failed\n";
        return 8;
    }
    return 0;
}
