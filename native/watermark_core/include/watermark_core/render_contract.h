#pragma once

#include <cstddef>
#include <cstdint>

namespace watermark::core {

inline constexpr std::uint32_t k_render_contract_version        = 11;
inline constexpr std::uint32_t k_legacy_render_contract_version = 7;

[[nodiscard]] constexpr bool is_supported_render_contract_version(std::uint32_t version) noexcept
{
    return version == k_render_contract_version || version == 10 || version == 9 || version == 8
           || version == k_legacy_render_contract_version;
}

/// <summary>
/// Encoding used for the variable-sized managed-to-native render-plan payload.
/// </summary>
enum class RenderRequestEncoding : std::uint32_t {
    JsonUtf8 = 1,
};

/// <summary>
/// A non-owning transport view supplied by a future managed interop adapter.
/// The native renderer must not retain or mutate the payload memory after the call returns.
/// </summary>
struct RenderRequestEnvelope {
    std::uint32_t         contract_version;
    RenderRequestEncoding encoding;
    const std::byte      *payload;
    std::size_t           payload_size;
};

enum class RenderRequestEnvelopeValidationResult : std::uint32_t {
    Valid = 0,
    UnsupportedContractVersion,
    UnsupportedEncoding,
    EmptyPayload,
    InvalidPayload,
};

[[nodiscard]] RenderRequestEnvelopeValidationResult
validate_render_request_envelope(const RenderRequestEnvelope &request) noexcept;

} // namespace watermark::core
