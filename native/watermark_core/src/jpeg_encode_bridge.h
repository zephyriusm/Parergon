#pragma once

#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

#define WATERMARK_JPEG_ENCODE_ERROR_MESSAGE_CAPACITY 256

typedef enum WatermarkJpegEncodeStatus {
    WATERMARK_JPEG_ENCODE_STATUS_SUCCESS = 0,
    WATERMARK_JPEG_ENCODE_STATUS_INVALID_INPUT,
    WATERMARK_JPEG_ENCODE_STATUS_UNSUPPORTED_PIXEL_FORMAT,
    WATERMARK_JPEG_ENCODE_STATUS_ENCODE_FAILED,
} WatermarkJpegEncodeStatus;

WatermarkJpegEncodeStatus watermark_jpeg_encode_rgb8(const unsigned char *pixels,
                                                     size_t               width,
                                                     size_t               height,
                                                     size_t               row_stride,
                                                     int                  quality,
                                                     const unsigned char *icc_data,
                                                     size_t               icc_size,
                                                     unsigned char      **output_data,
                                                     size_t              *output_size,
                                                     char                *error_message,
                                                     size_t               error_message_capacity);

void watermark_jpeg_encoded_buffer_free(unsigned char *data);

#ifdef __cplusplus
}
#endif
