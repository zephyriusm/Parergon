#include "png_decode_bridge.h"

#include <setjmp.h>
#include <stdlib.h>
#include <string.h>

#include <png.h>

#define WATERMARK_PNG_SIGNATURE_BYTES 8

struct WatermarkPngDecoderState {
    png_structp             png;
    png_infop               info;
    int                     is_finished;
    size_t                  width;
    size_t                  height;
    size_t                  row_stride;
    WatermarkPngPixelFormat pixel_format;
    const unsigned char    *icc_data;
    size_t                  icc_size;
    int                     has_srgb;
    int                     srgb_intent;
    int                     has_gamma;
    double                  file_gamma;
    int                     has_chromaticities;
    double                  white_point_x;
    double                  white_point_y;
    double                  red_x;
    double                  red_y;
    double                  green_x;
    double                  green_y;
    double                  blue_x;
    double                  blue_y;
    png_bytep              *row_pointers;
    char                    message[WATERMARK_PNG_ERROR_MESSAGE_CAPACITY];
};

static void
watermark_png_set_error_message(char *destination, size_t destination_capacity, const char *message)
{
    size_t message_length = 0;

    if (destination == NULL || destination_capacity == 0) {
        return;
    }

    if (message == NULL || message[0] == '\0') {
        message = "PNG decoder failed.";
    }

    while (message[message_length] != '\0' && message_length + 1 < destination_capacity) {
        ++message_length;
    }

    memcpy(destination, message, message_length);
    destination[message_length] = '\0';
}

static void watermark_png_record_error(WatermarkPngDecoderState *state, const char *message)
{
    if (state == NULL) {
        return;
    }

    watermark_png_set_error_message(state->message, sizeof(state->message), message);
}

static void watermark_png_error_callback(png_structp png, png_const_charp message)
{
    WatermarkPngDecoderState *state = (WatermarkPngDecoderState *)png_get_error_ptr(png);
    watermark_png_record_error(state, message);
    png_longjmp(png, 1);
}

static void watermark_png_warning_callback(png_structp png, png_const_charp message)
{
    WatermarkPngDecoderState *state = (WatermarkPngDecoderState *)png_get_error_ptr(png);
    (void)state;
    (void)message;
}

static int watermark_png_is_little_endian(void)
{
    const unsigned short value = 1;
    return *((const unsigned char *)&value) == 1;
}

static int watermark_png_checked_multiply(size_t left, size_t right, size_t *product)
{
    if (product == NULL || (left != 0 && right > ((size_t)-1) / left)) {
        return 0;
    }

    *product = left * right;
    return 1;
}

static WatermarkPngPixelFormat watermark_png_get_pixel_format(int bit_depth, int channels)
{
    if (bit_depth == 8 && channels == 3) {
        return WATERMARK_PNG_PIXEL_FORMAT_RGB8;
    }

    if (bit_depth == 8 && channels == 4) {
        return WATERMARK_PNG_PIXEL_FORMAT_RGBA8;
    }

    if (bit_depth == 16 && channels == 3) {
        return WATERMARK_PNG_PIXEL_FORMAT_RGB16;
    }

    if (bit_depth == 16 && channels == 4) {
        return WATERMARK_PNG_PIXEL_FORMAT_RGBA16;
    }

    return WATERMARK_PNG_PIXEL_FORMAT_UNKNOWN;
}

static size_t watermark_png_bytes_per_pixel(WatermarkPngPixelFormat pixel_format)
{
    switch (pixel_format) {
        case WATERMARK_PNG_PIXEL_FORMAT_RGB8:
            return 3;
        case WATERMARK_PNG_PIXEL_FORMAT_RGBA8:
            return 4;
        case WATERMARK_PNG_PIXEL_FORMAT_RGB16:
            return 6;
        case WATERMARK_PNG_PIXEL_FORMAT_RGBA16:
            return 8;
        case WATERMARK_PNG_PIXEL_FORMAT_UNKNOWN:
        default:
            return 0;
    }
}

static WatermarkPngDecodeStatus
watermark_png_reject_unsupported_format(WatermarkPngDecoderState *state,
                                        char                     *error_message,
                                        size_t                    error_message_capacity,
                                        const char               *message)
{
    watermark_png_set_error_message(error_message, error_message_capacity, message);
    watermark_png_decoder_destroy(state);
    return WATERMARK_PNG_DECODE_STATUS_UNSUPPORTED_PIXEL_FORMAT;
}

