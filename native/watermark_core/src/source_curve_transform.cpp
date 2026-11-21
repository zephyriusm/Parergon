#include "source_curve_transform.h"

#include <utility>

#include <lcms2_plugin.h>

#if defined(_MSC_VER)
#pragma float_control(precise, on)
#pragma fp_contract(off)
#endif

namespace watermark::core::detail {

namespace {

struct StageDeleter {
    void operator()(cmsStage *stage) const noexcept
    {
        if (stage != nullptr) {
            cmsStageFree(stage);
        }
    }
};

[[nodiscard]] bool has_supported_layout(const cmsPipeline *pipeline) noexcept
{
    if (pipeline == nullptr || cmsPipelineInputChannels(pipeline) != 3U
        || cmsPipelineOutputChannels(pipeline) != 3U) {
        return false;
    }

    const auto *curves = cmsPipelineGetPtrToFirstStage(pipeline);
    const auto *matrix = curves != nullptr ? cmsStageNext(curves) : nullptr;
    return curves != nullptr && matrix != nullptr && cmsStageNext(matrix) == nullptr
           && cmsStageType(curves) == cmsSigCurveSetElemType
           && cmsStageType(matrix) == cmsSigMatrixElemType && cmsStageInputChannels(curves) == 3U
           && cmsStageOutputChannels(curves) == 3U && cmsStageInputChannels(matrix) == 3U
           && cmsStageOutputChannels(matrix) == 3U;
}

[[nodiscard]] bool has_valid_tables(const SourceCurveTables &tables) noexcept
{
    for (const auto &channel : tables.channels) {
        if (channel.size() != SourceCurveTables::kEntries) {
            return false;
        }
    }
    return true;
}

} // namespace

SourceCurveTransform::SourceCurveTransform(ConstructionKey) noexcept {}

SourceCurveTransform::~SourceCurveTransform() = default;

void SourceCurveTransform::PipelineDeleter::operator()(cmsPipeline *pipeline) const noexcept
{
    if (pipeline != nullptr) {
        cmsPipelineFree(pipeline);
    }
}

std::unique_ptr<SourceCurveTransform>
SourceCurveTransform::create(cmsHTRANSFORM                            transform,
                             PixelFormat                              format,
                             std::shared_ptr<const SourceCurveTables> shared_tables) noexcept
{
    try {
        if (transform == nullptr
            || (format != PixelFormat::Rgb16 && format != PixelFormat::Rgba16)) {
            return nullptr;
        }
        const cmsUInt32Number expected_input_format =
            format == PixelFormat::Rgb16 ? TYPE_RGB_16 : TYPE_RGBA_16;
        if (cmsGetTransformInputFormat(transform) != expected_input_format
            || cmsGetTransformOutputFormat(transform) != TYPE_XYZ_FLT
            || cmsGetTransformGamutCheckPipeline(transform) != nullptr) {
            return nullptr;
        }

        const auto *pipeline = cmsGetTransformPipeline(transform);
        if (!has_supported_layout(pipeline)) {
            return nullptr;
        }
        const auto *curves = static_cast<const _cmsStageToneCurvesData *>(
            cmsStageData(cmsPipelineGetPtrToFirstStage(pipeline)));
        if (curves == nullptr || curves->nCurves != 3U || curves->TheCurves == nullptr) {
            return nullptr;
        }
        for (std::size_t channel = 0; channel < 3U; ++channel) {
            if (curves->TheCurves[channel] == nullptr) {
                return nullptr;
            }
        }
        if (shared_tables != nullptr && !has_valid_tables(*shared_tables)) {
            return nullptr;
        }

        auto result = std::make_unique<SourceCurveTransform>(ConstructionKey{});
        result->_remaining.reset(cmsPipelineDup(pipeline));
        if (result->_remaining == nullptr) {
            return nullptr;
        }
        cmsStage *removed_raw = nullptr;
        cmsPipelineUnlinkStage(result->_remaining.get(), cmsAT_BEGIN, &removed_raw);
        const std::unique_ptr<cmsStage, StageDeleter> removed(removed_raw);
        if (removed == nullptr) {
            return nullptr;
        }

        if (shared_tables == nullptr) {
            auto generated = std::make_shared<SourceCurveTables>();
            for (std::size_t channel = 0; channel < 3U; ++channel) {
                auto &values = generated->channels[channel];
                values.resize(SourceCurveTables::kEntries);
                for (std::size_t code = 0; code < SourceCurveTables::kEntries; ++code) {
                    // Keep LCMS Unroll16ToFloat's float division before the
                    // original curve evaluation; no resampling or interpolation.
                    float normalized = static_cast<float>(code);
                    normalized /= 65535.0F;
                    values[code] = cmsEvalToneCurveFloat(curves->TheCurves[channel], normalized);
                }
            }
            shared_tables = std::move(generated);
        }

        result->_tables         = std::move(shared_tables);
        result->_input_channels = get_pixel_format_info(format).channel_count;
        return result;
    } catch (...) {
        return nullptr;
    }
}

const std::shared_ptr<const SourceCurveTables> &SourceCurveTransform::tables() const noexcept
{
    return _tables;
}

} // namespace watermark::core::detail
