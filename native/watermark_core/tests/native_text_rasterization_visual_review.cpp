#include <algorithm>
#include <array>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <limits>
#include <optional>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#if defined(_WIN32)
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <psapi.h>
#endif

#include "watermark_core/decoded_image.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/raster_frame_renderer.h"
#include "watermark_core/render_contract.h"

namespace {

using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::ImageError;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::ImageResult;
using watermark::core::InfoBarTextRenderDiagnostics;
using watermark::core::JpegDecoder;
using watermark::core::JpegEncodeOptions;
using watermark::core::JpegEncoder;
using watermark::core::NativeImageFormat;
using watermark::core::NativeRenderRequest;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;
using watermark::core::PngEncodeOptions;
using watermark::core::PngEncoder;
using watermark::core::PngEncodeTiming;
using watermark::core::PngFilterStrategy;
using watermark::core::PngOutputBitDepth;
using watermark::core::PngPreparedImage;
using watermark::core::RasterFrameRenderDiagnostics;
using watermark::core::RasterFrameRenderer;
using watermark::core::RasterFrameRenderTiming;
using watermark::core::RenderRequestEncoding;
using watermark::core::RenderRequestEnvelope;
using watermark::core::SourcePlacementMode;

using SteadyClock = std::chrono::steady_clock;

enum class PngOutputBitDepthPolicy {
    Default8Bit,
    FollowSource,
};

struct PngDeliveryPolicy {
    PngOutputBitDepthPolicy output_bit_depth_policy = PngOutputBitDepthPolicy::Default8Bit;
    int                     compression_level       = 6;
    PngFilterStrategy       filter_strategy         = PngFilterStrategy::Default;
};

struct OutputTiming {
    std::uint64_t                    preparation_microseconds  = 0;
    std::uint64_t                    quantization_microseconds = 0;
    std::uint64_t                    encoding_microseconds     = 0;
    std::uint64_t                    write_microseconds        = 0;
    std::uint64_t                    encoded_bytes             = 0;
    std::uint8_t                     bits_per_channel          = 0;
    bool                             dithered_16bit_to_8bit    = false;
    std::optional<PngDeliveryPolicy> png_delivery;
};

struct ExportOptions {
    PngOutputBitDepthPolicy png_output_bit_depth_policy = PngOutputBitDepthPolicy::Default8Bit;
};

struct PreparedPngDelivery {
    PngDeliveryPolicy policy;
    PngEncodeOptions  encoder_options;
    PngPreparedImage  prepared_image;
    PngEncodeTiming   preparation_timing;
    std::uint64_t     preparation_microseconds = 0;
};

struct TimingSummary {
    std::uint64_t minimum_microseconds = 0;
    std::uint64_t median_microseconds  = 0;
    std::uint64_t maximum_microseconds = 0;
};

struct PngBenchmarkEntry {
    int               compression_level = 6;
    PngFilterStrategy filter_strategy   = PngFilterStrategy::Default;
    TimingSummary     encoding;
    std::uint64_t     encoded_bytes = 0;
};

struct BenchmarkReport {
    std::uint32_t                  iterations                  = 0;
    std::uint32_t                  discarded_warmup_iterations = 0;
    PngDeliveryPolicy              source_policy;
    PixelFormat                    prepared_pixel_format = PixelFormat::Rgb8;
    std::size_t                    prepared_row_stride   = 0;
    std::vector<PngBenchmarkEntry> png_delivery_candidates;
};

struct BufferDiagnostics {
    std::uint64_t decoded_source_bytes                    = 0;
    std::uint64_t rendered_frame_bytes                    = 0;
    std::uint64_t quantization_buffer_bytes               = 0;
    std::uint32_t simultaneously_owned_full_frame_buffers = 0;
};

struct CpuDiagnostics {
    std::uint32_t hardware_threads  = 0;
    double        cpu_to_wall_ratio = 0.0;
};

struct TimingReport {
    std::uint64_t                  request_bytes          = 0;
    std::uint64_t                  input_file_bytes       = 0;
    std::uint32_t                  input_width            = 0;
    std::uint32_t                  input_height           = 0;
    std::uint8_t                   input_bits_per_channel = 0;
    OutputTiming                   output;
    std::uint64_t                  request_read_microseconds     = 0;
    std::uint64_t                  request_parse_microseconds    = 0;
    std::uint64_t                  input_decode_microseconds     = 0;
    std::uint64_t                  input_validation_microseconds = 0;
    std::uint64_t                  render_microseconds           = 0;
    std::uint64_t                  total_microseconds            = 0;
    std::uint64_t                  process_cpu_microseconds      = 0;
    std::uint64_t                  peak_working_set_bytes        = 0;
    RasterFrameRenderTiming        render_timing;
    BufferDiagnostics              buffer_diagnostics;
    CpuDiagnostics                 cpu_diagnostics;
    std::optional<BenchmarkReport> benchmark;
};

struct ProcessSnapshot {
    std::uint64_t cpu_microseconds       = 0;
    std::uint64_t peak_working_set_bytes = 0;
};

[[nodiscard]] std::uint64_t
elapsed_microseconds(SteadyClock::time_point started,
                     SteadyClock::time_point completed = SteadyClock::now()) noexcept
{
    return static_cast<std::uint64_t>(
        std::chrono::duration_cast<std::chrono::microseconds>(completed - started).count());
}

[[nodiscard]] std::uint64_t file_size_or_zero(const std::filesystem::path &path) noexcept
{
    std::error_code error;
    const auto      size = std::filesystem::file_size(path, error);
    return error ? 0U : static_cast<std::uint64_t>(size);
}

[[nodiscard]] const char *format_name(NativeImageFormat format) noexcept
{
    switch (format) {
        case NativeImageFormat::Jpeg:
            return "jpeg";
        case NativeImageFormat::Png:
            return "png";
        default:
            return "unknown";
    }
}

[[nodiscard]] const char *pixel_format_name(PixelFormat format) noexcept
{
    switch (format) {
        case PixelFormat::Rgb8:
            return "rgb8";
        case PixelFormat::Rgba8:
            return "rgba8";
        case PixelFormat::Rgb16:
            return "rgb16";
        case PixelFormat::Rgba16:
            return "rgba16";
        default:
            return "unknown";
    }
}

[[nodiscard]] const char *source_placement_mode_name(SourcePlacementMode mode) noexcept
{
    switch (mode) {
        case SourcePlacementMode::Copy:
            return "copy";
        case SourcePlacementMode::Composite:
            return "composite";
        case SourcePlacementMode::Convert:
            return "convert";
        case SourcePlacementMode::Other:
        default:
            return "other";
    }
}

[[nodiscard]] const char *png_filter_strategy_name(PngFilterStrategy strategy) noexcept
{
    switch (strategy) {
        case PngFilterStrategy::Default:
            return "default";
        case PngFilterStrategy::None:
            return "none";
        case PngFilterStrategy::Sub:
            return "sub";
        case PngFilterStrategy::Up:
            return "up";
        case PngFilterStrategy::Average:
            return "average";
        case PngFilterStrategy::Paeth:
            return "paeth";
        default:
            return "unknown";
    }
}

[[nodiscard]] const char *png_output_bit_depth_policy_name(PngOutputBitDepthPolicy policy) noexcept
{
    switch (policy) {
        case PngOutputBitDepthPolicy::Default8Bit:
            return "default_8bit";
        case PngOutputBitDepthPolicy::FollowSource:
            return "follow_source";
        default:
            return "unknown";
    }
}

[[nodiscard]] PngDeliveryPolicy
make_png_delivery_policy(const ExportOptions &export_options) noexcept
{
    return PngDeliveryPolicy{
        .output_bit_depth_policy = export_options.png_output_bit_depth_policy,
        .compression_level       = 1,
        .filter_strategy         = PngFilterStrategy::Average,
    };
}

[[nodiscard]] std::optional<PngEncodeOptions>
resolve_png_encoder_options(const PngDeliveryPolicy &policy) noexcept
{
    switch (policy.output_bit_depth_policy) {
        case PngOutputBitDepthPolicy::Default8Bit:
            return PngEncodeOptions{
                .compression_level    = policy.compression_level,
                .output_bit_depth     = PngOutputBitDepth::Eight,
                .dither_16bit_to_8bit = true,
                .filter_strategy      = policy.filter_strategy,
            };
        case PngOutputBitDepthPolicy::FollowSource:
            return PngEncodeOptions{
                .compression_level    = policy.compression_level,
                .output_bit_depth     = PngOutputBitDepth::PreserveSource,
                .dither_16bit_to_8bit = false,
                .filter_strategy      = policy.filter_strategy,
            };
        default:
            return std::nullopt;
    }
}

[[nodiscard]] ImageResult<PreparedPngDelivery>
prepare_png_delivery(const DecodedImage &image, const ExportOptions &export_options)
{
    const auto policy          = make_png_delivery_policy(export_options);
    const auto encoder_options = resolve_png_encoder_options(policy);
    if (!encoder_options.has_value()) {
        return ImageResult<PreparedPngDelivery>::failure(ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "PNG output bit depth policy is not supported.",
        });
    }

