#pragma once

#include <stddef.h>
#include <stdio.h>

#ifdef __cplusplus
extern "C" {
#endif

#define WATERMARK_JPEG_ERROR_MESSAGE_CAPACITY 256

typedef enum WatermarkJpegDecodeStatus {
    WATERMARK_JPEG_DECODE_STATUS_SUCCESS = 0,
    WATERMARK_JPEG_DECODE_STATUS_INVALID_IMAGE,
    WATERMARK_JPEG_DECODE_STATUS_UNSUPPORTED_PIXEL_FORMAT,
    WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED,
} WatermarkJpegDecodeStatus;

typedef struct WatermarkJpegDecoderState WatermarkJpegDecoderState;

WatermarkJpegDecodeStatus watermark_jpeg_decoder_open(FILE                       *input,
                                                      size_t                      target_long_edge,
                                                      WatermarkJpegDecoderState **state_out,
                                                      char                       *error_message,
                                                      size_t error_message_capacity);

WatermarkJpegDecodeStatus watermark_jpeg_decoder_open_memory(const unsigned char *input,
                                                             size_t               input_size,
                                                             size_t               target_long_edge,
                                                             WatermarkJpegDecoderState **state_out,
                                                             char  *error_message,
                                                             size_t error_message_capacity);

void watermark_jpeg_decoder_destroy(WatermarkJpegDecoderState *state);

size_t watermark_jpeg_decoder_width(const WatermarkJpegDecoderState *state);
size_t watermark_jpeg_decoder_height(const WatermarkJpegDecoderState *state);
size_t watermark_jpeg_decoder_row_stride(const WatermarkJpegDecoderState *state);

const unsigned char *watermark_jpeg_decoder_icc_data(const WatermarkJpegDecoderState *state);
size_t               watermark_jpeg_decoder_icc_size(const WatermarkJpegDecoderState *state);

WatermarkJpegDecodeStatus watermark_jpeg_decoder_read(WatermarkJpegDecoderState *state,
                                                      unsigned char             *destination,
                                                      size_t destination_row_stride,
                                                      char  *error_message,
                                                      size_t error_message_capacity);

#ifdef __cplusplus
}
#endif
