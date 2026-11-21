#include <algorithm>
#include <cctype>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <limits>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#include "watermark_core/color_compositor.h"
#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"

namespace {

using watermark::core::ColorManagedCompositor;
using watermark::core::ColorProfile;
using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::ImageFormat;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;
using watermark::core::PngEncodeOptions;
using watermark::core::PngEncoder;
using watermark::core::RgbColorProfile;
using watermark::core::SrgbRgbaColor;

[[nodiscard]] std::vector<std::byte> read_binary_file(const std::filesystem::path &path)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) {
        return {};
    }

    const auto file_size = input.tellg();
    if (file_size <= 0) {
        return {};
    }

    std::vector<std::byte> data(static_cast<std::size_t>(file_size));
    input.seekg(0, std::ios::beg);
    input.read(reinterpret_cast<char *>(data.data()), static_cast<std::streamsize>(data.size()));
    return input ? data : std::vector<std::byte>{};
}

[[nodiscard]] bool write_binary_file(const std::filesystem::path  &path,
                                     const std::vector<std::byte> &data)
{
    std::error_code error;
    if (std::filesystem::exists(path, error)) {
        return false;
    }

    if (error) {
        return false;
    }

    std::ofstream output(path, std::ios::binary | std::ios::trunc);
    if (!output) {
        return false;
    }

    output.write(reinterpret_cast<const char *>(data.data()),
                 static_cast<std::streamsize>(data.size()));
    return static_cast<bool>(output);
}

[[nodiscard]] std::string make_safe_file_label(const std::filesystem::path &path)
{
    std::string result;
    for (const auto character : path.stem().string()) {
        const auto unsigned_character = static_cast<unsigned char>(character);
        if (std::isalnum(unsigned_character)) {
            result += static_cast<char>(std::tolower(unsigned_character));
        } else if (result.empty() || result.back() != '-') {
            result += '-';
        }
    }

    while (!result.empty() && result.back() == '-') {
        result.pop_back();
    }

    return result.empty() ? "logo" : result;
}

[[nodiscard]] std::string make_output_name(std::string_view logo_label,
                                           std::string_view profile_label)
{
    return std::string(logo_label) + "-" + std::string(profile_label) + ".png";
}

[[nodiscard]] bool is_safe_profile_label(std::string_view label)
{
    return !label.empty() && std::all_of(label.begin(), label.end(), [](unsigned char character) {
        return std::isalnum(character) || character == '-' || character == '_';
    });
}

[[nodiscard]] bool make_review_image(const std::filesystem::path &logo_path,
                                     const std::filesystem::path &profile_path,
                                     std::string_view             profile_label,
                                     const std::filesystem::path &output_directory)
{
    const auto profile_data = read_binary_file(profile_path);
    const auto profile      = RgbColorProfile::from_icc_bytes(profile_data);
    if (!profile.succeeded()) {
        std::cerr << "Cannot use profile " << profile_path.string() << ": "
                  << profile.error().message << '\n';
        return false;
    }

    PngDecoder decoder;
    auto       logo = decoder.decode(logo_path, DecodeOptions{});
    if (!logo.succeeded()) {
        std::cerr << "Cannot decode logo " << logo_path.string() << ": " << logo.error().message
                  << '\n';
        return false;
    }

    const auto            logo_width  = logo.value().pixels().width();
    const auto            logo_height = logo.value().pixels().height();
    constexpr std::size_t margin      = 64;
    if (logo_width > std::numeric_limits<std::size_t>::max() - (margin * 2)
        || logo_height > std::numeric_limits<std::size_t>::max() - (margin * 2)) {
        std::cerr << "Logo dimensions are too large for the review canvas.\n";
        return false;
    }

    PixelBuffer  canvas(logo_width + (margin * 2), logo_height + (margin * 2), PixelFormat::Rgb16);
    DecodedImage image(
        std::move(canvas), ImageFormat::Png, ColorProfile{.icc_data = profile.value().icc_data()});

    const auto background = ColorManagedCompositor::fill_srgb_rectangle(
        image,
        0,
        0,
        image.pixels().width(),
        image.pixels().height(),
        SrgbRgbaColor{.red = 24, .green = 29, .blue = 43, .alpha = 255});
    const auto top_band = ColorManagedCompositor::fill_srgb_rectangle(
        image,
        0,
        0,
        image.pixels().width(),
        margin,
        SrgbRgbaColor{.red = 230, .green = 232, .blue = 238, .alpha = 255});
    const auto logo_result = ColorManagedCompositor::composite(
        image, logo.value(), static_cast<std::int64_t>(margin), static_cast<std::int64_t>(margin));
    if (!background.succeeded() || !top_band.succeeded() || !logo_result.succeeded()) {
        std::cerr << "Cannot composite review image for " << profile_label << ".\n";
        return false;
    }

    PngEncoder encoder;
    const auto encoded = encoder.encode(image, PngEncodeOptions{});
    if (!encoded.succeeded()) {
        std::cerr << "Cannot encode review image for " << profile_label << ": "
                  << encoded.error().message << '\n';
        return false;
    }

    const auto output_path =
        output_directory / make_output_name(make_safe_file_label(logo_path), profile_label);
    if (!write_binary_file(output_path, encoded.value().data)) {
        std::cerr << "Cannot write review image " << output_path.string()
                  << " because the path already exists or cannot be created.\n";
        return false;
    }

    std::cout << output_path.string() << '\n';
    return true;
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count < 4) {
        std::cerr << "Usage: color_compositor_visual_review <logo.png> <output-directory> "
                  << "<profile-label=profile.icc> [profile-label=profile.icc ...]\n";
        return 1;
    }

    const auto      logo_path        = std::filesystem::u8path(arguments[1]);
    const auto      output_directory = std::filesystem::u8path(arguments[2]);
    std::error_code error;
    if (std::filesystem::exists(output_directory, error)) {
        if (error || !std::filesystem::is_directory(output_directory, error) || error) {
            std::cerr << "Review output path must be a new directory.\n";
            return 2;
        }

        if (!std::filesystem::is_empty(output_directory, error) || error) {
            std::cerr
                << "Review output directory must be new or empty to avoid overwriting files.\n";
            return 2;
        }
    } else if (error || !std::filesystem::create_directories(output_directory, error) || error) {
        std::cerr << "Cannot create review output directory: " << error.message() << '\n';
        return 2;
    }

    for (int argument_index = 3; argument_index < argument_count; ++argument_index) {
        const std::string_view profile_argument(arguments[argument_index]);
        const auto             separator = profile_argument.find('=');
        const auto             label     = profile_argument.substr(0, separator);
        if (separator == std::string_view::npos || !is_safe_profile_label(label)
            || separator == profile_argument.size() - 1) {
            std::cerr << "Profile arguments must use a safe label=profile.icc form.\n";
            return 3;
        }

        const auto profile_path =
            std::filesystem::u8path(std::string(profile_argument.substr(separator + 1)));
        if (!make_review_image(logo_path, profile_path, label, output_directory)) {
            return 4;
        }
    }

    return 0;
}