static WatermarkPngDecodeStatus watermark_png_reject_invalid_image(WatermarkPngDecoderState *state,
                                                                   char  *error_message,
                                                                   size_t error_message_capacity,
                                                                   const char *message)
{
    watermark_png_set_error_message(error_message, error_message_capacity, message);
    watermark_png_decoder_destroy(state);
    return WATERMARK_PNG_DECODE_STATUS_INVALID_IMAGE;
}

WatermarkPngDecodeStatus watermark_png_decoder_open(FILE                      *input,
                                                    WatermarkPngDecoderState **state_out,
                                                    char                      *error_message,
                                                    size_t error_message_capacity)
{
    unsigned char             signature[WATERMARK_PNG_SIGNATURE_BYTES];
    WatermarkPngDecoderState *state;
    png_uint_32               source_width             = 0;
    png_uint_32               source_height            = 0;
    int                       source_bit_depth         = 0;
    int                       source_color_type        = 0;
    int                       interlace_type           = 0;
    int                       compression_type         = 0;
    int                       filter_type              = 0;
    int                       output_bit_depth         = 0;
    int                       output_channels          = 0;
    png_size_t                output_row_bytes         = 0;
    size_t                    expected_row_stride      = 0;
    png_charp                 profile_name             = NULL;
    int                       profile_compression_type = 0;
    png_bytep                 profile_data             = NULL;
    png_uint_32               profile_size             = 0;
    int                       srgb_intent              = 0;
    double                    file_gamma               = 0.0;
    double                    white_point_x            = 0.0;
    double                    white_point_y            = 0.0;
    double                    red_x                    = 0.0;
    double                    red_y                    = 0.0;
    double                    green_x                  = 0.0;
    double                    green_y                  = 0.0;
    double                    blue_x                   = 0.0;
    double                    blue_y                   = 0.0;

    if (state_out == NULL) {
        watermark_png_set_error_message(
            error_message, error_message_capacity, "PNG decoder output state is required.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    *state_out = NULL;

    if (input == NULL) {
        watermark_png_set_error_message(
            error_message, error_message_capacity, "PNG input stream is not available.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    if (fread(signature, 1, sizeof(signature), input) != sizeof(signature)
        || png_sig_cmp(signature, 0, sizeof(signature)) != 0) {
        watermark_png_set_error_message(
            error_message, error_message_capacity, "The input does not contain a PNG signature.");
        return WATERMARK_PNG_DECODE_STATUS_INVALID_IMAGE;
    }

    state = (WatermarkPngDecoderState *)calloc(1, sizeof(WatermarkPngDecoderState));
    if (state == NULL) {
        watermark_png_set_error_message(error_message,
                                        error_message_capacity,
                                        "Not enough memory to initialize the PNG decoder.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    state->png = png_create_read_struct(
        PNG_LIBPNG_VER_STRING, state, watermark_png_error_callback, watermark_png_warning_callback);
    if (state->png == NULL) {
        watermark_png_set_error_message(error_message,
                                        error_message_capacity,
                                        "Not enough memory to create the PNG read structure.");
        watermark_png_decoder_destroy(state);
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    if (setjmp(png_jmpbuf(state->png)) != 0) {
        watermark_png_set_error_message(error_message, error_message_capacity, state->message);
        watermark_png_decoder_destroy(state);
        return WATERMARK_PNG_DECODE_STATUS_INVALID_IMAGE;
    }

    state->info = png_create_info_struct(state->png);
    if (state->info == NULL) {
        watermark_png_set_error_message(error_message,
                                        error_message_capacity,
                                        "Not enough memory to create the PNG metadata structure.");
        watermark_png_decoder_destroy(state);
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    png_init_io(state->png, input);
    png_set_sig_bytes(state->png, sizeof(signature));
    png_read_info(state->png, state->info);
    png_get_IHDR(state->png,
                 state->info,
                 &source_width,
                 &source_height,
                 &source_bit_depth,
                 &source_color_type,
                 &interlace_type,
                 &compression_type,
                 &filter_type);

    (void)interlace_type;
    (void)compression_type;
    (void)filter_type;

    if (source_width == 0 || source_height == 0) {
        return watermark_png_reject_invalid_image(state,
                                                  error_message,
                                                  error_message_capacity,
                                                  "PNG dimensions must be greater than zero.");
    }

    switch (source_color_type) {
        case PNG_COLOR_TYPE_GRAY:
        case PNG_COLOR_TYPE_RGB:
        case PNG_COLOR_TYPE_PALETTE:
        case PNG_COLOR_TYPE_GRAY_ALPHA:
        case PNG_COLOR_TYPE_RGB_ALPHA:
            break;
        default:
            return watermark_png_reject_unsupported_format(
                state, error_message, error_message_capacity, "PNG color type is not supported.");
    }

    if (source_bit_depth != 1 && source_bit_depth != 2 && source_bit_depth != 4
        && source_bit_depth != 8 && source_bit_depth != 16) {
        return watermark_png_reject_unsupported_format(
            state, error_message, error_message_capacity, "PNG bit depth is not supported.");
    }

    if (png_get_iCCP(state->png,
                     state->info,
                     &profile_name,
                     &profile_compression_type,
                     &profile_data,
                     &profile_size)
            != 0
        && profile_data != NULL && profile_size > 0) {
        state->icc_data = (const unsigned char *)profile_data;
        state->icc_size = (size_t)profile_size;
    }

    (void)profile_name;
    (void)profile_compression_type;

    if (png_get_sRGB(state->png, state->info, &srgb_intent) != 0) {
        state->has_srgb    = 1;
        state->srgb_intent = srgb_intent;
    }

    if (png_get_gAMA(state->png, state->info, &file_gamma) != 0) {
        state->has_gamma  = 1;
        state->file_gamma = file_gamma;
    }

    if (png_get_cHRM(state->png,
                     state->info,
                     &white_point_x,
                     &white_point_y,
                     &red_x,
                     &red_y,
                     &green_x,
                     &green_y,
                     &blue_x,
                     &blue_y)
        != 0) {
        state->has_chromaticities = 1;
        state->white_point_x      = white_point_x;
        state->white_point_y      = white_point_y;
        state->red_x              = red_x;
        state->red_y              = red_y;
        state->green_x            = green_x;
        state->green_y            = green_y;
        state->blue_x             = blue_x;
        state->blue_y             = blue_y;
    }

    if (source_color_type == PNG_COLOR_TYPE_PALETTE) {
        png_set_palette_to_rgb(state->png);
    }

    if (source_color_type == PNG_COLOR_TYPE_GRAY && source_bit_depth < 8) {
        png_set_expand_gray_1_2_4_to_8(state->png);
    }

    if (png_get_valid(state->png, state->info, PNG_INFO_tRNS) != 0) {
        png_set_tRNS_to_alpha(state->png);
    }

    if (source_color_type == PNG_COLOR_TYPE_GRAY
        || source_color_type == PNG_COLOR_TYPE_GRAY_ALPHA) {
        png_set_gray_to_rgb(state->png);
    }

    if (source_bit_depth == 16 && watermark_png_is_little_endian()) {
#if defined(PNG_READ_SWAP_SUPPORTED)
        png_set_swap(state->png);
#else
        return watermark_png_reject_unsupported_format(
            state,
            error_message,
            error_message_capacity,
            "This libpng build cannot convert 16-bit PNG samples to host byte order.");
#endif
    }

    png_set_interlace_handling(state->png);
    png_read_update_info(state->png, state->info);

    output_bit_depth    = png_get_bit_depth(state->png, state->info);
    output_channels     = png_get_channels(state->png, state->info);
    state->pixel_format = watermark_png_get_pixel_format(output_bit_depth, output_channels);
    if (state->pixel_format == WATERMARK_PNG_PIXEL_FORMAT_UNKNOWN) {
        return watermark_png_reject_unsupported_format(
            state,
            error_message,
            error_message_capacity,
            "PNG decoder did not produce an RGB or RGBA 8/16-bit pixel layout.");
    }

    state->width  = (size_t)source_width;
    state->height = (size_t)source_height;
    if (!watermark_png_checked_multiply(state->width,
                                        watermark_png_bytes_per_pixel(state->pixel_format),
                                        &expected_row_stride)) {
        return watermark_png_reject_invalid_image(
            state,
            error_message,
            error_message_capacity,
            "PNG output row size exceeds the native address space.");
    }

    output_row_bytes = png_get_rowbytes(state->png, state->info);
    if (output_row_bytes != (png_size_t)expected_row_stride) {
        return watermark_png_reject_invalid_image(
            state,
            error_message,
            error_message_capacity,
            "PNG decoder produced an unexpected output row stride.");
    }

    state->row_stride = expected_row_stride;
    *state_out        = state;
    return WATERMARK_PNG_DECODE_STATUS_SUCCESS;
}

void watermark_png_decoder_destroy(WatermarkPngDecoderState *state)
{
    if (state == NULL) {
        return;
    }

    if (state->png != NULL) {
        png_destroy_read_struct(&state->png, &state->info, NULL);
    }

    free(state->row_pointers);
    free(state);
}

size_t watermark_png_decoder_width(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0 : state->width;
}

size_t watermark_png_decoder_height(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0 : state->height;
}

size_t watermark_png_decoder_row_stride(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0 : state->row_stride;
}

WatermarkPngPixelFormat watermark_png_decoder_pixel_format(const WatermarkPngDecoderState *state)
{
    return state == NULL ? WATERMARK_PNG_PIXEL_FORMAT_UNKNOWN : state->pixel_format;
}

const unsigned char *watermark_png_decoder_icc_data(const WatermarkPngDecoderState *state)
{
    return state == NULL ? NULL : state->icc_data;
}

size_t watermark_png_decoder_icc_size(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0 : state->icc_size;
}

int watermark_png_decoder_has_srgb(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0 : state->has_srgb;
}

int watermark_png_decoder_srgb_intent(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0 : state->srgb_intent;
}

int watermark_png_decoder_has_gamma(const WatermarkPngDecoderState *state)
{
    return state != NULL && state->has_gamma;
}

int watermark_png_decoder_has_chromaticities(const WatermarkPngDecoderState *state)
{
    return state != NULL && state->has_chromaticities;
}

int watermark_png_decoder_has_gamma_chromaticities(const WatermarkPngDecoderState *state)
{
    return state != NULL && state->has_gamma && state->has_chromaticities;
}

double watermark_png_decoder_file_gamma(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->file_gamma;
}

double watermark_png_decoder_white_point_x(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->white_point_x;
}

double watermark_png_decoder_white_point_y(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->white_point_y;
}

double watermark_png_decoder_red_x(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->red_x;
}

double watermark_png_decoder_red_y(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->red_y;
}

double watermark_png_decoder_green_x(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->green_x;
}

double watermark_png_decoder_green_y(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->green_y;
}

double watermark_png_decoder_blue_x(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->blue_x;
}

double watermark_png_decoder_blue_y(const WatermarkPngDecoderState *state)
{
    return state == NULL ? 0.0 : state->blue_y;
}

WatermarkPngDecodeStatus watermark_png_decoder_read(WatermarkPngDecoderState *state,
                                                    unsigned char            *destination,
                                                    size_t destination_row_stride,
                                                    char  *error_message,
                                                    size_t error_message_capacity)
{
    size_t row_index;

    if (state == NULL || destination == NULL) {
        watermark_png_set_error_message(
            error_message, error_message_capacity, "PNG pixel output storage is not available.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    if (state->is_finished) {
        watermark_png_set_error_message(
            error_message, error_message_capacity, "PNG decoder output has already been read.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    if (destination_row_stride < state->row_stride) {
        watermark_png_set_error_message(
            error_message, error_message_capacity, "PNG pixel output row stride is too small.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    if (state->height > ((size_t)-1) / sizeof(png_bytep)
        || (state->height > 1 && destination_row_stride > ((size_t)-1) / (state->height - 1))) {
        watermark_png_set_error_message(
            error_message,
            error_message_capacity,
            "PNG pixel output dimensions exceed the native address space.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    state->row_pointers = (png_bytep *)malloc(state->height * sizeof(png_bytep));
    if (state->row_pointers == NULL) {
        watermark_png_set_error_message(
            error_message, error_message_capacity, "Not enough memory to prepare PNG output rows.");
        return WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED;
    }

    for (row_index = 0; row_index < state->height; ++row_index) {
        state->row_pointers[row_index] = destination + (row_index * destination_row_stride);
    }

    if (setjmp(png_jmpbuf(state->png)) != 0) {
        watermark_png_set_error_message(error_message, error_message_capacity, state->message);
        free(state->row_pointers);
        state->row_pointers = NULL;
        return WATERMARK_PNG_DECODE_STATUS_INVALID_IMAGE;
    }

    png_read_image(state->png, state->row_pointers);
    png_read_end(state->png, state->info);
    free(state->row_pointers);
    state->row_pointers = NULL;

    state->is_finished = 1;
    return WATERMARK_PNG_DECODE_STATUS_SUCCESS;
}
