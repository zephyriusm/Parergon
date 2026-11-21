#include <algorithm>
#include <array>
#include <bit>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <memory>
#include <span>
#include <stdexcept>
#include <vector>

#include <lcms2.h>

#include "joining_thread.h"
#include "source_curve_transform.h"
#include "watermark_core/color_management.h"
#include "watermark_core/pixel_format.h"

namespace {

using watermark::core::PixelFormat;
using watermark::core::RgbColorProfile;
using watermark::core::detail::SourceCurveTables;
using watermark::core::detail::SourceCurveTransform;

struct Xyz {
    float x;
    float y;
    float z;
};
static_assert(sizeof(Xyz) == sizeof(float) * 3U);

struct ProfileDeleter {
    void operator()(void *profile) const noexcept
    {
        if (profile != nullptr)
            cmsCloseProfile(profile);
    }
};
struct TransformDeleter {
    void operator()(void *transform) const noexcept
    {
        if (transform != nullptr)
            cmsDeleteTransform(transform);
    }
};
struct ContextDeleter {
    void operator()(void *context) const noexcept
    {
        if (context != nullptr)
            cmsDeleteContext(static_cast<cmsContext>(context));
    }
};
using ProfileOwner   = std::unique_ptr<void, ProfileDeleter>;
using TransformOwner = std::unique_ptr<void, TransformDeleter>;
using ContextOwner   = std::unique_ptr<void, ContextDeleter>;

enum class ProfileMode { NativeDefault, ExplicitIcc };

cmsUInt32Number lcms_format(PixelFormat format)
{
    switch (format) {
        case PixelFormat::Rgb8:
            return TYPE_RGB_8;
        case PixelFormat::Rgba8:
            return TYPE_RGBA_8;
        case PixelFormat::Rgb16:
            return TYPE_RGB_16;
        case PixelFormat::Rgba16:
            return TYPE_RGBA_16;
        default:
            throw std::invalid_argument("Unsupported test format.");
    }
}

struct WorkerResources {
    // All LCMS state is independent; reverse destruction closes the context last.
    ContextOwner   context;
    ProfileOwner   profile;
    ProfileOwner   xyz;
    TransformOwner transform;