    PngEncoder      encoder;
    PngEncodeTiming preparation_timing;
    const auto      preparation_started      = SteadyClock::now();
    auto            prepared_image           = encoder.prepare_for_encoding(image,
                                                       encoder_options->output_bit_depth,
                                                       encoder_options->dither_16bit_to_8bit,
                                                       &preparation_timing);
    const auto      preparation_microseconds = elapsed_microseconds(preparation_started);
    if (!prepared_image.succeeded()) {
        return ImageResult<PreparedPngDelivery>::failure(prepared_image.error());
    }

    return ImageResult<PreparedPngDelivery>::success(PreparedPngDelivery{
        .policy                   = policy,
        .encoder_options          = *encoder_options,
        .prepared_image           = std::move(prepared_image).take_value(),
        .preparation_timing       = preparation_timing,
        .preparation_microseconds = preparation_microseconds,
    });
}

[[nodiscard]] TimingSummary summarize_timings(std::vector<std::uint64_t> samples)
{
    if (samples.empty()) {
        return {};
    }

    std::sort(samples.begin(), samples.end());
    return TimingSummary{
        .minimum_microseconds = samples.front(),
        .median_microseconds  = samples[samples.size() / 2U],
        .maximum_microseconds = samples.back(),
    };
}

[[nodiscard]] std::uint64_t median_value(std::vector<std::uint64_t> samples)
{
    if (samples.empty()) {
        return 0;
    }

    std::sort(samples.begin(), samples.end());
    return samples[samples.size() / 2U];
}

