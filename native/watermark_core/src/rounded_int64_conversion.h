#pragma once

#include <cmath>
#include <cstdint>
#include <limits>

namespace watermark::core::detail {

// 0x1p63 is 1 * 2^63, exactly representable in binary64 double.
// INT64_MAX rounds up to 2^63 in binary64; use an exclusive upper bound.
// Reject values at or above this bound before converting to int64_t.
constexpr double two_pow_63 = 0x1p63;

[[nodiscard]] static inline bool try_floor_to_int64(double value, std::int64_t& result) noexcept {
    if (!std::isfinite(value)) {
        return false;
    }

    const auto rounded = std::floor(value);
    if (rounded < static_cast<double>(std::numeric_limits<std::int64_t>::min())
        || rounded >= two_pow_63) {
        return false;
    }

    result = static_cast<std::int64_t>(rounded);
    return true;
}

[[nodiscard]] static inline bool try_ceil_to_int64(double value, std::int64_t& result) noexcept {
    if (!std::isfinite(value)) {
        return false;
    }

    const auto rounded = std::ceil(value);
    if (rounded < static_cast<double>(std::numeric_limits<std::int64_t>::min())
        || rounded >= two_pow_63) {
        return false;
    }

    result = static_cast<std::int64_t>(rounded);
    return true;
}

[[nodiscard]] static inline bool try_round_to_int64(double value, std::int64_t& result) noexcept {
    if (!std::isfinite(value)) {
        return false;
    }

    const auto rounded = std::round(value);
    if (rounded < static_cast<double>(std::numeric_limits<std::int64_t>::min())
        || rounded >= two_pow_63) {
        return false;
    }

    result = static_cast<std::int64_t>(rounded);
    return true;
}

}  // namespace watermark::core::detail
