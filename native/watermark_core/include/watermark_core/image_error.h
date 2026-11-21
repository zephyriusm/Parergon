#pragma once

#include <cstdint>
#include <optional>
#include <stdexcept>
#include <string>
#include <utility>
#include <variant>

namespace watermark::core {

enum class ImageErrorCode : std::uint32_t {
    None = 0,
    UnsupportedFormat,
    InvalidInput,
    InvalidImageData,
    UnsupportedPixelFormat,
    InvalidColorProfile,
    ReadFailed,
    WriteFailed,
    DecodeFailed,
    EncodeFailed,
    CompositeFailed,
    FontOpenFailed,
    UnsupportedFont,
    InvalidFontSize,
    ShapingFailed,
    RasterizationFailed,
};

struct ImageError {
    ImageErrorCode code = ImageErrorCode::None;
    std::string    message;
};

/// <summary>
/// Move-aware result used at the codec boundary so failures do not need to cross a future ABI.
/// </summary>
template <typename TValue>
class ImageResult {
public:
    [[nodiscard]] static ImageResult success(TValue value)
    {
        return ImageResult(std::in_place_index<0>, std::move(value));
    }

    [[nodiscard]] static ImageResult failure(ImageError error)
    {
        return ImageResult(std::in_place_index<1>, std::move(error));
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

    [[nodiscard]] const ImageError &error() const &
    {
        if (succeeded()) {
            throw std::logic_error("A successful image result does not contain an error.");
        }

        return std::get<ImageError>(_value);
    }

private:
    explicit ImageResult(std::in_place_index_t<0>, TValue value)
        : _value(std::in_place_index<0>, std::move(value))
    {}

    explicit ImageResult(std::in_place_index_t<1>, ImageError error)
        : _value(std::in_place_index<1>, std::move(error))
    {}

    std::variant<TValue, ImageError> _value;
};

template <>
class ImageResult<void> {
public:
    [[nodiscard]] static ImageResult success()
    {
        return ImageResult(std::nullopt);
    }

    [[nodiscard]] static ImageResult failure(ImageError error)
    {
        return ImageResult(std::move(error));
    }

    [[nodiscard]] bool succeeded() const noexcept
    {
        return !_error.has_value();
    }

    [[nodiscard]] const ImageError &error() const &
    {
        if (succeeded()) {
            throw std::logic_error("A successful image result does not contain an error.");
        }

        return *_error;
    }

private:
    explicit ImageResult(std::nullopt_t) noexcept {}

    explicit ImageResult(ImageError error)
        : _error(std::move(error))
    {}

    std::optional<ImageError> _error;
};

} // namespace watermark::core