[[nodiscard]] ProcessSnapshot capture_process_snapshot() noexcept
{
    ProcessSnapshot snapshot;
#if defined(_WIN32)
    FILETIME created{};
    FILETIME exited{};
    FILETIME kernel{};
    FILETIME user{};
    if (GetProcessTimes(GetCurrentProcess(), &created, &exited, &kernel, &user) != 0) {
        const auto to_100_nanoseconds = [](FILETIME value) {
            ULARGE_INTEGER combined{};
            combined.LowPart  = value.dwLowDateTime;
            combined.HighPart = value.dwHighDateTime;
            return combined.QuadPart;
        };
        snapshot.cpu_microseconds = (to_100_nanoseconds(kernel) + to_100_nanoseconds(user)) / 10U;
    }

    PROCESS_MEMORY_COUNTERS memory_counters{};
    memory_counters.cb = sizeof(memory_counters);
    if (GetProcessMemoryInfo(GetCurrentProcess(), &memory_counters, sizeof(memory_counters)) != 0) {
        snapshot.peak_working_set_bytes = memory_counters.PeakWorkingSetSize;
    }
#endif
    return snapshot;
}

[[nodiscard]] std::filesystem::path path_from_utf8(const std::string &value)
{
    std::u8string utf8_path;
    utf8_path.reserve(value.size());
    for (const auto byte : value) {
        utf8_path.push_back(static_cast<char8_t>(static_cast<unsigned char>(byte)));
    }

    return std::filesystem::path(utf8_path);
}

[[nodiscard]] bool read_binary_file(const std::filesystem::path &path, std::vector<std::byte> &data)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) {
        return false;
    }

    const auto length = input.tellg();
    if (length <= 0
        || static_cast<std::uintmax_t>(length)
               > static_cast<std::uintmax_t>(std::numeric_limits<std::size_t>::max())
        || static_cast<std::uintmax_t>(length)
               > static_cast<std::uintmax_t>(std::numeric_limits<std::streamsize>::max())) {
        return false;
    }

    data.resize(static_cast<std::size_t>(length));
    input.seekg(0, std::ios::beg);
    input.read(reinterpret_cast<char *>(data.data()), static_cast<std::streamsize>(data.size()));
    return static_cast<bool>(input);
}

[[nodiscard]] bool write_new_binary_file(const std::filesystem::path  &path,
                                         const std::vector<std::byte> &data)
{
    std::error_code error;
    const auto      parent = path.parent_path();
    if (parent.empty() || !std::filesystem::is_directory(parent, error) || error
        || std::filesystem::exists(path, error) || error) {
        return false;
    }

    std::ofstream output(path, std::ios::binary | std::ios::out);
    if (!output) {
        return false;
    }

    output.write(reinterpret_cast<const char *>(data.data()),
                 static_cast<std::streamsize>(data.size()));
    return static_cast<bool>(output);
}

[[nodiscard]] ImageResult<DecodedImage> decode_input(const NativeRenderRequest &request)
{
    const auto input_path = path_from_utf8(request.input.path);
    switch (request.input.format) {
        case NativeImageFormat::Jpeg: {
            JpegDecoder decoder;
            return decoder.decode(input_path, DecodeOptions{});
        }

        case NativeImageFormat::Png: {
            PngDecoder decoder;
            return decoder.decode(input_path, DecodeOptions{});
        }

        default:
            return ImageResult<DecodedImage>::failure(ImageError{
                .code    = ImageErrorCode::UnsupportedFormat,
                .message = "The Native review request uses an unsupported input image format.",
            });
    }
}

[[nodiscard]] bool matches_declared_input(const DecodedImage        &image,
                                          const NativeRenderRequest &request)
{
    const auto expected_format =
        request.input.format == NativeImageFormat::Jpeg ? ImageFormat::Jpeg : ImageFormat::Png;
    return image.source_format() == expected_format
           && image.pixels().width() == static_cast<std::size_t>(request.input.pixel_size.width)
           && image.pixels().height() == static_cast<std::size_t>(request.input.pixel_size.height);
}