    WorkerResources(ProfileMode                   mode,
                    const std::vector<std::byte> &bytes,
                    PixelFormat                   format,
                    cmsUInt32Number               intent)
        : context(cmsCreateContext(nullptr, nullptr))
    {
        if (!context)
            throw std::runtime_error("Could not create independent LCMS context.");
        const auto native_context = static_cast<cmsContext>(context.get());
        profile.reset(mode == ProfileMode::NativeDefault
                          ? cmsCreate_sRGBProfileTHR(native_context)
                          : cmsOpenProfileFromMemTHR(native_context,
                                                     bytes.data(),
                                                     static_cast<cmsUInt32Number>(bytes.size())));
        xyz.reset(cmsCreateXYZProfileTHR(native_context));
        if (!profile || !xyz)
            throw std::runtime_error("Could not create test profiles.");
        transform.reset(cmsCreateTransformTHR(native_context,
                                              profile.get(),
                                              lcms_format(format),
                                              xyz.get(),
                                              TYPE_XYZ_FLT,
                                              intent,
                                              cmsFLAGS_BLACKPOINTCOMPENSATION));
        if (!transform)
            throw std::runtime_error("Could not create reference transform.");
    }
};

std::vector<std::byte> read_file(const std::filesystem::path &path)
{
    std::ifstream file(path, std::ios::binary | std::ios::ate);
    if (!file || file.tellg() <= 0)
        throw std::runtime_error("Could not open ICC fixture.");
    std::vector<std::byte> bytes(static_cast<std::size_t>(file.tellg()));
    file.seekg(0, std::ios::beg);
    file.read(reinterpret_cast<char *>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
    if (!file)
        throw std::runtime_error("Could not read ICC fixture.");
    return bytes;
}

std::vector<std::uint16_t> make_input(PixelFormat format)
{
    const auto channels = watermark::core::get_pixel_format_info(format).channel_count;
    std::vector<std::uint16_t>             samples;
    constexpr std::array<std::uint16_t, 4> alphas{0U, 1U, 65534U, 65535U};
    std::size_t                            pixel = 0;
    const auto append = [&](std::uint16_t red, std::uint16_t green, std::uint16_t blue) {
        samples.push_back(red);
        samples.push_back(green);
        samples.push_back(blue);
        if (channels == 4U)
            samples.push_back(alphas[pixel % alphas.size()]);
        ++pixel;
    };
    // Every channel covers all 65536 integer codes, including hidden RGB at
    // alpha zero. These permutations do not enumerate all RGB combinations.
    for (std::size_t code = 0; code < 65536U; ++code) {
        append(static_cast<std::uint16_t>(code),
               static_cast<std::uint16_t>((code * 257U) & 65535U),
               static_cast<std::uint16_t>(65535U - code));
    }
    // Cross-channel boundary combinations complement the integer permutations.
    constexpr std::array<std::uint16_t, 13> levels{
        0U, 1U, 2U, 127U, 128U, 255U, 256U, 257U, 32767U, 32768U, 65533U, 65534U, 65535U};
    for (const auto red : levels) {
        for (const auto green : levels) {
            for (const auto blue : levels)
                append(red, green, blue);
        }
    }
    return samples;
}

bool same_bits(const std::vector<Xyz> &expected, const std::vector<Xyz> &actual)
{
    if (expected.size() != actual.size())
        return false;
    for (std::size_t i = 0; i < expected.size(); ++i) {
        const std::array expected_bits{std::bit_cast<std::uint32_t>(expected[i].x),
                                       std::bit_cast<std::uint32_t>(expected[i].y),
                                       std::bit_cast<std::uint32_t>(expected[i].z)};
        const std::array actual_bits{std::bit_cast<std::uint32_t>(actual[i].x),
                                     std::bit_cast<std::uint32_t>(actual[i].y),
                                     std::bit_cast<std::uint32_t>(actual[i].z)};
        if (expected_bits != actual_bits) {
            std::fprintf(stderr, "XYZ float bits differ at pixel %zu.\n", i);
            return false;
        }
    }
    return true;
}

void apply(const SourceCurveTransform       &transform,
           const std::vector<std::uint16_t> &input,
           std::vector<Xyz>                 &output)
{
    transform.apply(std::span<const std::uint16_t>(input), std::span<Xyz>(output));
}

std::vector<Xyz>
reference(cmsHTRANSFORM transform, const std::vector<std::uint16_t> &input, std::size_t channels)
{
    std::vector<Xyz> output(input.size() / channels);
    cmsDoTransform(
        transform, input.data(), output.data(), static_cast<cmsUInt32Number>(output.size()));
    return output;
}

bool matches_all_formats_profiles_and_intents(const std::vector<std::byte> &explicit_srgb)
{
    constexpr std::array formats{PixelFormat::Rgb16, PixelFormat::Rgba16};
    constexpr std::array intents{INTENT_PERCEPTUAL,
                                 INTENT_RELATIVE_COLORIMETRIC,
                                 INTENT_SATURATION,
                                 INTENT_ABSOLUTE_COLORIMETRIC};
    for (const auto mode : {ProfileMode::NativeDefault, ProfileMode::ExplicitIcc}) {
        for (const auto format : formats) {
            const auto input    = make_input(format);
            const auto channels = watermark::core::get_pixel_format_info(format).channel_count;
            const auto original_input = input;
            for (const auto intent : intents) {
                auto first_resources =
                    std::make_unique<WorkerResources>(mode, explicit_srgb, format, intent);
                auto first = SourceCurveTransform::create(first_resources->transform.get(), format);
                if (!first || !first->tables()) {
                    std::fprintf(
                        stderr,
                        "Expected supported transform for mode %u, format %u, intent %u.\n",
                        static_cast<unsigned>(mode),
                        static_cast<unsigned>(format),
                        static_cast<unsigned>(intent));
                    return false;
                }
                for (const auto &table : first->tables()->channels) {
                    if (table.size() != SourceCurveTables::kEntries)
                        return false;
                }
                const auto first_reference =
                    reference(first_resources->transform.get(), input, channels);
                std::vector<Xyz> first_output(first_reference.size());
                apply(*first, input, first_output);
                if (!same_bits(first_reference, first_output))
                    return false;

                WorkerResources second_resources(mode, explicit_srgb, format, intent);
                auto            second = SourceCurveTransform::create(
                    second_resources.transform.get(), format, first->tables());
                if (!second || second->tables().get() != first->tables().get())
                    return false;
                const auto second_reference =
                    reference(second_resources.transform.get(), input, channels);
                std::vector<Xyz> second_output(second_reference.size());
                // Each candidate evaluates its own remaining pipeline while
                // reading the same immutable arrays and source samples.
                watermark::core::detail::JoiningThread helper(
                    [&] { apply(*second, input, second_output); });
                apply(*first, input, first_output);
                helper.join();
                if (!same_bits(first_reference, first_output)
                    || !same_bits(second_reference, second_output))
                    return false;

                // Sharing must not borrow the first candidate's pipeline,
                // context, profiles or transform handles.
                first.reset();
                first_resources.reset();
                std::fill(second_output.begin(), second_output.end(), Xyz{-1.0F, -2.0F, -3.0F});
                apply(*second, input, second_output);
                if (!same_bits(second_reference, second_output) || input != original_input)
                    return false;
            }
        }
    }
    return true;
}

bool keeps_native_default_and_declared_srgb_distinct(const std::vector<std::byte> &explicit_srgb)
{
    WorkerResources fresh(ProfileMode::NativeDefault,
                          explicit_srgb,
                          PixelFormat::Rgb16,
                          INTENT_RELATIVE_COLORIMETRIC);
    WorkerResources declared(
        ProfileMode::ExplicitIcc, explicit_srgb, PixelFormat::Rgb16, INTENT_RELATIVE_COLORIMETRIC);
    auto native   = SourceCurveTransform::create(fresh.transform.get(), PixelFormat::Rgb16);
    auto embedded = SourceCurveTransform::create(declared.transform.get(), PixelFormat::Rgb16);
    if (!native || !embedded || native->tables().get() == embedded->tables().get())
        return false;
    const auto       input = make_input(PixelFormat::Rgb16);
    std::vector<Xyz> output(input.size() / 3U);
    apply(*native, input, output);
    if (!same_bits(reference(fresh.transform.get(), input, 3U), output))
        return false;
    apply(*embedded, input, output);
    return same_bits(reference(declared.transform.get(), input, 3U), output);
}

bool rejects_unsupported_transforms(const std::vector<std::byte> &explicit_srgb,
                                    const std::vector<std::byte> &clut_icc)
{
    for (const auto format : {PixelFormat::Rgb8, PixelFormat::Rgba8}) {
        WorkerResources eight_bit(
            ProfileMode::NativeDefault, explicit_srgb, format, INTENT_RELATIVE_COLORIMETRIC);
        if (SourceCurveTransform::create(eight_bit.transform.get(), format))
            return false;
        // A caller-supplied enum cannot disguise an actual 8-bit formatter.
        if (SourceCurveTransform::create(eight_bit.transform.get(), PixelFormat::Rgb16))
            return false;
    }
    for (const auto format : {PixelFormat::Rgb16, PixelFormat::Rgba16}) {
        WorkerResources clut(
            ProfileMode::ExplicitIcc, clut_icc, format, INTENT_RELATIVE_COLORIMETRIC);
        bool        found_clut = false;
        const auto *pipeline   = cmsGetTransformPipeline(clut.transform.get());
        for (auto *stage = cmsPipelineGetPtrToFirstStage(pipeline); stage;
             stage       = cmsStageNext(stage)) {
            found_clut |= cmsStageType(stage) == cmsSigCLutElemType;
        }
        if (!found_clut || SourceCurveTransform::create(clut.transform.get(), format))
            return false;
    }
    return !SourceCurveTransform::create(nullptr, PixelFormat::Rgb16);
}

bool rejects_invalid_shared_arrays_and_short_input(const std::vector<std::byte> &explicit_srgb)
{
    WorkerResources resources(ProfileMode::NativeDefault,
                              explicit_srgb,
                              PixelFormat::Rgba16,
                              INTENT_RELATIVE_COLORIMETRIC);
    const auto      transform    = resources.transform.get();
    auto            empty_tables = std::make_shared<SourceCurveTables>();
    if (SourceCurveTransform::create(transform, PixelFormat::Rgba16, empty_tables))
        return false;
    for (const auto invalid_size :
         {SourceCurveTables::kEntries - 1U, SourceCurveTables::kEntries + 1U}) {
        auto invalid = std::make_shared<SourceCurveTables>();
        for (auto &table : invalid->channels)
            table.resize(SourceCurveTables::kEntries);
        invalid->channels[1].resize(invalid_size);
        if (SourceCurveTransform::create(transform, PixelFormat::Rgba16, invalid))
            return false;
    }
    auto candidate = SourceCurveTransform::create(transform, PixelFormat::Rgba16);
    if (!candidate)
        return false;
    const std::vector<std::uint16_t> insufficient{0U, 0U, 0U, 0U, 65535U, 65535U, 65535U};
    const std::vector<Xyz>           sentinel(2, Xyz{-1.0F, -2.0F, -3.0F});
    auto                             output = sentinel;
    apply(*candidate, insufficient, output);
    if (!same_bits(sentinel, output))
        return false;
    const std::vector<std::uint16_t> empty_input;
    apply(*candidate, empty_input, output);
    if (!same_bits(sentinel, output))
        return false;
    std::vector<Xyz> empty_output;
    apply(*candidate, insufficient, empty_output);
    return empty_output.empty();
}

} // namespace

int main(int argc, char **argv)
{
    try {
        if (argc < 2)
            throw std::runtime_error("Expected test4.icc fixture path.");
        auto generated = RgbColorProfile::create_srgb();
        if (!generated.succeeded())
            throw std::runtime_error(generated.error().message);
        // This case deliberately declares the public API's serialized bytes as
        // explicit ICC, while NativeDefault independently uses fresh handles.
        const auto explicit_srgb = generated.value().icc_data();
        const auto clut_icc      = read_file(std::filesystem::path(argv[1]));
        if (!matches_all_formats_profiles_and_intents(explicit_srgb))
            return 1;
        if (!keeps_native_default_and_declared_srgb_distinct(explicit_srgb))
            return 2;
        if (!rejects_unsupported_transforms(explicit_srgb, clut_icc))
            return 3;
        if (!rejects_invalid_shared_arrays_and_short_input(explicit_srgb))
            return 4;
        return 0;
    } catch (const std::exception &error) {
        std::fprintf(stderr, "Source curve transform test failed: %s\n", error.what());
        return 5;
    }
}
