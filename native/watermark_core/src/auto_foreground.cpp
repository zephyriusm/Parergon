#include "watermark_core/auto_foreground.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <limits>
#include <type_traits>
#include <utility>
#include <vector>

#include "watermark_core/color_management.h"
#include "watermark_core/info_bar_logo_renderer.h"

namespace watermark::core {
namespace {

constexpr std::size_t k_sample_edge  = 8;
constexpr std::size_t k_sample_count = k_sample_edge * k_sample_edge;
// Rank 6 of 64: protect low-contrast regions without letting one noisy pixel
// decide the entire watermark. Each item's score has the same importance.
constexpr std::size_t k_low_contrast_rank = (k_sample_count - 1) / 10;
constexpr double      k_score_epsilon     = 1e-6;

[[nodiscard]] bool is_automatic(const NativeInfoBarItem &item)
{
    return std::visit(
        [](const auto &value) {
            using Item = std::decay_t<decltype(value)>;
            if constexpr (std::is_same_v<Item, NativeTextInfoBarItem>
                          || std::is_same_v<Item, NativeConnectorInfoBarItem>) {
                return value.auto_foreground;
            } else if constexpr (std::is_same_v<Item, NativeLogoInfoBarItem>) {
                return value.logo.auto_foreground && !value.logo.preserve_color;
            } else {
                return false;
            }
        },
        item);
}

[[nodiscard]] double
read_channel(const PixelBuffer &pixels, std::size_t x, std::size_t y, std::size_t channel)
{
    const auto  format = pixels.format_info();
    const auto  bytes  = format.bits_per_channel / 8;
    const auto *sample = pixels.row(y).data() + x * format.bytes_per_pixel + channel * bytes;
    if (bytes == 1) {
        return std::to_integer<unsigned char>(*sample) / 255.0;
    }
    std::uint16_t value;
    std::memcpy(&value, sample, sizeof(value));
    return value / 65535.0;
}

[[nodiscard]] double linear_channel(double encoded)
{
    return encoded <= 0.04045 ? encoded / 12.92 : std::pow((encoded + 0.055) / 1.055, 2.4);
}

[[nodiscard]] double luminance(double red, double green, double blue)
{
    return 0.2126 * linear_channel(red) + 0.7152 * linear_channel(green)
           + 0.0722 * linear_channel(blue);
}

[[nodiscard]] double contrast(double first, double second)
{
    return (std::max(first, second) + 0.05) / (std::min(first, second) + 0.05);
}

} // namespace

ImageResult<std::vector<NativeInfoBarPlan>>
resolve_auto_foreground(const DecodedImage                       &background,
                        std::span<const NativeInfoBarPlan *const> info_bars,
                        const NativeForegroundPalette            &palette)
{
    using Result = ImageResult<std::vector<NativeInfoBarPlan>>;
    std::vector<NativeInfoBarPlan> resolved;
    resolved.reserve(info_bars.size());
    for (const auto *info_bar : info_bars) {
        if (info_bar == nullptr) {
            return Result::failure({ImageErrorCode::InvalidInput,
                                    "Automatic foreground requires valid content plans."});
        }
        resolved.push_back(*info_bar);
    }
    if (std::none_of(resolved.begin(), resolved.end(), [](const auto &plan) {
            return std::any_of(plan.items.begin(), plan.items.end(), is_automatic);
        })) {
        return Result::success(std::move(resolved));
    }
    const auto &pixels = background.pixels();
    const auto  format = pixels.format_info();
    if (pixels.is_empty() || format.bytes_per_pixel == 0) {
        return Result::failure({ImageErrorCode::InvalidInput,
                                "Automatic foreground requires valid background pixels."});
    }
    std::vector<NativeContentPixelRect> areas;
    for (const auto &plan : resolved) {
        for (const auto &item : plan.items) {
            if (!is_automatic(item)) {
                continue;
            }
            const auto area = std::visit(
                [&pixels](const auto &value) {
                    const auto left = std::clamp(std::max(value.bounds.x, value.clip_bounds.x),
                                                 0.0,
                                                 static_cast<double>(pixels.width()));
                    const auto top  = std::clamp(std::max(value.bounds.y, value.clip_bounds.y),
                                                0.0,
                                                static_cast<double>(pixels.height()));
                    const auto right =
                        std::clamp(std::min(value.bounds.x + value.bounds.width,
                                            value.clip_bounds.x + value.clip_bounds.width),
                                   left,
                                   static_cast<double>(pixels.width()));
                    const auto bottom =
                        std::clamp(std::min(value.bounds.y + value.bounds.height,
                                            value.clip_bounds.y + value.clip_bounds.height),
                                   top,
                                   static_cast<double>(pixels.height()));
                    return NativeContentPixelRect{left, top, right - left, bottom - top};
                },
                item);
            if (area.width <= 0.0 || area.height <= 0.0) {
                continue;
            }
            if (const auto *logo = std::get_if<NativeLogoInfoBarItem>(&item); logo != nullptr) {
                const auto supported = InfoBarLogoRenderer::supports_auto_foreground(*logo);
                if (!supported.succeeded()) {
                    return Result::failure(supported.error());
                }
                if (!supported.value()) {
                    continue;
                }
            }
            areas.push_back(area);
        }
    }
    if (areas.empty()) {
        return Result::success(std::move(resolved));
    }
    const auto sample_format =
        format.bits_per_channel == 16 ? PixelFormat::Rgb16 : PixelFormat::Rgb8;
    PixelBuffer samples(k_sample_count, areas.size(), sample_format);
    std::vector<std::array<double, k_sample_count>> alphas(areas.size());
    for (std::size_t row_index = 0; row_index < areas.size(); ++row_index) {
        const auto &area      = areas[row_index];
        auto        row       = samples.row(row_index);
        const auto  rgb_bytes = samples.format_info().bytes_per_pixel;
        for (std::size_t sample_index = 0; sample_index < k_sample_count; ++sample_index) {
            const auto x = std::min(
                pixels.width() - 1,
                static_cast<std::size_t>(
                    area.x + area.width * (sample_index % k_sample_edge + 0.5) / k_sample_edge));
            const auto y = std::min(
                pixels.height() - 1,
                static_cast<std::size_t>(
                    area.y + area.height * (sample_index / k_sample_edge + 0.5) / k_sample_edge));
            std::memcpy(row.data() + sample_index * rgb_bytes,
                        pixels.row(y).data() + x * format.bytes_per_pixel,
                        rgb_bytes);
            alphas[row_index][sample_index] =
                format.has_alpha ? read_channel(pixels, x, y, 3) : 1.0;
        }
    }

    // Transform only the small sample grid, never the full photograph. An
    // untagged image already uses sRGB; retain 16-bit precision when present.
    if (background.color_profile().has_value()) {
        const auto source_profile = resolve_image_color_profile(background);
        const auto srgb_profile   = RgbColorProfile::create_srgb();
        if (!source_profile.succeeded()) {
            return Result::failure(source_profile.error());
        }
        if (!srgb_profile.succeeded()) {
            return Result::failure(srgb_profile.error());
        }
        if (source_profile.value().icc_data() != srgb_profile.value().icc_data()) {
            const auto transform =
                ColorTransform::create(source_profile.value(), srgb_profile.value(), sample_format);
            if (!transform.succeeded()) {
                return Result::failure(transform.error());
            }
            PixelBuffer converted(k_sample_count, areas.size(), sample_format);
            const auto  result = transform.value().apply(samples, converted);
            if (!result.succeeded()) {
                return Result::failure(result.error());
            }
            samples = std::move(converted);
        }
    }

    const auto dark_luminance =
        luminance(palette.dark.red / 255.0, palette.dark.green / 255.0, palette.dark.blue / 255.0);
    const auto light_luminance = luminance(
        palette.light.red / 255.0, palette.light.green / 255.0, palette.light.blue / 255.0);
    double worst_dark  = std::numeric_limits<double>::infinity();
    double worst_light = std::numeric_limits<double>::infinity();
    double total_dark  = 0.0;
    double total_light = 0.0;
    for (std::size_t index = 0; index < areas.size(); ++index) {
        std::array<double, k_sample_count> dark_values;
        std::array<double, k_sample_count> light_values;
        for (std::size_t sample_index = 0; sample_index < k_sample_count; ++sample_index) {
            const auto alpha      = alphas[index][sample_index];
            const auto brightness = alpha
                                        * luminance(read_channel(samples, sample_index, index, 0),
                                                    read_channel(samples, sample_index, index, 1),
                                                    read_channel(samples, sample_index, index, 2))
                                    + (1.0 - alpha);
            dark_values[sample_index]  = contrast(dark_luminance, brightness);
            light_values[sample_index] = contrast(light_luminance, brightness);
        }
        std::sort(dark_values.begin(), dark_values.end());
        std::sort(light_values.begin(), light_values.end());
        worst_dark  = std::min(worst_dark, dark_values[k_low_contrast_rank]);
        worst_light = std::min(worst_light, light_values[k_low_contrast_rank]);
        total_dark += dark_values[k_low_contrast_rank];
        total_light += light_values[k_low_contrast_rank];
    }
    const auto dark_wins = std::abs(worst_dark - worst_light) <= k_score_epsilon
                               ? total_dark >= total_light
                               : worst_dark > worst_light;
    const auto color     = dark_wins ? palette.dark : palette.light;
    for (auto &plan : resolved) {
        for (auto &item : plan.items) {
            if (!is_automatic(item)) {
                continue;
            }
            std::visit(
                [color](auto &value) {
                    using Item = std::decay_t<decltype(value)>;
                    if constexpr (std::is_same_v<Item, NativeTextInfoBarItem>
                                  || std::is_same_v<Item, NativeConnectorInfoBarItem>) {
                        value.color = color;
                    } else if constexpr (std::is_same_v<Item, NativeLogoInfoBarItem>) {
                        value.logo.tint_color = color;
                    }
                },
                item);
        }
    }
    return Result::success(std::move(resolved));
}

ImageResult<NativeInfoBarPlan> resolve_auto_foreground(const DecodedImage            &background,
                                                       const NativeInfoBarPlan       &info_bar,
                                                       const NativeForegroundPalette &palette)
{
    const std::array<const NativeInfoBarPlan *, 1> targets{&info_bar};
    auto resolved = resolve_auto_foreground(background, targets, palette);
    return resolved.succeeded()
               ? ImageResult<NativeInfoBarPlan>::success(std::move(resolved.value().front()))
               : ImageResult<NativeInfoBarPlan>::failure(resolved.error());
}

} // namespace watermark::core