[[nodiscard]] bool encode_output(const DecodedImage        &image,
                                 const NativeRenderRequest &request,
                                 const PreparedPngDelivery *prepared_png_delivery,
                                 OutputTiming              *timing)
{
    if (timing == nullptr) {
        return false;
    }

    *timing                = {};
    const auto output_path = path_from_utf8(request.output.path);
    switch (request.output.format) {
        case NativeImageFormat::Jpeg: {
            if (!request.output.jpeg_quality.has_value()) {
                return false;
            }

            const auto preparation_started   = SteadyClock::now();
            const auto prepared              = watermark::core::prepare_for_jpeg(image);
            timing->preparation_microseconds = elapsed_microseconds(preparation_started);
            if (!prepared.succeeded()) {
                std::cerr << "JPEG preparation failed: " << prepared.error().message << '\n';
                return false;
            }

            JpegEncoder encoder;
            const auto  encoding_started = SteadyClock::now();
            const auto  encoded          = encoder.encode(
                prepared.value(), JpegEncodeOptions{.quality = *request.output.jpeg_quality});
            timing->encoding_microseconds = elapsed_microseconds(encoding_started);
            if (!encoded.succeeded()) {
                std::cerr << "JPEG encoding failed: " << encoded.error().message << '\n';
                return false;
            }

            timing->encoded_bytes      = encoded.value().data.size();
            timing->bits_per_channel   = 8;
            const auto write_started   = SteadyClock::now();
            const auto wrote           = write_new_binary_file(output_path, encoded.value().data);
            timing->write_microseconds = elapsed_microseconds(write_started);
            return wrote;
        }

        case NativeImageFormat::Png: {
            if (prepared_png_delivery == nullptr) {
                return false;
            }

            const auto     &delivery = *prepared_png_delivery;
            PngEncoder      encoder;
            PngEncodeTiming png_timing;
            const auto      png_encode_started = SteadyClock::now();
            const auto      encoded            = encoder.encode_prepared(delivery.prepared_image,
                                                         delivery.encoder_options.compression_level,
                                                         delivery.encoder_options.filter_strategy,
                                                         &png_timing);
            const auto png_encode_total_microseconds = elapsed_microseconds(png_encode_started);
            timing->quantization_microseconds =
                delivery.preparation_timing.quantization_microseconds;
            timing->encoding_microseconds = png_timing.encoding_microseconds;
            timing->preparation_microseconds =
                delivery.preparation_microseconds
                - std::min(delivery.preparation_microseconds, timing->quantization_microseconds)
                + png_encode_total_microseconds
                - std::min(png_encode_total_microseconds, timing->encoding_microseconds);
            if (!encoded.succeeded()) {
                std::cerr << "PNG encoding failed: " << encoded.error().message << '\n';
                return false;
            }

            timing->encoded_bytes = encoded.value().data.size();
            timing->bits_per_channel =
                delivery.prepared_image.image().pixels().format_info().bits_per_channel;
            timing->dithered_16bit_to_8bit = delivery.prepared_image.was_quantized();
            timing->png_delivery           = delivery.policy;
            const auto write_started       = SteadyClock::now();
            const auto wrote           = write_new_binary_file(output_path, encoded.value().data);
            timing->write_microseconds = elapsed_microseconds(write_started);
            return wrote;
        }

        default:
            return false;
    }
}

constexpr std::uint32_t k_benchmark_iterations        = 6;
constexpr std::uint32_t k_benchmark_warmup_iterations = 1;

[[nodiscard]] std::optional<PngBenchmarkEntry>
benchmark_png_encode(const PngPreparedImage &prepared_image,
                     int                     compression_level,
                     PngFilterStrategy       filter_strategy)
{
    PngEncoder                   encoder;
    std::vector<std::uint64_t>   samples;
    std::vector<std::uint64_t>   encoded_sizes;
    std::optional<std::uint64_t> stable_encoded_size;
    samples.reserve(k_benchmark_iterations - k_benchmark_warmup_iterations);
    encoded_sizes.reserve(k_benchmark_iterations - k_benchmark_warmup_iterations);
    for (std::uint32_t iteration = 0; iteration < k_benchmark_iterations; ++iteration) {
        PngEncodeTiming timing;
        const auto      encoded =
            encoder.encode_prepared(prepared_image, compression_level, filter_strategy, &timing);
        if (!encoded.succeeded()) {
            return std::nullopt;
        }
        const auto encoded_size = static_cast<std::uint64_t>(encoded.value().data.size());
        if (stable_encoded_size.has_value() && *stable_encoded_size != encoded_size) {
            return std::nullopt;
        }
        stable_encoded_size = encoded_size;
        if (iteration >= k_benchmark_warmup_iterations) {
            samples.push_back(timing.encoding_microseconds);
            encoded_sizes.push_back(encoded_size);
        }
    }

    return PngBenchmarkEntry{
        .compression_level = compression_level,
        .filter_strategy   = filter_strategy,
        .encoding          = summarize_timings(std::move(samples)),
        .encoded_bytes     = median_value(std::move(encoded_sizes)),
    };
}

