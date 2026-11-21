#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <memory>
#include <span>
#include <vector>

#include <lcms2.h>

#include "watermark_core/pixel_format.h"

namespace watermark::core::detail {

struct SourceCurveTables {
    static constexpr std::size_t kEntries = 65536U;

    std::array<std::vector<float>, 3> channels;
};

// Exact integer-domain evaluation of a supported RGB16/RGBA16 transform's
// initial curves. Each instance owns an independent remaining LCMS pipeline.
class SourceCurveTransform final {
    class ConstructionKey {
        friend class SourceCurveTransform;
        ConstructionKey() noexcept = default;

    public:
        ConstructionKey(ConstructionKey &&) noexcept = default;
    };

public:
    // The private key permits make_unique without exposing general construction.
    explicit SourceCurveTransform(ConstructionKey) noexcept;
    ~SourceCurveTransform();

    SourceCurveTransform(const SourceCurveTransform &)            = delete;
    SourceCurveTransform &operator=(const SourceCurveTransform &) = delete;
    SourceCurveTransform(SourceCurveTransform &&)                 = delete;
    SourceCurveTransform &operator=(SourceCurveTransform &&)      = delete;

    // shared_tables may only come from another instance in the same composite,
    // created for the same validated source profile, intent, BPC and format.
    // The caller guarantees that semantic identity; table sizes are checked
    // here. Never reuse tables across unrelated requests or profiles.
    // Unsupported layouts and all initialization failures return nullptr so
    // the caller can retain its original cmsDoTransform path.
    [[nodiscard]] static std::unique_ptr<SourceCurveTransform>
    create(cmsHTRANSFORM                            transform,
           PixelFormat                              format,
           std::shared_ptr<const SourceCurveTables> shared_tables = {}) noexcept;

    [[nodiscard]] const std::shared_ptr<const SourceCurveTables> &tables() const noexcept;

    // Xyz is a three-float aggregate with the compositor's linear XYZ layout.
    // Empty output or insufficient input leaves all output untouched. Normal
    // callers supply validated, complete interleaved rows. Check bounds once,
    // then retain a branch-free per-pixel format path and precise FP semantics.
    template <class Xyz>
    void apply(std::span<const std::uint16_t> input, std::span<Xyz> output) const noexcept
    {
        if (output.empty() || _input_channels == 0U
            || output.size() > input.size() / _input_channels) {
            return;
        }

        std::array<float, 3> curve_output{};
        std::array<float, 3> pipeline_output{};
        constexpr double     max_encoded_xyz = 1.0 + 32767.0 / 32768.0;
        for (std::size_t pixel = 0; pixel < output.size(); ++pixel) {
            for (std::size_t channel = 0; channel < 3U; ++channel) {
                curve_output[channel] =
                    _tables->channels[channel][input[pixel * _input_channels + channel]];
            }
            cmsPipelineEvalFloat(curve_output.data(), pipeline_output.data(), _remaining.get());
            output[pixel] = Xyz{
                static_cast<float>(pipeline_output[0] * max_encoded_xyz),
                static_cast<float>(pipeline_output[1] * max_encoded_xyz),
                static_cast<float>(pipeline_output[2] * max_encoded_xyz),
            };
        }
    }

private:
    struct PipelineDeleter {
        void operator()(cmsPipeline *pipeline) const noexcept;
    };

    std::unique_ptr<cmsPipeline, PipelineDeleter> _remaining;
    std::shared_ptr<const SourceCurveTables>      _tables;
    std::size_t                                   _input_channels = 0;
};

} // namespace watermark::core::detail
