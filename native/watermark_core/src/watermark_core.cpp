#include "watermark_core/watermark_core.h"

namespace watermark::core {

Version get_version() noexcept {
    return Version {
        .major = 0,
        .minor = 1,
        .patch = 0,
    };
}

RenderRequestEnvelopeValidationResult validate_render_request_envelope(
    const RenderRequestEnvelope& request) noexcept {
    if (!is_supported_render_contract_version(request.contract_version)) {
        return RenderRequestEnvelopeValidationResult::UnsupportedContractVersion;
    }

    if (request.encoding != RenderRequestEncoding::JsonUtf8) {
        return RenderRequestEnvelopeValidationResult::UnsupportedEncoding;
    }

    if (request.payload_size == 0) {
        return RenderRequestEnvelopeValidationResult::EmptyPayload;
    }

    if (request.payload == nullptr) {
        return RenderRequestEnvelopeValidationResult::InvalidPayload;
    }

    return RenderRequestEnvelopeValidationResult::Valid;
}

}  // namespace watermark::core
