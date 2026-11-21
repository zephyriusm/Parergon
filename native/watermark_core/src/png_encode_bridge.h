#pragma once

#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

#define WATERMARK_PNG_ENCODE_ERROR_MESSAGE_CAPACITY 256

typedef enum WatermarkPngEncodeStatus {
    WATERMARK_PNG_ENCODE_STATUS_SUCCESS = 0,
    WATERMARK_PNG_ENCODE_STATUS_INVALID_INPUT,
    WATERMARK_PNG_ENCODE_STATUS_UNSUPPORTED_PIXEL_FORMAT,
    WATERMARK_PNG_ENCODE_STATUS_ENCODE_FAILED,
} WatermarkPngEncodeStatus;

typedef enum WatermarkPngEncodePixelFormat {
    WATERMARK_PNG_ENCODE_PIXEL_FORMAT_UNKNOWN = 0,
    WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB8,
    WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA8,
    WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB16,
    WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA16,
} WatermarkPngEncodePixelFormat;

typedef enum WatermarkPngEncodeFilterStrategy {
    WATERMARK_PNG_ENCODE_FILTER_DEFAULT = 0,
    WATERMARK_PNG_ENCODE_FILTER_NONE,
    WATERMARK_PNG_ENCODE_FILTER_SUB,
    WATERMARK_PNG_ENCODE_FILTER_UP,
    WATERMARK_PNG_ENCODE_FILTER_AVERAGE,
    WATERMARK_PNG_ENCODE_FILTER_PAETH,
} WatermarkPngEncodeFilterStrategy;

WatermarkPngEncodeStatus watermark_png_encode(const unsigned char             *pixels,
                                              size_t                           width,
                                              size_t                           height,
                                              size_t                           row_stride,
                                              WatermarkPngEncodePixelFormat    pixel_format,
                                              int                              compression_level,
                                              WatermarkPngEncodeFilterStrategy filter_strategy,
                                              const unsigned char             *icc_data,
                                              size_t                           icc_size,
                                              unsigned char                  **output_data,
                                              size_t                          *output_size,
                                              char                            *error_message,
                                              size_t error_message_capacity);

void watermark_png_encoded_buffer_free(unsigned char *data);

#ifdef __cplusplus
}
#endif