[[nodiscard]] std::optional<BenchmarkReport>
run_benchmarks(const PreparedPngDelivery &prepared_delivery)
{
    if (prepared_delivery.policy.output_bit_depth_policy != PngOutputBitDepthPolicy::Default8Bit) {
        return std::nullopt;
    }

    const auto &pixels = prepared_delivery.prepared_image.image().pixels();
    if ((pixels.format() != PixelFormat::Rgb8 && pixels.format() != PixelFormat::Rgba8)
        || pixels.format_info().bits_per_channel != 8) {
        return std::nullopt;
    }

    BenchmarkReport report{
        .iterations                  = k_benchmark_iterations,
        .discarded_warmup_iterations = k_benchmark_warmup_iterations,
        .source_policy               = prepared_delivery.policy,
        .prepared_pixel_format       = pixels.format(),
        .prepared_row_stride         = pixels.row_stride(),
    };
    struct Candidate {
        int               compression_level;
        PngFilterStrategy filter_strategy;
    };
    constexpr std::array<Candidate, 6> candidates{
        Candidate{1, PngFilterStrategy::Default},
        Candidate{1, PngFilterStrategy::Average},
        Candidate{1, PngFilterStrategy::None},
        Candidate{3, PngFilterStrategy::Default},
        Candidate{3, PngFilterStrategy::Average},
        Candidate{3, PngFilterStrategy::None},
    };
    for (const auto candidate : candidates) {
        const auto entry = benchmark_png_encode(prepared_delivery.prepared_image,
                                                candidate.compression_level,
                                                candidate.filter_strategy);
        if (!entry.has_value()) {
            return std::nullopt;
        }
        report.png_delivery_candidates.push_back(*entry);
    }
    return report;
}

void write_timing_summary(std::ostream        &output,
                          const TimingSummary &summary,
                          const auto          &milliseconds)
{
    output << "{\"min\": " << milliseconds(summary.minimum_microseconds)
           << ", \"median\": " << milliseconds(summary.median_microseconds)
           << ", \"max\": " << milliseconds(summary.maximum_microseconds) << '}';
}

void write_png_benchmark_entry(std::ostream            &output,
                               const PngBenchmarkEntry &entry,
                               const auto              &milliseconds)
{
    output << "      {\n"
           << "        \"compression_level\": " << entry.compression_level << ",\n"
           << "        \"filter\": \"" << png_filter_strategy_name(entry.filter_strategy) << "\",\n"
           << "        \"encoding_ms\": ";
    write_timing_summary(output, entry.encoding, milliseconds);
    output << ",\n"
           << "        \"encoded_bytes_median\": " << entry.encoded_bytes << "\n"
           << "      }";
}

