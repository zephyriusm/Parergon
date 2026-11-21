#pragma once

#include <cstddef>
#include <cstdint>
#include <utility>
#include <vector>

namespace watermark::renderer::detail {

class PreviewFrameOwner final {
public:
    explicit PreviewFrameOwner(std::size_t data_size)
        : pixels_(data_size)
    {}

    explicit PreviewFrameOwner(std::vector<std::uint8_t> pixels) noexcept
        : pixels_(std::move(pixels))
    {}

    [[nodiscard]] const std::uint8_t *data() const noexcept
    {
        return pixels_.data();
    }

    void
    fill_test_pattern(std::uint32_t width, std::uint32_t height, std::uint64_t row_stride) noexcept
    {
        for (std::uint32_t y = 0; y < height; ++y) {
            auto *row = pixels_.data()
                        + (static_cast<std::size_t>(y) * static_cast<std::size_t>(row_stride));
            for (std::uint32_t x = 0; x < width; ++x) {
                const auto alpha        = static_cast<std::uint8_t>((x + y) % 2 == 0 ? 0xff : 0x80);
                const auto pixel_offset = static_cast<std::size_t>(x) * 4U;

                // BGRA8 values are intentionally no larger than alpha so the
                // diagnostic pattern remains valid premultiplied-alpha data.
                row[pixel_offset]      = alpha;
                row[pixel_offset + 1U] = static_cast<std::uint8_t>(alpha / 2U);
                row[pixel_offset + 2U] = 0U;
                row[pixel_offset + 3U] = alpha;
            }
        }
    }

private:
    std::vector<std::uint8_t> pixels_;
};

} // namespace watermark::renderer::detail
