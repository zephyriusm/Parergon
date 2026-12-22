#include <array>
#include <cstddef>

#include "watermark_core/render_contract.h"

int main()
{
    if (watermark::core::k_render_contract_version != 13u
        || !watermark::core::is_supported_render_contract_version(13u)) {
        return 6;
    }
    for (const auto version : std::array<std::uint32_t, 7>{7u, 8u, 9u, 10u, 11u, 12u, 14u}) {
        if (watermark::core::is_supported_render_contract_version(version)) {
            return 7;
        }
    }
    constexpr std::array<std::byte, 2> payload{
        std::byte{0x7B},
        std::byte{0x7D},
    };

    const watermark::core::RenderRequestEnvelope valid_request{
        .contract_version = watermark::core::k_render_contract_version,
        .encoding         = watermark::core::RenderRequestEncoding::JsonUtf8,
        .payload          = payload.data(),
        .payload_size     = payload.size(),
    };
    if (watermark::core::validate_render_request_envelope(valid_request)
        != watermark::core::RenderRequestEnvelopeValidationResult::Valid) {
        return 1;
    }

    const watermark::core::RenderRequestEnvelope unsupported_version{
        .contract_version = watermark::core::k_render_contract_version + 1,
        .encoding         = watermark::core::RenderRequestEncoding::JsonUtf8,
        .payload          = payload.data(),
        .payload_size     = payload.size(),
    };
    if (watermark::core::validate_render_request_envelope(unsupported_version)
        != watermark::core::RenderRequestEnvelopeValidationResult::UnsupportedContractVersion) {
        return 2;
    }

    const watermark::core::RenderRequestEnvelope unsupported_encoding{
        .contract_version = watermark::core::k_render_contract_version,
        .encoding         = static_cast<watermark::core::RenderRequestEncoding>(99),
        .payload          = payload.data(),
        .payload_size     = payload.size(),
    };
    if (watermark::core::validate_render_request_envelope(unsupported_encoding)
        != watermark::core::RenderRequestEnvelopeValidationResult::UnsupportedEncoding) {
        return 3;
    }

    const watermark::core::RenderRequestEnvelope empty_payload{
        .contract_version = watermark::core::k_render_contract_version,
        .encoding         = watermark::core::RenderRequestEncoding::JsonUtf8,
        .payload          = nullptr,
        .payload_size     = 0,
    };
    if (watermark::core::validate_render_request_envelope(empty_payload)
        != watermark::core::RenderRequestEnvelopeValidationResult::EmptyPayload) {
        return 4;
    }

    const watermark::core::RenderRequestEnvelope invalid_payload{
        .contract_version = watermark::core::k_render_contract_version,
        .encoding         = watermark::core::RenderRequestEncoding::JsonUtf8,
        .payload          = nullptr,
        .payload_size     = payload.size(),
    };
    if (watermark::core::validate_render_request_envelope(invalid_payload)
        != watermark::core::RenderRequestEnvelopeValidationResult::InvalidPayload) {
        return 5;
    }

    return 0;
}
