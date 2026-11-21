#pragma once

#include <cstdint>
#include <stdexcept>
#include <string>
#include <utility>
#include <variant>

namespace watermark::core {

/// <summary>
/// Failures produced while converting effective template intent into pixel
/// geometry. These errors deliberately remain independent from codec and
/// pixel-processing errors.
/// </summary>
enum class LayoutErrorCode : std::uint32_t {
    None = 0,
    InvalidSourceSize,
    InvalidTemplate,
    UnknownInfoBar,
    InvalidOverlay,
    ArithmeticOverflow,
    DimensionOutOfRange,
    OutOfMemory,
};

struct LayoutError {
    LayoutErrorCode code = LayoutErrorCode::None;
    std::string     message;
};

/// <summary>
/// Move-aware layout result. It gives the pure geometry layer an explicit
/// failure channel without overloading ImageError with template semantics.
/// </summary>
template <typename TValue>
class LayoutResult {
public:
    [[nodiscard]] static LayoutResult success(TValue value)
    {
        return LayoutResult(std::in_place_index<0>, std::move(value));
    }

    [[nodiscard]] static LayoutResult failure(LayoutError error)
    {
        return LayoutResult(std::in_place_index<1>, std::move(error));
    }

    [[nodiscard]] bool succeeded() const noexcept
    {
        return std::holds_alternative<TValue>(_value);
    }

    [[nodiscard]] TValue &value() &
    {
        return std::get<TValue>(_value);
    }

    [[nodiscard]] const TValue &value() const &
    {
        return std::get<TValue>(_value);
    }

    [[nodiscard]] TValue take_value() &&
    {
        return std::move(std::get<TValue>(_value));
    }

    [[nodiscard]] const LayoutError &error() const &
    {
        if (succeeded()) {
            throw std::logic_error("A successful layout result does not contain an error.");
        }

        return std::get<LayoutError>(_value);
    }

private:
    explicit LayoutResult(std::in_place_index_t<0>, TValue value)
        : _value(std::in_place_index<0>, std::move(value))
    {}

    explicit LayoutResult(std::in_place_index_t<1>, LayoutError error)
        : _value(std::in_place_index<1>, std::move(error))
    {}

    std::variant<TValue, LayoutError> _value;
};

} // namespace watermark::core
