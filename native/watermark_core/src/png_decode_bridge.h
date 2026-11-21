#pragma once

#include <stddef.h>
#include <stdio.h>

#ifdef __cplusplus
extern "C" {
#endif

#define WATERMARK_PNG_ERROR_MESSAGE_CAPACITY 256

typedef enum WatermarkPngDecodeStatus {
    WATERMARK_PNG_DECODE_STATUS_SUCCESS = 0,
    WATERMARK_PNG_DECODE_STATUS_INVALID_IMAGE,
    WATERMARK_PNG_DECODE_STATUS_UNSUPPORTED_PIXEL_FORMAT,
    WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED,
} WatermarkPngDecodeStatus;

typedef enum WatermarkPngPixelFormat {
    WATERMARK_PNG_PIXEL_FORMAT_UNKNOWN = 0,
    WATERMARK_PNG_PIXEL_FORMAT_RGB8,
    WATERMARK_PNG_PIXEL_FORMAT_RGBA8,
    WATERMARK_PNG_PIXEL_FORMAT_RGB16,
    WATERMARK_PNG_PIXEL_FORMAT_RGBA16,
} WatermarkPngPixelFormat;

typedef struct WatermarkPngDecoderState WatermarkPngDecoderState;

WatermarkPngDecodeStatus watermark_png_decoder_open(FILE                      *input,
                                                    WatermarkPngDecoderState **state_out,
                                                    char                      *error_message,
                                                    size_t error_message_capacity);

void watermark_png_decoder_destroy(WatermarkPngDecoderState *state);

size_t                  watermark_png_decoder_width(const WatermarkPngDecoderState *state);
size_t                  watermark_png_decoder_height(const WatermarkPngDecoderState *state);
size_t                  watermark_png_decoder_row_stride(const WatermarkPngDecoderState *state);
WatermarkPngPixelFormat watermark_png_decoder_pixel_format(const WatermarkPngDecoderState *state);

const unsigned char *watermark_png_decoder_icc_data(const WatermarkPngDecoderState *state);
size_t               watermark_png_decoder_icc_size(const WatermarkPngDecoderState *state);

int    watermark_png_decoder_has_srgb(const WatermarkPngDecoderState *state);
int    watermark_png_decoder_srgb_intent(const WatermarkPngDecoderState *state);
int    watermark_png_decoder_has_gamma(const WatermarkPngDecoderState *state);
int    watermark_png_decoder_has_chromaticities(const WatermarkPngDecoderState *state);
int    watermark_png_decoder_has_gamma_chromaticities(const WatermarkPngDecoderState *state);
double watermark_png_decoder_file_gamma(const WatermarkPngDecoderState *state);
double watermark_png_decoder_white_point_x(const WatermarkPngDecoderState *state);
double watermark_png_decoder_white_point_y(const WatermarkPngDecoderState *state);
double watermark_png_decoder_red_x(const WatermarkPngDecoderState *state);
double watermark_png_decoder_red_y(const WatermarkPngDecoderState *state);
double watermark_png_decoder_green_x(const WatermarkPngDecoderState *state);
double watermark_png_decoder_green_y(const WatermarkPngDecoderState *state);
double watermark_png_decoder_blue_x(const WatermarkPngDecoderState *state);
double watermark_png_decoder_blue_y(const WatermarkPngDecoderState *state);

WatermarkPngDecodeStatus watermark_png_decoder_read(WatermarkPngDecoderState *state,
                                                    unsigned char            *destination,
                                                    size_t destination_row_stride,
                                                    char  *error_message,
                                                    size_t error_message_capacity);

#ifdef __cplusplus
}
#endif