[[nodiscard]] bool write_new_timing_file(const std::filesystem::path &path,
                                         const TimingReport          &timing,
                                         const NativeRenderRequest   &request)
{
    std::error_code error;
    const auto      parent = path.parent_path();
    if (parent.empty() || !std::filesystem::is_directory(parent, error) || error
        || std::filesystem::exists(path, error) || error) {
        return false;
    }

    std::ofstream output(path, std::ios::out | std::ios::trunc);
    if (!output) {
        return false;
    }

    const auto milliseconds = [](std::uint64_t microseconds) {
        return static_cast<double>(microseconds) / 1000.0;
    };
    output << std::fixed << std::setprecision(3);
    output << "{\n"
           << "  \"schema_version\": 1,\n"
           << "  \"input\": {\n"
           << "    \"format\": \"" << format_name(request.input.format) << "\",\n"
           << "    \"file_bytes\": " << timing.input_file_bytes << ",\n"
           << "    \"width\": " << timing.input_width << ",\n"
           << "    \"height\": " << timing.input_height << ",\n"
           << "    \"bits_per_channel\": "
           << static_cast<unsigned int>(timing.input_bits_per_channel) << "\n"
           << "  },\n"
           << "  \"output\": {\n"
           << "    \"format\": \"" << format_name(request.output.format) << "\",\n"
           << "    \"encoded_bytes\": " << timing.output.encoded_bytes << ",\n"
           << "    \"bits_per_channel\": "
           << static_cast<unsigned int>(timing.output.bits_per_channel) << ",\n"
           << "    \"dithered_16bit_to_8bit\": "
           << (timing.output.dithered_16bit_to_8bit ? "true" : "false");
    if (timing.output.png_delivery.has_value()) {
        const auto &delivery = *timing.output.png_delivery;
        output << ",\n"
               << "    \"png_delivery\": {\n"
               << "      \"bit_depth_policy\": \""
               << png_output_bit_depth_policy_name(delivery.output_bit_depth_policy) << "\",\n"
               << "      \"compression_level\": " << delivery.compression_level << ",\n"
               << "      \"filter\": \"" << png_filter_strategy_name(delivery.filter_strategy)
               << "\"\n"
               << "    }";
    }
    output << "\n"
           << "  },\n"
           << "  \"timings_ms\": {\n"
           << "    \"request_read\": " << milliseconds(timing.request_read_microseconds) << ",\n"
           << "    \"request_parse\": " << milliseconds(timing.request_parse_microseconds) << ",\n"
           << "    \"input_decode\": " << milliseconds(timing.input_decode_microseconds) << ",\n"
           << "    \"input_validation\": " << milliseconds(timing.input_validation_microseconds)
           << ",\n"
           << "    \"render\": " << milliseconds(timing.render_microseconds) << ",\n"
           << "    \"output_preparation\": " << milliseconds(timing.output.preparation_microseconds)
           << ",\n"
           << "    \"output_quantization\": "
           << milliseconds(timing.output.quantization_microseconds) << ",\n"
           << "    \"output_encoding\": " << milliseconds(timing.output.encoding_microseconds)
           << ",\n"
           << "    \"output_write\": " << milliseconds(timing.output.write_microseconds) << ",\n"
           << "    \"total\": " << milliseconds(timing.total_microseconds) << "\n"
           << "  },\n"
           << "  \"process\": {\n"
           << "    \"cpu_ms\": " << milliseconds(timing.process_cpu_microseconds) << ",\n"
           << "    \"peak_working_set_bytes\": " << timing.peak_working_set_bytes << "\n"
           << "  },\n"
           << "  \"render_timings_ms\": {\n"
           << "    \"canvas_allocate\": "
           << milliseconds(timing.render_timing.canvas_allocate_microseconds) << ",\n"
           << "    \"canvas_clear\": "
           << milliseconds(timing.render_timing.canvas_clear_microseconds) << ",\n"
           << "    \"background_cover\": "
           << milliseconds(timing.render_timing.background_cover_microseconds) << ",\n"
           << "    \"background_blur\": "
           << milliseconds(timing.render_timing.background_blur_microseconds) << ",\n"
           << "    \"source_place\": "
           << milliseconds(timing.render_timing.source_place_microseconds) << ",\n"
           << "    \"border_render\": "
           << milliseconds(timing.render_timing.border_render_microseconds) << ",\n"
           << "    \"shadow\": " << milliseconds(timing.render_timing.shadow_microseconds) << ",\n"
           << "    \"infobar_layout\": "
           << milliseconds(timing.render_timing.infobar_layout_microseconds) << ",\n"
           << "    \"text_measure\": "
           << milliseconds(timing.render_timing.text_measure_microseconds) << ",\n"
           << "    \"text_rasterize\": "
           << milliseconds(timing.render_timing.text_rasterize_microseconds) << ",\n"
           << "    \"text_composite\": "
           << milliseconds(timing.render_timing.text_composite_microseconds) << ",\n"
           << "    \"logo_decode\": " << milliseconds(timing.render_timing.logo_decode_microseconds)
           << ",\n"
           << "    \"logo_resize\": " << milliseconds(timing.render_timing.logo_resize_microseconds)
           << ",\n"
           << "    \"logo_composite\": "
           << milliseconds(timing.render_timing.logo_composite_microseconds) << ",\n"
           << "    \"connector_render\": "
           << milliseconds(timing.render_timing.connector_render_microseconds) << ",\n"
           << "    \"color_transform\": "
           << milliseconds(timing.render_timing.color_transform_microseconds) << ",\n"
           << "    \"other\": " << milliseconds(timing.render_timing.other_microseconds) << "\n"
           << "  },\n"
           << "  \"render_diagnostics\": {\n"
           << "    \"source_place_mode\": \""
           << source_placement_mode_name(timing.render_timing.diagnostics.source_placement_mode)
           << "\",\n"
           << "    \"source_format\": \""
           << pixel_format_name(timing.render_timing.diagnostics.source_format) << "\",\n"
           << "    \"destination_format\": \""
           << pixel_format_name(timing.render_timing.diagnostics.destination_format) << "\",\n"
           << "    \"source_pixels\": " << timing.render_timing.diagnostics.source_pixels << ",\n"
           << "    \"source_bytes_processed\": "
           << timing.render_timing.diagnostics.source_bytes_processed << "\n"
           << "  },\n"
           << "  \"buffer_diagnostics\": {\n"
           << "    \"decoded_source_bytes\": " << timing.buffer_diagnostics.decoded_source_bytes
           << ",\n"
           << "    \"rendered_frame_bytes\": " << timing.buffer_diagnostics.rendered_frame_bytes
           << ",\n"
           << "    \"quantization_buffer_bytes\": "
           << timing.buffer_diagnostics.quantization_buffer_bytes << ",\n"
           << "    \"simultaneously_owned_full_frame_buffers\": "
           << timing.buffer_diagnostics.simultaneously_owned_full_frame_buffers << "\n"
           << "  },\n"
           << "  \"cpu_diagnostics\": {\n"
           << "    \"hardware_threads\": " << timing.cpu_diagnostics.hardware_threads << ",\n"
           << "    \"cpu_to_wall_ratio\": " << timing.cpu_diagnostics.cpu_to_wall_ratio << "\n"
           << "  },\n";
    if (timing.benchmark.has_value()) {
        const auto &benchmark = *timing.benchmark;
        output << "  \"benchmark\": {\n"
               << "    \"iterations\": " << benchmark.iterations << ",\n"
               << "    \"discarded_warmup_iterations\": " << benchmark.discarded_warmup_iterations
               << ",\n"
               << "    \"prepared_delivery\": {\n"
               << "      \"bit_depth_policy\": \""
               << png_output_bit_depth_policy_name(benchmark.source_policy.output_bit_depth_policy)
               << "\",\n"
               << "      \"compression_level\": " << benchmark.source_policy.compression_level
               << ",\n"
               << "      \"filter\": \""
               << png_filter_strategy_name(benchmark.source_policy.filter_strategy) << "\",\n"
               << "      \"pixel_format\": \"" << pixel_format_name(benchmark.prepared_pixel_format)
               << "\",\n"
               << "      \"row_stride\": " << benchmark.prepared_row_stride << "\n"
               << "    },\n"
               << "    \"png_delivery_candidates\": [\n";
        for (std::size_t index = 0; index < benchmark.png_delivery_candidates.size(); ++index) {
            write_png_benchmark_entry(
                output, benchmark.png_delivery_candidates[index], milliseconds);
            output << (index + 1U == benchmark.png_delivery_candidates.size() ? "\n" : ",\n");
        }
        output << "    ]\n"
               << "  },\n";
    }
    output << "  \"request_bytes\": " << timing.request_bytes << "\n"
           << "}\n";
    return static_cast<bool>(output);
}

struct CommandLineOptions {
    std::filesystem::path                request_path;
    std::optional<std::filesystem::path> timing_path;
    ExportOptions                        export_options;
    bool                                 benchmark = false;
};

[[nodiscard]] std::optional<CommandLineOptions> parse_command_line(int   argument_count,
                                                                   char *arguments[])
{
    if (argument_count < 2 || arguments[1] == nullptr || arguments[1][0] == '\0') {
        return std::nullopt;
    }

    CommandLineOptions options{
        .request_path = std::filesystem::u8path(arguments[1]),
    };
    for (int index = 2; index < argument_count; ++index) {
        const std::string_view argument(arguments[index] == nullptr ? "" : arguments[index]);
        if (argument == "--timing" && index + 1 < argument_count && arguments[index + 1] != nullptr
            && arguments[index + 1][0] != '\0' && !options.timing_path.has_value()) {
            options.timing_path = std::filesystem::u8path(arguments[++index]);
            continue;
        }
        if (argument == "--benchmark" && !options.benchmark) {
            options.benchmark = true;
            continue;
        }
        if (argument == "--png-bit-depth-policy" && index + 1 < argument_count
            && arguments[index + 1] != nullptr) {
            const std::string_view value(arguments[++index]);
            if (value == "default-8bit") {
                options.export_options.png_output_bit_depth_policy =
                    PngOutputBitDepthPolicy::Default8Bit;
                continue;
            }
            if (value == "follow-source") {
                options.export_options.png_output_bit_depth_policy =
                    PngOutputBitDepthPolicy::FollowSource;
                continue;
            }
            return std::nullopt;
        }
        return std::nullopt;
    }

    return options.benchmark && !options.timing_path.has_value()
               ? std::nullopt
               : std::optional<CommandLineOptions>(std::move(options));
}

[[nodiscard]] bool render_request(const CommandLineOptions &options)
{
    const auto            &request_path    = options.request_path;
    const auto             total_started   = SteadyClock::now();
    const auto             process_started = capture_process_snapshot();
    TimingReport           timing;
    std::vector<std::byte> payload;
    const auto             request_read_started = SteadyClock::now();
    if (!read_binary_file(request_path, payload)) {
        std::cerr << "Cannot read Native review request '" << request_path.string() << "'.\n";
        return false;
    }
    timing.request_read_microseconds = elapsed_microseconds(request_read_started);
    timing.request_bytes             = payload.size();

    const RenderRequestEnvelope envelope{
        .contract_version = watermark::core::k_render_contract_version,
        .encoding         = RenderRequestEncoding::JsonUtf8,
        .payload          = payload.data(),
        .payload_size     = payload.size(),
    };
    const auto request_parse_started  = SteadyClock::now();
    auto       parsed                 = watermark::core::parse_native_render_request(envelope);
    timing.request_parse_microseconds = elapsed_microseconds(request_parse_started);
    if (!parsed.succeeded() || !parsed.request.has_value()) {
        std::cerr << "Native review request parse failed at " << parsed.error.path << ": "
                  << parsed.error.message << '\n';
        return false;
    }

    const auto &request              = *parsed.request;
    timing.input_file_bytes          = file_size_or_zero(path_from_utf8(request.input.path));
    const auto input_decode_started  = SteadyClock::now();
    auto       source                = decode_input(request);
    timing.input_decode_microseconds = elapsed_microseconds(input_decode_started);
    if (!source.succeeded()) {
        std::cerr << "Native review input decode failed: " << source.error().message << '\n';
        return false;
    }
    const auto input_validation_started = SteadyClock::now();
    if (!matches_declared_input(source.value(), request)) {
        std::cerr
            << "Native review input pixels do not match the managed v8 request declaration.\n";
        return false;
    }
    timing.input_validation_microseconds = elapsed_microseconds(input_validation_started);
    timing.input_width            = static_cast<std::uint32_t>(source.value().pixels().width());
    timing.input_height           = static_cast<std::uint32_t>(source.value().pixels().height());
    timing.input_bits_per_channel = source.value().pixels().format_info().bits_per_channel;

    RasterFrameRenderer          renderer;
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   render_started = SteadyClock::now();
    auto                         rendered =
        renderer.render(source.value(), request.composition, &diagnostics, &timing.render_timing);
    timing.render_microseconds = elapsed_microseconds(render_started);
    if (!rendered.succeeded()) {
        std::cerr << "Native text rasterization failed: " << rendered.error().message << '\n';
        return false;
    }
    for (const auto &warning : diagnostics.warnings) {
        std::cerr << "Native text warning [" << warning.item_id << "]: " << warning.message << '\n';
    }

    timing.buffer_diagnostics.decoded_source_bytes = source.value().pixels().size_bytes();
    timing.buffer_diagnostics.rendered_frame_bytes = rendered.value().pixels().size_bytes();
    std::optional<PreparedPngDelivery> prepared_png_delivery;
    if (request.output.format == NativeImageFormat::Png) {
        auto prepared = prepare_png_delivery(rendered.value(), options.export_options);
        if (!prepared.succeeded()) {
            std::cerr << "PNG delivery preparation failed: " << prepared.error().message << '\n';
            return false;
        }
        prepared_png_delivery.emplace(std::move(prepared).take_value());
    }

    if (prepared_png_delivery.has_value()
        && prepared_png_delivery->prepared_image.was_quantized()) {
        timing.buffer_diagnostics.quantization_buffer_bytes = static_cast<std::uint64_t>(
            prepared_png_delivery->prepared_image.image().pixels().size_bytes());
    }
    timing.buffer_diagnostics.simultaneously_owned_full_frame_buffers =
        2U + (timing.buffer_diagnostics.quantization_buffer_bytes == 0 ? 0U : 1U);

    if (!encode_output(rendered.value(),
                       request,
                       prepared_png_delivery.has_value() ? &*prepared_png_delivery : nullptr,
                       &timing.output)) {
        std::cerr << "Native review output must be a new writable path declared by the request.\n";
        return false;
    }

    timing.total_microseconds    = elapsed_microseconds(total_started);
    const auto process_completed = capture_process_snapshot();
    timing.process_cpu_microseconds =
        process_completed.cpu_microseconds >= process_started.cpu_microseconds
            ? process_completed.cpu_microseconds - process_started.cpu_microseconds
            : 0U;
    timing.peak_working_set_bytes = process_completed.peak_working_set_bytes;
#if defined(_WIN32)
    timing.cpu_diagnostics.hardware_threads = GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
#endif
    timing.cpu_diagnostics.cpu_to_wall_ratio =
        timing.total_microseconds == 0 ? 0.0
                                       : static_cast<double>(timing.process_cpu_microseconds)
                                             / static_cast<double>(timing.total_microseconds);

    if (options.benchmark) {
        std::cerr
            << "Running PNG delivery benchmark matrix; this intentionally takes several minutes.\n";
        if (!prepared_png_delivery.has_value()) {
            std::cerr << "PNG delivery benchmark requires PNG output.\n";
            return false;
        }
        const auto benchmark = run_benchmarks(*prepared_png_delivery);
        if (!benchmark.has_value()) {
            std::cerr << "Export benchmark failed.\n";
            return false;
        }
        timing.benchmark = std::move(*benchmark);
    }

    if (options.timing_path.has_value()
        && !write_new_timing_file(*options.timing_path, timing, request)) {
        std::cerr << "Cannot write timing report '" << options.timing_path->string()
                  << "'; it must be a new path in an existing directory.\n";
        return false;
    }

    std::cout << path_from_utf8(request.output.path).string() << '\n';
    return true;
}

} // namespace

int main(int argument_count, char *arguments[])
{
    const auto options = parse_command_line(argument_count, arguments);
    if (!options.has_value()) {
        std::cerr << "Usage: native_text_rasterization_visual_review <managed-v6-request.json> "
                  << "[--timing <new-timing.json>] [--benchmark] "
                  << "[--png-bit-depth-policy default-8bit|follow-source]\n"
                  << "  --benchmark requires --timing and runs six iterations per case, "
                  << "discarding the first warm-up.\n";
        return 1;
    }

    return render_request(*options) ? 0 : 2;
}
